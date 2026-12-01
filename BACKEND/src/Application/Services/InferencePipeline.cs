using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Usage;
using Microsoft.Extensions.Logging;

namespace LocalAiServer.Application.Services;

public abstract record ChatEvent;

/// <summary>First event of every generation: the id a client uses to cancel it.</summary>
public sealed record ChatAccepted(string RequestId, string? ConversationId, string? ModelId) : ChatEvent;

/// <summary>The request waits in line; <see cref="Position"/> is 1-based. Sent again whenever the position changes.</summary>
public sealed record ChatQueued(int Position) : ChatEvent;

/// <summary>The request left the line. <see cref="LoadingModel"/> = the model is being loaded first (can take seconds).</summary>
public sealed record ChatStarted(bool LoadingModel, string ModelId) : ChatEvent;

public sealed record ChatToken(string Text) : ChatEvent;

public sealed record ChatUsage(int? PromptTokens, int? CompletionTokens, long QueuedMs, long? LoadMs, long? FirstTokenMs, long TotalMs, double? TokensPerSecond);

public sealed record ChatCompleted(string FinishReason, ChatUsage Usage) : ChatEvent;

public sealed record ChatFailed(string Code, string Message) : ChatEvent;

/// <summary>Generations in flight, so a client can stop its own (and only its own) request.</summary>
public sealed class ActiveRequests
{
    private readonly ConcurrentDictionary<string, (string DeviceId, CancellationTokenSource Cts)> _requests = new();

    public int Count => _requests.Count;

    internal void Add(string requestId, string deviceId, CancellationTokenSource cts) => _requests[requestId] = (deviceId, cts);

    internal void Remove(string requestId) => _requests.TryRemove(requestId, out _);

    /// <summary>Cancels a request owned by <paramref name="deviceId"/>. Another device's request is reported as not found.</summary>
    public bool Cancel(string requestId, string deviceId)
    {
        if (!_requests.TryGetValue(requestId, out var r) || r.DeviceId != deviceId) return false;
        r.Cts.Cancel();
        return true;
    }
}

