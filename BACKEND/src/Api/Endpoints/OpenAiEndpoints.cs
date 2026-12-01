using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LocalAiServer.Api.Http;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Application.Services;
using LocalAiServer.Domain.Chat;
using LocalAiServer.Domain.Usage;

namespace LocalAiServer.Api.Endpoints;

/// <summary>
/// Optional OpenAI-compatible endpoints (ADR-007): <c>GET /v1/models</c> and <c>POST /v1/chat/completions</c> (streaming and not). Any
/// OpenAI SDK can use the host with <c>base_url = http://&lt;host&gt;:47800/v1</c> and a paired device token as the API key.
/// <para>Same guarantees as the native API: authentication, queue, limits, cancellation on disconnect, usage metrics, and the runtime date
/// context (merged into ONE leading system message — some chat templates reject a second system message).</para>
/// Unsupported: tools/function calling, images, n &gt; 1, logprobs. The server always answers with the host's active model.
/// </summary>
public static class OpenAiEndpoints
{
    public const int MaxMessages = 200;
    public const int MaxTotalChars = 200_000;

    public static void MapOpenAiEndpoints(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/v1").WithTags("OpenAI-compatible").AddEndpointFilter<DeviceAuthFilter>()
            .AddEndpointFilter(async (ctx, next) =>
            {
                var s = await ctx.HttpContext.RequestServices.GetRequiredService<SettingsService>().GetAsync(ctx.HttpContext.RequestAborted);
                return s.OpenAiApiEnabled ? await next(ctx) : OpenAiError(404, "The OpenAI-compatible API is turned off on this server.", "not_found");
            })
            .RequireRateLimiting(RateLimits.DeviceApi);

        v1.MapGet("/models", (IModelCatalog catalog, IModelStore store) => Results.Json(new
        {
            @object = "list",
            data = catalog.Models.Where(m => store.GetState(m) == ModelFileState.Installed)
                .Select(m => new { id = m.Id, @object = "model", created = 0, owned_by = "local-ai-server" }),
        })).WithSummary("Installed models, OpenAI format.");

        v1.MapPost("/chat/completions", HandleAsync).WithSummary("OpenAI-style chat completion (stream or not).");
    }

