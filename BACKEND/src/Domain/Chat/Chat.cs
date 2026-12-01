namespace LocalAiServer.Domain.Chat;

public enum ChatRole
{
    System,
    User,
    Assistant,
}

public sealed record ChatMessage(ChatRole Role, string Content, DateTimeOffset CreatedAt, string Status = ChatMessage.StatusComplete)
{
    public const string StatusComplete = "complete";
    /// <summary>The generation was stopped (by the user, a disconnect, or an error) and holds only the text produced until then.</summary>
    public const string StatusPartial = "partial";
    public const int MaxUserMessageChars = 8000;
}

/// <summary>A conversation belongs to exactly one device; other devices can neither read nor continue it.</summary>
public sealed class Conversation(string id, string deviceId, string title, string? modelId, DateTimeOffset createdAt, DateTimeOffset updatedAt)
{
    public const int MaxTitleLength = 60;

    public string Id { get; } = id;
    public string DeviceId { get; } = deviceId;
    public string Title { get; private set; } = title;
    public string? ModelId { get; private set; } = modelId;
    public DateTimeOffset CreatedAt { get; } = createdAt;
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;

    public bool IsOwnedBy(string deviceId) => string.Equals(DeviceId, deviceId, StringComparison.Ordinal);

    public void Touch(DateTimeOffset now, string? modelId)
    {
        UpdatedAt = now;
        if (modelId is not null) ModelId = modelId;
    }

    public static string TitleFrom(string firstMessage)
    {
        var line = (firstMessage ?? string.Empty).ReplaceLineEndings("\n").Split('\n')
            .Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? string.Empty;
        if (line.Length == 0) return "New chat";
        return line.Length > MaxTitleLength ? line[..(MaxTitleLength - 1)].TrimEnd() + "…" : line;
    }
}

/// <summary>
/// Keeps a prompt inside the model's context window. Token counts are estimated (no tokenizer in the server): about 3 characters per token,
/// which over-estimates English (~4) and is close for code and Arabic, so the estimate errs on the safe side.
/// <para>Rules: the system message is always kept; the newest user message is always kept (it is already length-limited); older messages
/// are dropped oldest-first, in whole messages, until the history fits the budget left after the reply reservation.</para>
/// </summary>
public static class ContextWindow
{
    public const double CharsPerToken = 3.0;
    /// <summary>Per-message overhead of chat templates (role markers, separators).</summary>
    public const int TokensPerMessage = 6;

    public static int EstimateTokens(string text) => (int)Math.Ceiling((text?.Length ?? 0) / CharsPerToken) + TokensPerMessage;

    public static IReadOnlyList<ChatMessage> Fit(ChatMessage system, IReadOnlyList<ChatMessage> history, int contextTokens, int replyTokens)
    {
        if (history.Count == 0) return new[] { system };
        var budget = contextTokens - replyTokens - EstimateTokens(system.Content);
        var kept = new List<ChatMessage>();
        var newest = history[^1];
        budget -= EstimateTokens(newest.Content);
        for (var i = history.Count - 2; i >= 0; i--)
        {
            var cost = EstimateTokens(history[i].Content);
            if (cost > budget) break;
            budget -= cost;
            kept.Add(history[i]);
        }
        kept.Reverse();
        // a conversation must not start with an assistant turn: some chat templates reject it
        while (kept.Count > 0 && kept[0].Role == ChatRole.Assistant) kept.RemoveAt(0);
        var result = new List<ChatMessage>(kept.Count + 2) { system };
        result.AddRange(kept);
        result.Add(newest);
        return result;
    }
}
