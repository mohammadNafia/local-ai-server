using System.Text.Json;
using LocalAiServer.Application.Services;

namespace LocalAiServer.Api.Http;

/// <summary>
/// Server-Sent Events writer (ADR-005). Each chat event becomes <c>event: &lt;type&gt;\ndata: &lt;json&gt;\n\n</c> and is flushed at once, so tokens
/// reach the phone as they are generated. Closing the connection cancels the generation (the request-aborted token flows into the
/// pipeline).
/// </summary>
public static class Sse
{
    public static void Prepare(HttpResponse response)
    {
        response.ContentType = "text/event-stream; charset=utf-8";
        response.Headers.CacheControl = "no-cache, no-transform";
        response.Headers["X-Accel-Buffering"] = "no";
    }

    public static async Task WriteAsync(HttpResponse response, string type, object payload, JsonSerializerOptions json, CancellationToken ct)
    {
        await response.WriteAsync($"event: {type}\ndata: {JsonSerializer.Serialize(payload, json)}\n\n", ct);
        await response.Body.FlushAsync(ct);
    }

    public static (string Type, object Payload) Describe(ChatEvent e) => e switch
    {
        ChatAccepted a => ("accepted", new { requestId = a.RequestId, conversationId = a.ConversationId, modelId = a.ModelId }),
        ChatQueued q => ("queued", new { position = q.Position }),
        ChatStarted s => ("started", new { loadingModel = s.LoadingModel, modelId = s.ModelId }),
        ChatToken t => ("token", new { text = t.Text }),
        ChatCompleted c => ("done", new { finishReason = c.FinishReason, usage = c.Usage }),
        ChatFailed f => ("error", new { code = f.Code, message = f.Message }),
        _ => ("unknown", new { }),
    };
}
