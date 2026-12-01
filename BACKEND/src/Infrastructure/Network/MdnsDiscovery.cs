using System.Net;
using System.Net.Sockets;
using LocalAiServer.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace LocalAiServer.Infrastructure.Network;

/// <summary>
/// mDNS / DNS-SD responder (ADR-004; RFC 6762 + RFC 6763). It advertises:
/// <list type="bullet">
/// <item><c>_localai._tcp.local</c> PTR → <c>&lt;Server Name&gt;._localai._tcp.local</c> (service browsing: apps, the discovery script);</item>
/// <item>SRV (port + host) and TXT (version, api path, pairing requirement — never secrets);</item>
/// <item><c>local-ai.local</c> A → the LAN addresses, so a browser can open <c>http://local-ai.local:47800</c> where the OS resolves .local names.</item>
/// </list>
/// Queries from a port other than 5353 get a "legacy unicast" reply to the sender (RFC 6762 §6.7), which lets simple clients discover
/// without binding 5353. Announcements are sent at start and a goodbye (TTL 0) at stop. Name-conflict probing is not implemented (see
/// DOCS/NETWORKING.md, limitations).
/// </summary>
public sealed class MdnsDiscovery(INetworkInfo network, ILogger<MdnsDiscovery> log) : INetworkDiscovery
{
    public const string ServiceType = "_localai._tcp.local";
    public const string ServicesMeta = "_services._dns-sd._udp.local";
    public static readonly IPAddress Group = IPAddress.Parse("224.0.0.251");
    public const int Port = 5353;
    private const uint Ttl = 120;

    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private DiscoveryAdvertisement? _ad;
    private IReadOnlyList<IPAddress> _addresses = Array.Empty<IPAddress>();

    public bool IsRunning => _loop is { IsCompleted: false };
    public string? AdvertisedHostName => IsRunning && _ad is not null ? _ad.HostName + ".local" : null;

    public Task StartAsync(DiscoveryAdvertisement advertisement, CancellationToken ct)
    {
        if (IsRunning) return Task.CompletedTask;
        _ad = advertisement;
        _addresses = network.LanAddresses().Select(IPAddress.Parse).ToList();
        try
        {
            var udp = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = false };
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
            udp.MulticastLoopback = true;
            foreach (var ip in _addresses)
            {
                try { udp.JoinMulticastGroup(Group, ip); }
                catch (SocketException e) { log.LogDebug("Could not join mDNS on {Ip}: {Message}", ip, e.Message); }
            }
            if (_addresses.Count == 0) udp.JoinMulticastGroup(Group);
            _udp = udp;
        }
        catch (SocketException e)
        {
            log.LogWarning("mDNS discovery unavailable (port 5353): {Message}. Devices can still pair with the QR code.", e.Message);
            return Task.CompletedTask;
        }
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => ReceiveLoopAsync(_cts.Token), CancellationToken.None);
        log.LogInformation("Advertising {Instance} as {Host}.local on {Addresses}", Instance(_ad), _ad.HostName, string.Join(", ", _addresses));
        _ = AnnounceAsync(_cts.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_udp is null || _ad is null) return;
        try { await SendMulticastAsync(Response(_ad, goodbye: true).Encode()); } catch (SocketException) { } catch (ObjectDisposedException) { }
        _cts?.Cancel();
        _udp.Dispose();
        _udp = null;
        if (_loop is not null) { try { await _loop; } catch (Exception) { } }
        _loop = null;
    }

    private static string Instance(DiscoveryAdvertisement ad) => ad.InstanceName.Replace('.', ' ') + "." + ServiceType;

    /// <summary>The full answer set for this service. Used for announcements, goodbyes and as the source for query answers.</summary>
    private DnsMessage Response(DiscoveryAdvertisement ad, bool goodbye = false)
    {
        var ttl = goodbye ? 0u : Ttl;
        var m = new DnsMessage { IsResponse = true, Authoritative = true };
        foreach (var r in Records(ad, ttl)) m.Answers.Add(r);
        return m;
    }

    private IEnumerable<DnsRecord> Records(DiscoveryAdvertisement ad, uint ttl)
    {
        var instance = Instance(ad);
        var host = ad.HostName + ".local";
        yield return new DnsRecord(ServiceType, DnsType.Ptr, ttl, instance);
        yield return new DnsRecord(instance, DnsType.Srv, ttl, new SrvData(0, 0, (ushort)ad.Port, host), CacheFlush: true);
        yield return new DnsRecord(instance, DnsType.Txt, ttl, ad.Txt.Select(kv => kv.Key + "=" + kv.Value).ToArray(), CacheFlush: true);
        foreach (var ip in _addresses) yield return new DnsRecord(host, DnsType.A, ttl, ip, CacheFlush: true);
    }

    /// <summary>Builds the answer to a query, or null when the query is not about us. Public for unit tests.</summary>
    public DnsMessage? Answer(DnsMessage query, bool legacyUnicast)
    {
        if (query.IsResponse || _ad is null) return null;
        var ttl = legacyUnicast ? 10u : Ttl;
        var all = Records(_ad, ttl).ToList();
        var instance = Instance(_ad);
        var host = _ad.HostName + ".local";
        var answers = new List<DnsRecord>();
        var extra = new List<DnsRecord>();
        foreach (var q in query.Questions)
        {
            var name = q.Name.TrimEnd('.');
            bool Is(string n) => string.Equals(name, n, StringComparison.OrdinalIgnoreCase);
            bool Wants(ushort t) => q.Type == t || q.Type == DnsType.Any;
            if (Is(ServiceType) && Wants(DnsType.Ptr))
            {
                answers.AddRange(all.Where(r => r.Type == DnsType.Ptr));
                extra.AddRange(all.Where(r => r.Type != DnsType.Ptr));
            }
            else if (Is(ServicesMeta) && Wants(DnsType.Ptr))
                answers.Add(new DnsRecord(ServicesMeta, DnsType.Ptr, ttl, ServiceType));
            else if (Is(instance))
            {
                answers.AddRange(all.Where(r => r.Name == instance && (Wants(r.Type))));
                extra.AddRange(all.Where(r => r.Type == DnsType.A));
            }
            else if (Is(host) && Wants(DnsType.A))
                answers.AddRange(all.Where(r => r.Type == DnsType.A));
        }
        if (answers.Count == 0) return null;
        var m = new DnsMessage { IsResponse = true, Authoritative = true, Id = legacyUnicast ? query.Id : (ushort)0 };
        if (legacyUnicast) m.Questions.AddRange(query.Questions.Select(q => q with { UnicastResponse = false }));
        // legacy unicast answers must not carry the cache-flush bit
        foreach (var r in answers.Distinct()) m.Answers.Add(legacyUnicast ? r with { CacheFlush = false } : r);
        foreach (var r in extra.Distinct().Where(e => !answers.Contains(e))) m.Additionals.Add(legacyUnicast ? r with { CacheFlush = false } : r);
        return m;
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udp is { } udp)
        {
            UdpReceiveResult packet;
            try { packet = await udp.ReceiveAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { continue; }
            if (packet.Buffer.Length > 9000) continue;
            var query = DnsMessage.TryDecode(packet.Buffer);
            if (query is null) continue;
            var legacy = packet.RemoteEndPoint.Port != Port;
            var answer = Answer(query, legacy);
            if (answer is null) continue;
            try
            {
                var bytes = answer.Encode();
                if (legacy || query.Questions.Any(q => q.UnicastResponse)) await udp.SendAsync(bytes, packet.RemoteEndPoint, ct);
                else await SendMulticastAsync(bytes);
            }
            catch (SocketException e) { log.LogDebug("mDNS send failed: {Message}", e.Message); }
            catch (ObjectDisposedException) { break; }
        }
    }

    private async Task AnnounceAsync(CancellationToken ct)
    {
        if (_ad is null) return;
        var bytes = Response(_ad).Encode();
        for (var i = 0; i < 2 && !ct.IsCancellationRequested; i++)
        {
            try { await SendMulticastAsync(bytes); } catch (SocketException) { } catch (ObjectDisposedException) { return; }
            try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task SendMulticastAsync(byte[] bytes)
    {
        if (_udp is not { } udp) return;
        var target = new IPEndPoint(Group, Port);
        if (_addresses.Count == 0)
        {
            await udp.SendAsync(bytes, target);
            return;
        }
        foreach (var ip in _addresses)
        {
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ip.GetAddressBytes());
            await udp.SendAsync(bytes, target);
        }
    }
}

