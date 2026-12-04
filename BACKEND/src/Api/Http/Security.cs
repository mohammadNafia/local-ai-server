using System.Net;
using LocalAiServer.Application;
using LocalAiServer.Application.Services;
using LocalAiServer.Domain.Devices;
using LocalAiServer.Infrastructure.Security;

namespace LocalAiServer.Api.Http;

/// <summary>
/// Device authentication for the LAN API: <c>Authorization: Bearer lai_…</c>. Every request after pairing passes through here; there is
/// no unauthenticated route to the model.
/// </summary>
public sealed class DeviceAuthFilter(DeviceService devices) : IEndpointFilter
{
    public const string DeviceKey = "lai.device";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var device = await devices.AuthenticateAsync(BearerToken(http), ClientAddress(http), http.RequestAborted);
        http.Items[DeviceKey] = device;
        return await next(context);
    }

    public static string? BearerToken(HttpContext http)
    {
        var h = http.Request.Headers.Authorization.ToString();
        return h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? h[7..].Trim() : null;
    }

    public static string? ClientAddress(HttpContext http) => http.Connection.RemoteIpAddress is { } ip
        ? (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString()
        : null;
}

public static class HttpContextDeviceExtensions
{
    public static Device Device(this HttpContext http) =>
        http.Items[DeviceAuthFilter.DeviceKey] as Device ?? throw new AppException(FriendlyErrors.Unauthorized);
}

/// <summary>
/// Host (admin) API protection, three checks that must all pass:
/// <list type="number">
/// <item>the connection comes from this computer (loopback), or from the online dashboard through the cloud when the owner allows it
/// (Settings → "Manage from the online dashboard"): phones on the LAN can never reach management;</item>
/// <item>the Host header is a loopback name (blocks DNS-rebinding pages that point a public name at 127.0.0.1);</item>
/// <item>the <c>X-Admin-Key</c> header matches <c>admin.key</c> (a web page in the user's browser cannot know it).</item>
/// </list>
/// </summary>
public sealed class AdminAuthFilter(AdminKeyStore keys, SettingsService settings) : IEndpointFilter
{
    public const string HeaderName = "X-Admin-Key";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        // on this computer: loopback + loopback Host name; through the cloud (online dashboard): only if the owner allows it
        var place = IsLoopback(http) && IsLoopbackHost(http)
                    || http.Items.ContainsKey(RelayGateMiddleware.ViaRelayItem) && (await settings.GetAsync(http.RequestAborted)).RemoteAdminEnabled;
        if (!place || !keys.Matches(http.Request.Headers[HeaderName].ToString()))
            return Results.Json(new ErrorBody(new ErrorDetail("ADMIN_ONLY", "Management is only available on the host computer.")), statusCode: 403);
        return await next(context);
    }

    public static bool IsLoopback(HttpContext http) => http.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip);

    public static bool IsLoopbackHost(HttpContext http)
    {
        var host = http.Request.Host.Host;
        return host is "localhost" or "127.0.0.1" or "[::1]" or "::1";
    }
}

public sealed record ErrorDetail(string Code, string Message);

public sealed record ErrorBody(ErrorDetail Error);

/// <summary>Adds conservative browser security headers to every response.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var h = context.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h["Cross-Origin-Opener-Policy"] = "same-origin";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        if (!context.Request.Path.StartsWithSegments("/swagger"))
            h["Content-Security-Policy"] =
                "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
        return next(context);
    }
}
