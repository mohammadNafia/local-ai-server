using System.Text.Json;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;

namespace LocalAiServer.Api.Http;

/// <summary>Maps stable error codes to HTTP statuses. Every error body is <c>{"error":{"code","message"}}</c>; the message is user-friendly.</summary>
public static class Errors
{
    public static int StatusFor(string code) => code switch
    {
        FriendlyErrors.Unauthorized or FriendlyErrors.DeviceRevoked => 401,
        FriendlyErrors.PairingDenied => 403,
        FriendlyErrors.NotFound => 404,
        FriendlyErrors.ConfirmationRequired => 409,
        FriendlyErrors.PairingExpired => 410,
        FriendlyErrors.ChecksumMismatch => 422,
        FriendlyErrors.QueueFull or FriendlyErrors.DeviceQueueFull or FriendlyErrors.TooManyAttempts => 429,
        FriendlyErrors.NotEnoughDisk => 507,
        FriendlyErrors.DownloadFailed => 502,
        RuntimeErrors.NoModel or RuntimeErrors.NotLoaded or RuntimeErrors.ModelNotInstalled or RuntimeErrors.ModelCorrupt or RuntimeErrors.LowMemory
            or RuntimeErrors.EngineNotInstalled or RuntimeErrors.Crashed or RuntimeErrors.StartFailed or RuntimeErrors.EngineDownloadFailed => 503,
        RuntimeErrors.InferenceFailed => 502,
        _ when code.StartsWith("PAIRING_", StringComparison.Ordinal) => 400,
        _ => 400,
    };

    public const long MaxBodyBytes = 1_000_000;

    public static IResult From(string code, string message) => Results.Json(new ErrorBody(new ErrorDetail(code, message)), statusCode: StatusFor(code));

    /// <summary>Global handler: known exceptions become friendly JSON errors; anything else is a 500 without internal details.</summary>
    public static void UseFriendlyErrors(this WebApplication app)
    {
        app.UseExceptionHandler(builder => builder.Run(async context =>
        {
            var e = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            var (code, message, status) = e switch
            {
                AppException a => (a.Code, a.Message, StatusFor(a.Code)),
                RuntimeException r => (r.Code, r.Message, StatusFor(r.Code)),
                DomainException d => (d.Code, d.Message, 400),
                BadHttpRequestException b when b.StatusCode == 413 => ("REQUEST_TOO_LARGE", "The request is too large.", 413),
                BadHttpRequestException or JsonException => (FriendlyErrors.ValidationFailed, "The request is malformed.", 400),
                _ => ("INTERNAL_ERROR", "Something went wrong on the server.", 500),
            };
            if (status == 500) app.Logger.LogError(e, "Unhandled error on {Path}", context.Request.Path);
            context.Response.StatusCode = status;
            await context.Response.WriteAsJsonAsync(new ErrorBody(new ErrorDetail(code, message)));
        }));
        app.Use(async (ctx, next) =>
        {
            // reject huge bodies early (models are never uploaded; chat requests are small). Content-Length is checked here for every host;
            // Kestrel additionally enforces the limit on chunked bodies.
            if (ctx.Request.ContentLength > MaxBodyBytes)
            {
                ctx.Response.StatusCode = 413;
                await ctx.Response.WriteAsJsonAsync(new ErrorBody(new ErrorDetail("REQUEST_TOO_LARGE", "The request is too large.")));
                return;
            }
            if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } f) f.MaxRequestBodySize = MaxBodyBytes;
            await next(ctx);
        });
    }
}
