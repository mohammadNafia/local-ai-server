using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Application.Services;
using LocalAiServer.Infrastructure.Security;
using Microsoft.Extensions.Logging;

namespace LocalAiServer.Infrastructure.Network;

/// <summary>
/// A per-process secret the relay connector attaches to the requests it replays on 127.0.0.1, so the server can tell "forwarded from the
/// internet relay" apart from "the host's own browser" and treat the former as a remote client (never as the host).
/// </summary>
public sealed class RelayForwardingKey
{
    public const string KeyHeader = "X-LAI-Relay-Key";
    public const string ClientHeader = "X-LAI-Relay-Client";

    public string Value { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public bool Matches(string? presented) =>
        presented is { Length: > 0 } && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(Value));
}

/// <summary>
/// Internet access without opening a port on the router: this computer dials OUT to the cloud over a WebSocket (wss://…/_lai/host),
/// presenting its own host secret (<see cref="HostIdentity"/>), and keeps it open. The cloud sends each request for /h/&lt;host id&gt;/…
/// down the tunnel; it is replayed against this server on 127.0.0.1 and the response is streamed back chunk by chunk (Server-Sent Events
/// included). The pairing key on screen is published so a device that types only the key is routed here. Reconnects with back-off; a
/// device closing its request cancels it here.
/// </summary>
public sealed class RelayConnector(
    ServerOptions options,
    RelayForwardingKey forwardingKey,
    HostIdentity identity,
    PairingService pairing,
    ILogger<RelayConnector> log) : IRemoteAccess, IAsyncDisposable
{
    private static readonly HashSet<string> ForwardedRequestHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "accept", "accept-language", "authorization", "cache-control", "if-modified-since", "if-none-match", "user-agent", "x-admin-key",
    };
    // the dashboard pages are served by the cloud; the admin API (/api/admin) is forwarded and guarded by the admin key on this computer
    private static readonly string[] BlockedPrefixes = ["/admin", "/swagger", "/openapi"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    // the server is on this computer: never route these calls through a proxy, no redirects, no decompression (bytes pass through)
    private readonly HttpClient _local = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.None })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _inFlight = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private (string Url, string? JoinToken)? _config;
    private ClientWebSocket? _socket;
    private bool _subscribed;

    public string? PublicUrl => _config?.Url;
    public string? HostId => _config is null ? null : identity.HostId;
    public string State { get; private set; } = "off";
    public string? LastError { get; private set; }
    public DateTimeOffset? ConnectedSince { get; private set; }

    public async Task ApplyAsync(bool enabled, string? relayUrl, string? joinToken)
    {
        await _applyLock.WaitAsync();
        try
        {
            if (!_subscribed)
            {
                pairing.CurrentChanged += t => _ = PublishPairingAsync(t);
                _subscribed = true;
            }
            (string, string?)? wanted = enabled && relayUrl is { Length: > 0 } ? (relayUrl.TrimEnd('/'), joinToken) : null;
            if (wanted == _config && (_loop is not null) == (wanted is not null)) return;
            await StopCoreAsync();
            _config = wanted;
            if (wanted is not { } w) return;
            _cts = new CancellationTokenSource();
            State = "connecting";
            LastError = null;
            _loop = Task.Run(() => RunAsync(w.Item1, w.Item2, _cts.Token));
        }
        finally { _applyLock.Release(); }
    }

    public async Task StopAsync()
    {
        await _applyLock.WaitAsync();
        try
        {
            await StopCoreAsync();
            _config = null;
        }
        finally { _applyLock.Release(); }
    }

    private async Task StopCoreAsync()
    {
        if (_cts is null) return;
        await _cts.CancelAsync();
        try { if (_loop is not null) await _loop; }
        catch (Exception) { /* the loop only ends by cancellation */ }
        _cts.Dispose();
        _cts = null;
        _loop = null;
        State = "off";
        ConnectedSince = null;
    }

    private async Task RunAsync(string relayUrl, string? joinToken, CancellationToken ct)
    {
        var wsUri = new UriBuilder(relayUrl) { Scheme = relayUrl.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws", Path = "/_lai/host" }.Uri;
        var delay = TimeSpan.FromSeconds(1);
        while (!ct.IsCancellationRequested)
        {
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Authorization", "Bearer " + identity.Secret);
            if (joinToken is { Length: > 0 }) ws.Options.SetRequestHeader("X-LAI-Join", joinToken);
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            try
            {
                State = "connecting";
                await ws.ConnectAsync(wsUri, ct);
                State = "connected";
                LastError = null;
                ConnectedSince = DateTimeOffset.UtcNow;
                delay = TimeSpan.FromSeconds(1);
                log.LogInformation("Connected to the cloud {Url} as host {HostId}", relayUrl, identity.HostId);
                _socket = ws;
                await PublishPairingAsync(pairing.Current);
                await ReceiveLoopAsync(ws, ct);
                if (!ct.IsCancellationRequested) LastError = ws.CloseStatusDescription is { Length: > 0 } d ? "Relay closed the connection: " + d : "Relay closed the connection.";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e) when (e is WebSocketException or HttpRequestException or IOException)
            {
                LastError = e.Message.Contains("401") ? "The cloud refused this computer: check the cloud access token." : "Cannot reach the cloud: " + e.Message;
                log.LogWarning("Internet relay: {Error}", LastError);
            }
            finally
            {
                _socket = null;
                ConnectedSince = null;
                foreach (var id in _inFlight.Keys) if (_inFlight.TryRemove(id, out var c)) c.Cancel();
                if (ws.State == WebSocketState.Open)
                    try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); }
                    catch (Exception) { /* closing anyway */ }
            }
            if (ct.IsCancellationRequested) break;
            State = "error";
            try { await Task.Delay(delay, ct); }
            catch (OperationCanceledException) { break; }
            delay = TimeSpan.FromSeconds(Math.Min(30, delay.TotalSeconds * 2));
        }
        State = "off";
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(buffer, ct);
            if (r.MessageType == WebSocketMessageType.Close) return;
            message.Write(buffer, 0, r.Count);
            if (message.Length > 4 * 1024 * 1024) throw new IOException("Relay message too large.");
            if (!r.EndOfMessage) continue;
            RelayMessage? msg;
            try { msg = JsonSerializer.Deserialize<RelayMessage>(message.GetBuffer().AsSpan(0, (int)message.Length), Json); }
            catch (JsonException) { msg = null; }
            message.SetLength(0);
            if (msg?.Id is not { Length: > 0 and <= 64 } id) continue;
            if (msg.T == "abort")
            {
                if (_inFlight.TryRemove(id, out var c)) c.Cancel();
            }
            else if (msg.T == "req")
            {
                var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (_inFlight.TryAdd(id, cts)) _ = Task.Run(() => ForwardAsync(ws, msg, cts));
            }
        }
    }

    private async Task ForwardAsync(ClientWebSocket ws, RelayMessage msg, CancellationTokenSource cts)
    {
        var id = msg.Id!;
        var ct = cts.Token;
        try
        {
            var path = msg.P ?? "/";
            if (!path.StartsWith('/') || path.StartsWith("//") || BlockedPrefixes.Any(b => path.Equals(b, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(b + "/", StringComparison.OrdinalIgnoreCase) || path.StartsWith(b + "?", StringComparison.OrdinalIgnoreCase)))
            {
                await SendHeadAndBodyAsync(ws, id, 403, "{\"error\":{\"code\":\"ADMIN_ONLY\",\"message\":\"Management is only available on the host computer.\"}}", ct);
                return;
            }
            using var req = new HttpRequestMessage(new HttpMethod(msg.M ?? "GET"), $"http://127.0.0.1:{options.Port}{path}");
            if (msg.B is { Length: > 0 } b)
            {
                req.Content = new ByteArrayContent(Convert.FromBase64String(b));
                if (msg.H?.TryGetValue("content-type", out var type) == true) req.Content.Headers.TryAddWithoutValidation("Content-Type", type);
            }
            if (msg.H is not null)
                foreach (var (k, v) in msg.H)
                    if (ForwardedRequestHeaders.Contains(k)) req.Headers.TryAddWithoutValidation(k, v);
            req.Headers.TryAddWithoutValidation(RelayForwardingKey.KeyHeader, forwardingKey.Value);
            req.Headers.TryAddWithoutValidation(RelayForwardingKey.ClientHeader, msg.Ip ?? "");

            using var res = await _local.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in res.Headers.Concat(res.Content.Headers)) headers[h.Key] = string.Join(", ", h.Value);
            await SendAsync(ws, new RelayMessage { T = "head", Id = id, S = (int)res.StatusCode, H = headers }, ct);

            await using var body = await res.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[16 * 1024];
            int n;
            while ((n = await body.ReadAsync(buffer, ct)) > 0)
                await SendAsync(ws, new RelayMessage { T = "data", Id = id, B = Convert.ToBase64String(buffer, 0, n) }, ct);
            await SendAsync(ws, new RelayMessage { T = "end", Id = id }, ct);
        }
        catch (OperationCanceledException) { /* the device went away or the tunnel closed: the local request is cancelled with it */ }
        catch (Exception e) when (e is HttpRequestException or IOException or WebSocketException or FormatException or ObjectDisposedException or InvalidOperationException)
        {
            log.LogDebug("Relay request {Id} failed: {Message}", id, e.Message);
            try { await SendAsync(ws, new RelayMessage { T = "err", Id = id, Msg = "The AI computer could not answer." }, CancellationToken.None); }
            catch (Exception) { /* tunnel gone */ }
        }
        finally
        {
            _inFlight.TryRemove(id, out _);
            cts.Dispose();
        }
    }

    /// <summary>Tells the cloud which pairing key leads here (or that none does). Ignored while not connected: sent again on connect.</summary>
    private async Task PublishPairingAsync(PairingTicket? ticket)
    {
        if (_socket is not { State: WebSocketState.Open } ws) return;
        try
        {
            await SendAsync(ws, new RelayMessage { T = "pairing", Id = "pairing", Key = ticket?.ManualCode, Exp = ticket?.ExpiresAt }, CancellationToken.None);
        }
        catch (Exception e) when (e is WebSocketException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            log.LogDebug("Could not publish the pairing key: {Message}", e.Message);
        }
    }

    private async Task SendHeadAndBodyAsync(ClientWebSocket ws, string id, int status, string jsonBody, CancellationToken ct)
    {
        await SendAsync(ws, new RelayMessage { T = "head", Id = id, S = status, H = new() { ["Content-Type"] = "application/json" } }, ct);
        await SendAsync(ws, new RelayMessage { T = "data", Id = id, B = Convert.ToBase64String(Encoding.UTF8.GetBytes(jsonBody)) }, ct);
        await SendAsync(ws, new RelayMessage { T = "end", Id = id }, ct);
    }

    private async Task SendAsync(ClientWebSocket ws, RelayMessage m, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(m, Json);
        await _sendLock.WaitAsync(ct);
        try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
        finally { _sendLock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _local.Dispose();
    }

    /// <summary>One tunnel frame. t: req | abort (cloud → here); head | data | end | err | pairing (here → cloud).</summary>
    public sealed class RelayMessage
    {
        public string? T { get; set; }
        public string? Id { get; set; }
        public string? M { get; set; }
        public string? P { get; set; }
        public Dictionary<string, string>? H { get; set; }
        public string? B { get; set; }
        public string? Ip { get; set; }
        public int? S { get; set; }
        public string? Msg { get; set; }
        public string? Key { get; set; }
        public DateTimeOffset? Exp { get; set; }
    }
}