/// <summary>
/// Runs one generation end to end: queue → ensure the model is loaded → stream tokens → measure → record usage. Shared by the chat API,
/// the OpenAI-compatible API and the host's test chat, so every path gets the same queue, limits, cancellation and metrics.
/// Events are produced on a channel so failures become a final <see cref="ChatFailed"/> event instead of a broken stream.
/// </summary>
public sealed class InferencePipeline(
    InferenceQueue queue,
    RuntimeCoordinator coordinator,
    ILocalInferenceRuntime runtime,
    SettingsService settings,
    IUsageRepository usage,
    ActiveRequests active,
    ITokenService tokens,
    IClock clock,
    ILogger<InferencePipeline> log)
{
    public sealed record Request(string DeviceId, string Source, IReadOnlyList<InferenceMessage> Messages, int? MaxTokens, double? Temperature,
        double? TopP = null, IReadOnlyList<string>? Stop = null, string? ConversationId = null);

    /// <summary>Called once at the end with the full text and its status (complete / partial) — used to persist the assistant message.</summary>
    public delegate Task Finished(string text, bool complete);

    public IAsyncEnumerable<ChatEvent> RunAsync(Request request, Finished? onFinished, CancellationToken ct)
    {
        var channel = Channel.CreateUnbounded<ChatEvent>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var requestId = tokens.NewId("req");
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        active.Add(requestId, request.DeviceId, cts);
        _ = Task.Run(async () =>
        {
            try { await ProduceAsync(requestId, request, channel.Writer, onFinished, cts.Token); }
            finally
            {
                active.Remove(requestId);
                channel.Writer.TryComplete();
                cts.Dispose();
            }
        }, CancellationToken.None);
        return channel.Reader.ReadAllAsync(CancellationToken.None);
    }

    private async Task ProduceAsync(string requestId, Request request, ChannelWriter<ChatEvent> output, Finished? onFinished, CancellationToken ct)
    {
        var started = clock.UtcNow;
        var sw = Stopwatch.StartNew();
        var s = await settings.GetAsync(CancellationToken.None);
        string? modelId = s.ActiveModelId;
        long queuedMs = 0;
        long? loadMs = null, firstTokenMs = null;
        int? promptTokens = null, completionTokens = null;
        double? tps = null;
        var text = new System.Text.StringBuilder();
        var status = UsageRecord.StatusOk;
        var generated = false;
        await output.WriteAsync(new ChatAccepted(requestId, request.ConversationId, modelId), CancellationToken.None);
        try
        {
            using var ticket = queue.Enter(request.DeviceId, s.MaxQueuedRequests, s.MaxQueuedPerDevice);
            var lastPosition = -1;
            while (!ticket.IsRunning)
            {
                var position = ticket.Position;
                if (position != lastPosition && position > 0)
                {
                    lastPosition = position;
                    await output.WriteAsync(new ChatQueued(position), CancellationToken.None);
                }
                try { await ticket.WaitAsync(ct).WaitAsync(TimeSpan.FromMilliseconds(500), ct); }
                catch (TimeoutException) { }
            }
            queuedMs = sw.ElapsedMilliseconds;

            var willLoad = coordinator.Status is not { State: RuntimeState.Ready } st || st.LoadedModelId != modelId;
            await output.WriteAsync(new ChatStarted(willLoad, modelId ?? "none"), CancellationToken.None);
            var loadSw = Stopwatch.StartNew();
            var (model, loaded) = await coordinator.EnsureReadyAsync(ct);
            modelId = model.Id;
            if (loaded) loadMs = loadSw.ElapsedMilliseconds;

            generated = true;
            var maxTokens = Math.Clamp(request.MaxTokens ?? s.MaxReplyTokens, 1, s.MaxReplyTokens);
            var inference = new InferenceRequest(request.Messages, maxTokens, request.Temperature, request.TopP, request.Stop);
            string finish = "stop";
            await foreach (var chunk in runtime.StreamChatAsync(inference, ct))
            {
                switch (chunk)
                {
                    case TextChunk t when t.Text.Length > 0:
                        firstTokenMs ??= sw.ElapsedMilliseconds;
                        text.Append(t.Text);
                        await output.WriteAsync(new ChatToken(t.Text), CancellationToken.None);
                        break;
                    case CompletionChunk c:
                        finish = c.FinishReason;
                        promptTokens = c.PromptTokens;
                        completionTokens = c.CompletionTokens;
                        tps = c.TokensPerSecond;
                        break;
                }
            }
            if (tps is null && completionTokens is > 0 && firstTokenMs is { } ft)
            {
                var genMs = Math.Max(1, sw.ElapsedMilliseconds - ft);
                tps = completionTokens.Value * 1000.0 / genMs;
            }
            await output.WriteAsync(new ChatCompleted(finish,
                new ChatUsage(promptTokens, completionTokens, queuedMs, loadMs, firstTokenMs, sw.ElapsedMilliseconds, tps is { } v ? Math.Round(v, 1) : null)),
                CancellationToken.None);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            status = UsageRecord.StatusCancelled;
            await output.WriteAsync(new ChatFailed(FriendlyErrors.Cancelled, FriendlyErrors.For(FriendlyErrors.Cancelled)), CancellationToken.None);
        }
        catch (Exception e) when (e is AppException or RuntimeException)
        {
            status = UsageRecord.StatusError;
            var code = RuntimeCoordinator.Code(e);
            log.LogWarning("Request {RequestId} from {Device} failed: {Code}", requestId, request.DeviceId, code);
            await output.WriteAsync(new ChatFailed(code, e.Message), CancellationToken.None);
        }
        catch (Exception e)
        {
            status = UsageRecord.StatusError;
            log.LogError(e, "Request {RequestId} failed unexpectedly", requestId);
            await output.WriteAsync(new ChatFailed(RuntimeErrors.InferenceFailed, FriendlyErrors.For(RuntimeErrors.InferenceFailed)), CancellationToken.None);
        }
        finally
        {
            if (onFinished is not null && text.Length > 0)
            {
                try { await onFinished(text.ToString(), status == UsageRecord.StatusOk); }
                catch (Exception e) { log.LogError(e, "Could not save the reply of {RequestId}", requestId); }
            }
            if (generated || status != UsageRecord.StatusOk)
            {
                try
                {
                    await usage.AddAsync(new UsageRecord(requestId, request.DeviceId, modelId ?? "none", request.Source, started, queuedMs, loadMs, firstTokenMs,
                        sw.ElapsedMilliseconds, promptTokens, completionTokens, tps is { } v ? Math.Round(v, 2) : null, status), CancellationToken.None);
                }
                catch (Exception e) { log.LogError(e, "Could not record usage of {RequestId}", requestId); }
            }
            log.LogInformation("Request {RequestId} device={Device} source={Source} model={Model} status={Status} queued={Queued}ms firstToken={First}ms total={Total}ms tokens={Tokens} tps={Tps}",
                requestId, request.DeviceId, request.Source, modelId, status, queuedMs, firstTokenMs, sw.ElapsedMilliseconds, completionTokens, tps);
        }
    }
}
