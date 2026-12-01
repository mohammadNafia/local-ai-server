using System.Text;
using System.Text.Json;
using LocalAiServer.Api.Http;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Application.Services;
using LocalAiServer.Domain.Chat;
using LocalAiServer.Domain.Usage;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace LocalAiServer.Api.Endpoints;

public sealed record ChatRequestBody(string? ConversationId, string? Message, int? MaxTokens, double? Temperature);

public sealed record ChatResponse(string RequestId, string? ConversationId, string? ModelId, string Reply, string FinishReason, ChatUsage? Usage);

public sealed record ConversationDto(string Id, string Title, string? ModelId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public static ConversationDto From(Conversation c) => new(c.Id, c.Title, c.ModelId, c.CreatedAt, c.UpdatedAt);
}

public sealed record MessageDto(string Role, string Content, DateTimeOffset CreatedAt, string Status)
{
    public static MessageDto From(ChatMessage m) => new(m.Role.ToString().ToLowerInvariant(), m.Content, m.CreatedAt, m.Status);
}

public sealed record NewConversationBody(string? Title);

/// <summary>The paired-device API (Bearer token). Conversations and requests are always scoped to the calling device.</summary>
public static class DeviceEndpoints
{
    public static void MapDeviceEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").WithTags("Device").AddEndpointFilter<DeviceAuthFilter>().RequireRateLimiting(RateLimits.DeviceApi);

        api.MapGet("/me", (HttpContext http) =>
        {
            var d = http.Device();
            return Results.Json(new { id = d.Id, displayName = d.DisplayName, platform = d.Platform, createdAt = d.CreatedAt });
        }).WithSummary("Who am I (validates the token).");

        api.MapGet("/server", async (SettingsService settings, RuntimeCoordinator coordinator, InferenceQueue queue, IModelCatalog catalog, ServerOptions options,
            CancellationToken ct) =>
        {
            var s = await settings.GetAsync(ct);
            var rt = coordinator.Status;
            var model = s.ActiveModelId is { } id ? catalog.Find(id) : null;
            return Results.Json(new
            {
                name = s.ServerName,
                version = options.Version,
                model = model is null ? null : new { id = model.Id, displayName = model.DisplayName, parameters = model.Parameters },
                runtime = rt.State.ToString().ToLowerInvariant(),
                ready = rt.State == RuntimeState.Ready && rt.LoadedModelId == s.ActiveModelId,
                queue = new { running = queue.Running, waiting = queue.Waiting },
                maxMessageChars = ChatMessage.MaxUserMessageChars,
            });
        }).WithSummary("Server name, active model and readiness.");

        api.MapGet("/models", async (SettingsService settings, IModelCatalog catalog, IModelStore store, RuntimeCoordinator coordinator, CancellationToken ct) =>
        {
            var s = await settings.GetAsync(ct);
            return Results.Json(catalog.Models.Where(m => store.GetState(m) == ModelFileState.Installed).Select(m => new
            {
                id = m.Id, displayName = m.DisplayName, tier = m.Tier.ToString(), parameters = m.Parameters,
                active = m.Id == s.ActiveModelId, loaded = m.Id == coordinator.Status.LoadedModelId,
            }));
        }).WithSummary("Installed models (the host chooses which one is active).");

        api.MapGet("/conversations", async (HttpContext http, ChatService chat, CancellationToken ct) =>
            Results.Json((await chat.ListAsync(http.Device().Id, ct)).Select(ConversationDto.From)));

        api.MapPost("/conversations", async (NewConversationBody? body, HttpContext http, ChatService chat, CancellationToken ct) =>
            Results.Json(ConversationDto.From(await chat.CreateAsync(http.Device().Id, body?.Title, ct)), statusCode: 201));

        api.MapGet("/conversations/{id}", async (string id, HttpContext http, ChatService chat, CancellationToken ct) =>
        {
            var (c, messages) = await chat.GetAsync(http.Device().Id, id, ct);
            return Results.Json(new { conversation = ConversationDto.From(c), messages = messages.Select(MessageDto.From) });
        });

        api.MapPost("/conversations/{id}/clear", async (string id, HttpContext http, ChatService chat, CancellationToken ct) =>
        {
            await chat.ClearAsync(http.Device().Id, id, ct);
            return Results.NoContent();
        });

        api.MapDelete("/conversations/{id}", async (string id, HttpContext http, ChatService chat, CancellationToken ct) =>
        {
            await chat.DeleteAsync(http.Device().Id, id, ct);
            return Results.NoContent();
        });

        api.MapPost("/chat", (ChatRequestBody body, HttpContext http, ChatService chat, CancellationToken ct) =>
                CompleteAsync(http.Device().Id, UsageRecord.SourceChat, body, chat, ct))
            .WithSummary("Ask and wait for the whole answer.");

        api.MapPost("/chat/stream", (ChatRequestBody body, HttpContext http, ChatService chat, IOptions<JsonOptions> json) =>
                StreamAsync(http, http.Device().Id, UsageRecord.SourceChat, body, chat, json.Value.SerializerOptions))
            .WithSummary("Ask and receive the answer as Server-Sent Events: accepted, queued*, started, token*, done | error.");

        api.MapPost("/chat/{requestId}/cancel", (string requestId, HttpContext http, ActiveRequests active) =>
                active.Cancel(requestId, http.Device().Id) ? Results.Json(new { cancelled = true }) : Errors.From(FriendlyErrors.NotFound, FriendlyErrors.For(FriendlyErrors.NotFound)))
            .WithSummary("Stop one of this device's own generations.");
    }

    internal static async Task<IResult> CompleteAsync(string deviceId, string source, ChatRequestBody body, ChatService chat, CancellationToken ct)
    {
        var events = await chat.SendAsync(deviceId, source, new ChatInput(body.ConversationId, body.Message ?? "", body.MaxTokens, body.Temperature), ct);
        var text = new StringBuilder();
        ChatAccepted? accepted = null;
        await foreach (var e in events)
        {
            switch (e)
            {
                case ChatAccepted a: accepted = a; break;
                case ChatToken t: text.Append(t.Text); break;
                case ChatFailed f: return Errors.From(f.Code, f.Message);
                case ChatCompleted c:
                    return Results.Json(new ChatResponse(accepted!.RequestId, accepted.ConversationId, accepted.ModelId, text.ToString(), c.FinishReason, c.Usage));
            }
        }
        return Errors.From(RuntimeErrors.InferenceFailed, FriendlyErrors.For(RuntimeErrors.InferenceFailed));
    }

    internal static async Task StreamAsync(HttpContext http, string deviceId, string source, ChatRequestBody body, ChatService chat, JsonSerializerOptions json)
    {
        var ct = http.RequestAborted;
        // validation errors are returned as normal JSON errors before the stream starts
        var events = await chat.SendAsync(deviceId, source, new ChatInput(body.ConversationId, body.Message ?? "", body.MaxTokens, body.Temperature), ct);
        Sse.Prepare(http.Response);
        try
        {
            await foreach (var e in events)
            {
                var (type, payload) = Sse.Describe(e);
                await Sse.WriteAsync(http.Response, type, payload, json, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (IOException) when (ct.IsCancellationRequested) { }
    }
}