    private static async Task HandleAsync(HttpContext http, InferencePipeline pipeline, SettingsService settings, IClock clock)
    {
        var ct = http.RequestAborted;
        JsonObject? body;
        try { body = await JsonNode.ParseAsync(http.Request.Body, cancellationToken: ct) as JsonObject; }
        catch (JsonException) { body = null; }
        if (body is null)
        {
            await OpenAiError(400, "The request body must be a JSON object.", "invalid_request_error").ExecuteAsync(http);
            return;
        }
        var s = await settings.GetAsync(ct);
        var (messages, error) = ParseMessages(body, RuntimeContextBuilder.SystemMessage(clock, s));
        if (error is not null)
        {
            await OpenAiError(400, error, "invalid_request_error").ExecuteAsync(http);
            return;
        }
        if (body["model"] is JsonValue mv && mv.TryGetValue<string>(out var requested) && requested.Length > 0
            && !string.Equals(requested, s.ActiveModelId, StringComparison.OrdinalIgnoreCase) && requested is not ("local" or "default"))
        {
            await OpenAiError(404, $"Model '{requested}' is not the active model on this server. Use '{s.ActiveModelId}' (see GET /v1/models).", "model_not_found")
                .ExecuteAsync(http);
            return;
        }
        int? maxTokens = Int(body["max_completion_tokens"]) ?? Int(body["max_tokens"]);
        var temperature = Dbl(body["temperature"]);
        var topP = Dbl(body["top_p"]);
        if (maxTokens is < 1 || temperature is < 0 or > 2 || topP is <= 0 or > 1)
        {
            await OpenAiError(400, "max_tokens must be positive, temperature between 0 and 2, top_p in (0, 1].", "invalid_request_error").ExecuteAsync(http);
            return;
        }
        var estimated = messages!.Sum(m => ContextWindow.EstimateTokens(m.Content));
        if (estimated + Math.Min(maxTokens ?? s.MaxReplyTokens, s.MaxReplyTokens) > s.ContextTokens)
        {
            await OpenAiError(400, $"The conversation is too long for this server's context window ({s.ContextTokens} tokens).", "context_length_exceeded")
                .ExecuteAsync(http);
            return;
        }
        var stop = body["stop"] switch
        {
            JsonValue v when v.TryGetValue<string>(out var one) => new[] { one },
            JsonArray a => a.Select(x => x?.GetValue<string>() ?? "").Where(x => x.Length > 0).Take(4).ToArray(),
            _ => null,
        };
        var stream = body["stream"] is JsonValue sv && sv.TryGetValue<bool>(out var b) && b;
        var includeUsage = body["stream_options"]?["include_usage"] is JsonValue iu && iu.TryGetValue<bool>(out var u) && u;
        var request = new InferencePipeline.Request(http.Device().Id, UsageRecord.SourceOpenAi, messages!, maxTokens, temperature, topP, stop);
        var events = pipeline.RunAsync(request, null, ct);
        var created = clock.UtcNow.ToUnixTimeSeconds();

        if (!stream)
        {
            var text = new StringBuilder();
            string id = "chatcmpl", model = s.ActiveModelId ?? "local";
            await foreach (var e in events)
            {
                switch (e)
                {
                    case ChatAccepted a: id = "chatcmpl-" + a.RequestId; break;
                    case ChatStarted st: model = st.ModelId; break;
                    case ChatToken t: text.Append(t.Text); break;
                    case ChatFailed f:
                        await OpenAiError(Errors.StatusFor(f.Code), f.Message, f.Code.ToLowerInvariant()).ExecuteAsync(http);
                        return;
                    case ChatCompleted c:
                        await Results.Json(new
                        {
                            id, @object = "chat.completion", created, model,
                            choices = new[] { new { index = 0, message = new { role = "assistant", content = text.ToString() }, finish_reason = Finish(c.FinishReason) } },
                            usage = new { prompt_tokens = c.Usage.PromptTokens ?? 0, completion_tokens = c.Usage.CompletionTokens ?? 0,
                                total_tokens = (c.Usage.PromptTokens ?? 0) + (c.Usage.CompletionTokens ?? 0) },
                        }).ExecuteAsync(http);
                        return;
                }
            }
            return;
        }

        Sse.Prepare(http.Response);
        var chunkId = "chatcmpl";
        var modelId = s.ActiveModelId ?? "local";
        var sentRole = false;
        async Task Data(object o)
        {
            await http.Response.WriteAsync("data: " + JsonSerializer.Serialize(o) + "\n\n", ct);
            await http.Response.Body.FlushAsync(ct);
        }
        object Chunk(object delta, string? finish) => new
        {
            id = chunkId, @object = "chat.completion.chunk", created, model = modelId,
            choices = new[] { new { index = 0, delta, finish_reason = finish } },
        };
        try
        {
            await foreach (var e in events)
            {
                switch (e)
                {
                    case ChatAccepted a: chunkId = "chatcmpl-" + a.RequestId; break;
                    case ChatStarted st: modelId = st.ModelId; break;
                    case ChatToken t:
                        if (!sentRole) { await Data(Chunk(new { role = "assistant", content = "" }, null)); sentRole = true; }
                        await Data(Chunk(new { content = t.Text }, null));
                        break;
                    case ChatFailed f:
                        await Data(new { error = new { message = f.Message, type = "server_error", code = f.Code.ToLowerInvariant() } });
                        break;
                    case ChatCompleted c:
                        await Data(Chunk(new { }, Finish(c.FinishReason)));
                        if (includeUsage)
                            await Data(new
                            {
                                id = chunkId, @object = "chat.completion.chunk", created, model = modelId, choices = Array.Empty<object>(),
                                usage = new { prompt_tokens = c.Usage.PromptTokens ?? 0, completion_tokens = c.Usage.CompletionTokens ?? 0,
                                    total_tokens = (c.Usage.PromptTokens ?? 0) + (c.Usage.CompletionTokens ?? 0) },
                            });
                        break;
                }
            }
            await http.Response.WriteAsync("data: [DONE]\n\n", ct);
            await http.Response.Body.FlushAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (IOException) when (ct.IsCancellationRequested) { }
    }

    /// <summary>
    /// Validates OpenAI messages and returns them with ONE leading system message: the server's instructions + runtime date context, then
    /// any client system/developer messages. Content may be a string or an array of <c>{type:"text"}</c> parts.
    /// </summary>
    public static (List<InferenceMessage>? Messages, string? Error) ParseMessages(JsonObject body, string serverSystem)
    {
        if (body["messages"] is not JsonArray arr || arr.Count == 0) return (null, "'messages' must be a non-empty array.");
        if (arr.Count > MaxMessages) return (null, $"At most {MaxMessages} messages are allowed.");
        var system = new StringBuilder(serverSystem);
        var rest = new List<InferenceMessage>();
        var total = 0;
        foreach (var node in arr)
        {
            if (node is not JsonObject m || m["role"] is not JsonValue rv || !rv.TryGetValue<string>(out var role)) return (null, "Each message needs a 'role'.");
            string content;
            switch (m["content"])
            {
                case JsonValue v when v.TryGetValue<string>(out var str): content = str; break;
                case JsonArray parts:
                    var sb = new StringBuilder();
                    foreach (var p in parts)
                    {
                        if (p?["type"]?.GetValue<string>() != "text") return (null, "Only text content is supported.");
                        sb.Append(p["text"]?.GetValue<string>());
                    }
                    content = sb.ToString();
                    break;
                case null when role == "assistant": content = ""; break;
                default: return (null, "Message content must be a string or text parts.");
            }
            total += content.Length;
            if (total > MaxTotalChars) return (null, "The messages are too long.");
            switch (role)
            {
                case "system" or "developer": system.Append("\n\n").Append(content); break;
                case "user" or "assistant": rest.Add(new InferenceMessage(role, content)); break;
                default: return (null, $"Role '{role}' is not supported (tools are not available on this server).");
            }
        }
        if (rest.Count == 0 || rest[^1].Role != "user") return (null, "The last message must be from the user.");
        rest.Insert(0, new InferenceMessage("system", system.ToString()));
        return (rest, null);
    }

    private static string Finish(string f) => f is "length" ? "length" : "stop";

    private static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    private static double? Dbl(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    public static IResult OpenAiError(int status, string message, string code) =>
        Results.Json(new { error = new { message, type = status == 401 ? "authentication_error" : "invalid_request_error", code } }, statusCode: status);
}
