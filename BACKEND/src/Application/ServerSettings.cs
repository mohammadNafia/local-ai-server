using LocalAiServer.Domain;

namespace LocalAiServer.Application;

/// <summary>Host-editable settings, persisted in the database. Values are validated before they are saved.</summary>
public sealed record ServerSettings
{
    public string ServerName { get; init; } = "Local AI Server";
    /// <summary>When true, a device presenting a valid pairing code joins without the host pressing Approve.</summary>
    public bool AutoApprovePairing { get; init; }
    /// <summary>How many generations may run at the same time. 1 keeps a laptop responsive; more needs a strong GPU.</summary>
    public int MaxConcurrentRequests { get; init; } = 1;
    public int MaxQueuedRequests { get; init; } = 8;
    public int MaxQueuedPerDevice { get; init; } = 2;
    /// <summary>Context window per request, in tokens (the engine gets this × concurrency).</summary>
    public int ContextTokens { get; init; } = 8192;
    public int MaxReplyTokens { get; init; } = 1024;
    public string? ActiveModelId { get; init; }
    /// <summary>Load the active model as soon as the server starts.</summary>
    public bool AutoStartModel { get; init; } = true;
    public bool DiscoveryEnabled { get; init; } = true;
    public bool OpenAiApiEnabled { get; init; } = true;
    public bool ForceCpu { get; init; }
    /// <summary>Start with Windows (handled by the Local Hub application).</summary>
    public bool StartWithWindows { get; init; }
    public string SystemPrompt { get; init; } = DefaultSystemPrompt;

    public const string DefaultSystemPrompt =
        "You are a helpful, honest assistant. Answer clearly and concisely. If you are not sure about something, say so.";

    public ServerSettings Validated()
    {
        static void Require(bool ok, string message)
        {
            if (!ok) throw new DomainException("SETTINGS_INVALID", message);
        }

        var name = (ServerName ?? string.Empty).Trim();
        Require(name.Length is >= 1 and <= 40, "Server name must be 1–40 characters.");
        Require(name.All(c => !char.IsControl(c)), "Server name contains invalid characters.");
        Require(MaxConcurrentRequests is >= 1 and <= 8, "Concurrent requests must be between 1 and 8.");
        Require(MaxQueuedRequests is >= 1 and <= 100, "Queue size must be between 1 and 100.");
        Require(MaxQueuedPerDevice is >= 1 and <= 20, "Per-device queue must be between 1 and 20.");
        Require(ContextTokens is >= 1024 and <= 65536, "Context must be between 1024 and 65536 tokens.");
        Require(MaxReplyTokens is >= 64 && MaxReplyTokens <= ContextTokens / 2, "Reply length must be at least 64 tokens and at most half the context.");
        Require((SystemPrompt ?? string.Empty).Length <= 4000, "System prompt must be at most 4000 characters.");
        return this with { ServerName = name, SystemPrompt = string.IsNullOrWhiteSpace(SystemPrompt) ? DefaultSystemPrompt : SystemPrompt.Trim() };
    }
}

/// <summary>Values fixed when the process starts (port, data folder). Changing them needs a restart.</summary>
public sealed record ServerOptions
{
    public int Port { get; init; } = 47800;
    public string DataDirectory { get; init; } = DefaultDataDirectory;
    public string Version { get; init; } = "1.0.0";
    /// <summary>Bind to all interfaces (LAN). False = loopback only (development, tests).</summary>
    public bool ListenOnLan { get; init; } = true;
    public string DiscoveryHostName { get; init; } = "local-ai";

    public static string DefaultDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalAIServer");
}
