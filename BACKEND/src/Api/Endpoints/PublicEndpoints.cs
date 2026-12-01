using LocalAiServer.Api.Http;
using LocalAiServer.Application;
using LocalAiServer.Application.Services;
using LocalAiServer.Domain.Pairing;

namespace LocalAiServer.Api.Endpoints;

public sealed record PairRequestBody(string? Code, string? DeviceName, string? Platform);

public sealed record PairResponse(string RequestId, string PollSecret, string Status, DateTimeOffset ExpiresAt);

public sealed record PairConfirmBody(string? RequestId, string? PollSecret);

public sealed record PairConfirmResponse(string Status, string? DeviceId, string? Token, string? DeviceName, string? ServerName);

/// <summary>The only routes a device can call without a token: health, basic info, and the two pairing steps (rate limited).</summary>
public static class PublicEndpoints
{
    public static void MapPublicEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").WithTags("Public");

        api.MapGet("/health", async (ServerStatusService status, CancellationToken ct) =>
        {
            var h = await status.HealthAsync(ct);
            return Results.Json(new { server = h.Server, runtime = h.Runtime, model = h.Model, database = h.Database });
        }).WithSummary("Minimal health (no details, no authentication).");

        api.MapGet("/info", async (SettingsService settings, ServerOptions options, CancellationToken ct) =>
        {
            var s = await settings.GetAsync(ct);
            return Results.Json(new { name = s.ServerName, version = options.Version, product = "Local AI Server", pairingRequired = true, openAiCompatible = s.OpenAiApiEnabled });
        }).WithSummary("Identifies a Local AI Server (used by discovery and the client page). No secrets.");

        api.MapPost("/pair", async (PairRequestBody body, PairingService pairing, HttpContext http, CancellationToken ct) =>
        {
            var r = await pairing.ClaimAsync(body.Code ?? "", body.DeviceName ?? "", body.Platform ?? "unknown", DeviceAuthFilter.ClientAddress(http), ct);
            return Results.Json(new PairResponse(r.RequestId, r.PollSecret, Status(r.Status), r.ExpiresAt), statusCode: 202);
        }).RequireRateLimiting(RateLimits.Pairing)
          .WithSummary("Step 1: present the QR link code (or 6-digit code) and a device name. Returns a request id + private poll secret.");

        api.MapPost("/pair/confirm", async (PairConfirmBody body, PairingService pairing, SettingsService settings, CancellationToken ct) =>
        {
            var r = await pairing.ConfirmAsync(body.RequestId ?? "", body.PollSecret ?? "", ct);
            if (r.Status == PairingRequestStatus.Pending)
                return Results.Json(new PairConfirmResponse("pending", null, null, r.DeviceName, null), statusCode: 202);
            var s = await settings.GetAsync(ct);
            return Results.Json(new PairConfirmResponse("paired", r.DeviceId, r.Token, r.DeviceName, s.ServerName));
        }).RequireRateLimiting(RateLimits.Confirm)
          .WithSummary("Step 2: poll until the host approves; the device token is returned exactly once.");
    }

    public static string Status(PairingRequestStatus s) => s switch
    {
        PairingRequestStatus.Pending => "pending",
        PairingRequestStatus.Approved => "approved",
        PairingRequestStatus.Denied => "denied",
        PairingRequestStatus.Expired => "expired",
        _ => "completed",
    };
}
