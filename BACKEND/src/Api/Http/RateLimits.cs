using System.Threading.RateLimiting;
using LocalAiServer.Application;
using Microsoft.AspNetCore.RateLimiting;

namespace LocalAiServer.Api.Http;

/// <summary>
/// Per-client-address limits. Pairing is the only place a guessable secret (the 6-digit code) is accepted, so it is limited hardest:
/// 10 attempts a minute per address, on top of the 5-wrong-codes rule that burns the on-screen code.
/// </summary>
public static class RateLimits
{
    public const string Pairing = "pairing";
    public const string Confirm = "pairing-confirm";
    public const string DeviceApi = "device-api";

    public static IServiceCollection AddLocalAiRateLimits(this IServiceCollection services) => services.AddRateLimiter(o =>
    {
        o.RejectionStatusCode = 429;
        o.OnRejected = async (ctx, ct) =>
        {
            ctx.HttpContext.Response.StatusCode = 429;
            await ctx.HttpContext.Response.WriteAsJsonAsync(new ErrorBody(new ErrorDetail(FriendlyErrors.TooManyAttempts, FriendlyErrors.For(FriendlyErrors.TooManyAttempts))), ct);
        };
        o.AddPolicy(Pairing, http => RateLimitPartition.GetFixedWindowLimiter(Key(http),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        o.AddPolicy(Confirm, http => RateLimitPartition.GetFixedWindowLimiter(Key(http),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        o.AddPolicy(DeviceApi, http => RateLimitPartition.GetTokenBucketLimiter(Key(http),
            _ => new TokenBucketRateLimiterOptions { TokenLimit = 120, TokensPerPeriod = 20, ReplenishmentPeriod = TimeSpan.FromSeconds(1), QueueLimit = 0 }));
    });

    private static string Key(HttpContext http) => DeviceAuthFilter.ClientAddress(http) ?? "unknown";
}
