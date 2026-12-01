namespace LocalAiServer.Domain.Usage;

/// <summary>One inference request, measured. Times are milliseconds; token counts come from the engine when it reports them.</summary>
public sealed record UsageRecord(
    string RequestId,
    string DeviceId,
    string ModelId,
    string Source,
    DateTimeOffset StartedAt,
    long QueuedMs,
    long? LoadMs,
    long? FirstTokenMs,
    long TotalMs,
    int? PromptTokens,
    int? CompletionTokens,
    double? TokensPerSecond,
    string Status)
{
    public const string SourceChat = "chat";
    public const string SourceOpenAi = "openai";
    public const string SourceHost = "host";

    public const string StatusOk = "ok";
    public const string StatusCancelled = "cancelled";
    public const string StatusError = "error";
}
