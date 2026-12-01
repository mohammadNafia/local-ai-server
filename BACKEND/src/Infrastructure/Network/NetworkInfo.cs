using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using LocalAiServer.Application.Abstractions;

namespace LocalAiServer.Infrastructure.Network;

/// <summary>
/// Picks the addresses a phone on the same Wi-Fi can reach: up, non-loopback IPv4 on Wi-Fi/Ethernet, adapters with a default gateway
/// first, virtual adapters (Hyper-V, WSL, VirtualBox, VPN tunnels) last. Link-local (169.254.x.x) addresses are skipped.
/// </summary>
public sealed class NetworkInfo : INetworkInfo
{
    /// <summary>
    /// Addresses to show and advertise. When at least one real adapter has a default gateway (the normal Wi-Fi/Ethernet case), only those are
    /// returned: virtual adapters (WSL, Hyper-V, hotspot/ICS) would only confuse users and phones cannot reach them.
    /// </summary>
    public IReadOnlyList<string> LanAddresses()
    {
        var all = Candidates();
        var primary = all.Where(c => c.Score >= 100).ToList();
        return (primary.Count > 0 ? primary : all).Select(c => c.Address.ToString()).Distinct().ToList();
    }

    public static IReadOnlyList<(IPAddress Address, NetworkInterface Nic, int Score)> Candidates()
    {
        var list = new List<(IPAddress, NetworkInterface, int)>();
        NetworkInterface[] nics;
        try { nics = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return list; }
        foreach (var nic in nics)
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            IPInterfaceProperties props;
            try { props = nic.GetIPProperties(); }
            catch (NetworkInformationException) { continue; }
            var hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            var desc = (nic.Description + " " + nic.Name).ToLowerInvariant();
            var isVirtual = desc.Contains("virtual") || desc.Contains("hyper-v") || desc.Contains("vethernet") || desc.Contains("wsl") || desc.Contains("vmware")
                            || desc.Contains("vpn") || desc.Contains("tap-") || desc.Contains("loopback") || desc.Contains("bluetooth");
            foreach (var ua in props.UnicastAddresses)
            {
                var ip = ua.Address;
                if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip)) continue;
                var bytes = ip.GetAddressBytes();
                if (bytes[0] == 169 && bytes[1] == 254) continue;
                var score = (hasGateway ? 100 : 0) + (isVirtual ? -50 : 0)
                            + (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 10 : 0)
                            + (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 8 : 0)
                            + (IsPrivate(bytes) ? 5 : 0);
                list.Add((ip, nic, score));
            }
        }
        return list.OrderByDescending(x => x.Item3).ToList();
    }

    public static bool IsPrivate(byte[] b) => b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
}
