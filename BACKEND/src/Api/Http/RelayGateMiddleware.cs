using System.Net;
using LocalAiServer.Application.Services;
using LocalAiServer.Infrastructure.Network;

namespace LocalAiServer.Api.Http;

/// <summary>
/// Decides who a request really comes from when internet access is in use.
/// <list type="bullet">
/// <item>Requests replayed by the relay connector carry the per-process forwarding key: their remote address becomes the device's real
/// internet address, so they are never mistaken for the host (management stays refused) and rate limits and audit see the real client.</item>
/// <item>A forwarding header without the right key is refused.</item>
/// <item>Internet-only mode: while internet access is on, direct connections from other machines are refused; only the host's own
/// browser (loopback) and the relay get in.</item>
/// </list>
/// Runs before rate limiting and routing.
/// </summary>
public sealed class RelayGateMiddleware(RequestDelegate next, RelayForwardingKey key, SettingsService settings)
{
    public const string ViaRelayItem = "lai.viaRelay";

    public async Task InvokeAsync(HttpContext http)
    {
        var headers = http.Request.Headers;
        var direct = http.Connection.RemoteIpAddress;
        var directLoopback = direct is not null && IPAddress.IsLoopback(direct.IsIPv4MappedToIPv6 ? direct.MapToIPv4() : direct);

        if (headers.ContainsKey(RelayForwardingKey.KeyHeader))
        {
            if (!directLoopback || !key.Matches(headers[RelayForwardingKey.KeyHeader].ToString()))
            {
                await Refuse(http, 403, "FORBIDDEN", "This request was refused.");
                return;
            }
            var client = headers[RelayForwardingKey.ClientHeader].ToString();
            // never loopback: a relayed device must not count as the host, whatever address the relay reports
            http.Connection.RemoteIpAddress = IPAddress.TryParse(client, out var ip) && !IPAddress.IsLoopback(ip) ? ip : IPAddress.Any;
            headers.Remove(RelayForwardingKey.KeyHeader);
            headers.Remove(RelayForwardingKey.ClientHeader);
            headers.Remove(AdminAuthFilter.HeaderName);
            http.Items[ViaRelayItem] = true;
        }
        else if (!directLoopback && (await settings.GetAsync(http.RequestAborted)).RemoteAccessEnabled)
        {
            await Refuse(http, 403, "INTERNET_ONLY", "This server accepts devices only through its internet address. Scan the pairing QR code again.");
            return;
        }
        await next(http);
    }

    private static Task Refuse(HttpContext http, int status, string code, string message)
    {
        http.Response.StatusCode = status;
        return http.Response.WriteAsJsonAsync(new ErrorBody(new ErrorDetail(code, message)));
    }
}