public sealed record DiscoveredServer(string Instance, string Host, int Port, IReadOnlyList<IPAddress> Addresses, IReadOnlyDictionary<string, string> Txt);

/// <summary>Client side of discovery (used by tests and tools): sends a legacy-unicast PTR query and collects the answers.</summary>
public static class MdnsBrowser
{
    public static async Task<IReadOnlyList<DiscoveredServer>> BrowseAsync(TimeSpan wait, CancellationToken ct, IPAddress? target = null)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        var query = new DnsMessage { Id = (ushort)Random.Shared.Next(1, ushort.MaxValue) };
        query.Questions.Add(new DnsQuestion(MdnsDiscovery.ServiceType, DnsType.Ptr, false));
        await udp.SendAsync(query.Encode(), new IPEndPoint(target ?? MdnsDiscovery.Group, MdnsDiscovery.Port), ct);
        var found = new Dictionary<string, DiscoveredServer>();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(wait);
        while (!cts.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try { r = await udp.ReceiveAsync(cts.Token); }
            catch (OperationCanceledException) { break; }
            var m = DnsMessage.TryDecode(r.Buffer);
            if (m is null || !m.IsResponse) continue;
            var records = m.Answers.Concat(m.Additionals).ToList();
            foreach (var ptr in records.Where(x => x.Type == DnsType.Ptr && string.Equals(x.Name, MdnsDiscovery.ServiceType, StringComparison.OrdinalIgnoreCase)))
            {
                var instance = (string)ptr.Data;
                var srv = records.FirstOrDefault(x => x.Type == DnsType.Srv && x.Name == instance)?.Data as SrvData;
                if (srv is null) continue;
                var addrs = records.Where(x => x.Type == DnsType.A && string.Equals(x.Name, srv.Target, StringComparison.OrdinalIgnoreCase))
                    .Select(x => (IPAddress)x.Data).ToList();
                var txt = (records.FirstOrDefault(x => x.Type == DnsType.Txt && x.Name == instance)?.Data as string[] ?? Array.Empty<string>())
                    .Select(s => s.Split('=', 2)).ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "");
                found[instance] = new DiscoveredServer(instance, srv.Target, srv.Port, addrs, txt);
            }
        }
        return found.Values.ToList();
    }
}
