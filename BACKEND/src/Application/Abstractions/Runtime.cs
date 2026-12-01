using LocalAiServer.Domain.Catalog;

namespace LocalAiServer.Application.Abstractions;

public enum RuntimeState
{
    /// <summary>The engine binary is not on this computer yet.</summary>
    NotInstalled,
    /// <summary>Engine installed, no model in memory.</summary>
    Stopped,
    /// <summary>Downloading the engine or loading a model.</summary>
    Starting,
    Ready,
    Error,
}

/// <summary>Stable error codes a runtime reports. The dashboard and clients map each to a friendly sentence.</summary>
public static class RuntimeErrors
{
    public const string EngineNotInstalled = "ENGINE_NOT_INSTALLED";
    public const string EngineDownloadFailed = "ENGINE_DOWNLOAD_FAILED";
    public const string Unsupported = "UNSUPPORTED_PLATFORM";
    public const string NoModel = "NO_MODEL";
    public const string ModelNotInstalled = "MODEL_NOT_INSTALLED";
    public const string ModelCorrupt = "MODEL_CORRUPT";
    public const string LowMemory = "LOW_MEMORY";
    public const string StartFailed = "ENGINE_START_FAILED";
    public const string Crashed = "ENGINE_CRASHED";
    public const string NotLoaded = "MODEL_NOT_LOADED";
    public const string InferenceFailed = "INFERENCE_FAILED";
}

public sealed class RuntimeException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record RuntimeStatus(
    RuntimeState State,
    string Engine,
    string? EngineVersion,
    bool EngineInstalled,
    string? LoadedModelId,
    string? Accelerator,
    string? AcceleratorDevice,
    string? LastError,
    int Restarts,
    long? LastLoadMs,
    int? ProcessId,
    long? ProcessMemoryBytes,
    int? LoopbackPort);

public sealed record RuntimeLoadOptions(int ContextTokensPerSlot, int Parallel, bool ForceCpu);

public sealed record InferenceMessage(string Role, string Content);

public sealed record InferenceRequest(IReadOnlyList<InferenceMessage> Messages, int MaxTokens, double? Temperature = null, double? TopP = null,
    IReadOnlyList<string>? Stop = null);

public abstract record InferenceChunk;

public sealed record TextChunk(string Text) : InferenceChunk;

/// <summary>The last chunk of a generation: token counts and speed as reported by the engine (null when it does not report them).</summary>
public sealed record CompletionChunk(string FinishReason, int? PromptTokens, int? CompletionTokens, double? TokensPerSecond) : InferenceChunk;

/// <summary>
/// The seam between the server and whatever actually runs the model (ADR-001). The default implementation manages an embedded llama.cpp
/// server process; tests use a scripted fake; future runtimes (ONNX, a remote GPU box, …) implement the same contract.
/// <para>Contract: the runtime listens on loopback only, never on the LAN; the server's authenticated API is the only way in.</para>
/// </summary>
public interface ILocalInferenceRuntime : IAsyncDisposable
{
    RuntimeStatus Status { get; }

    /// <summary>Raised when a loaded engine process exits without being asked to (the supervisor decides whether to restart).</summary>
    event Action<string>? Crashed;

    /// <summary>Installs the engine if missing (pinned download + checksum). Idempotent.</summary>
    Task EnsureEngineAsync(IProgress<DownloadProgress>? progress, CancellationToken ct);

    /// <summary>Loads one model (unloading any other). Throws <see cref="RuntimeException"/> with a <see cref="RuntimeErrors"/> code.</summary>
    Task LoadAsync(ModelDefinition model, string modelPath, RuntimeLoadOptions options, CancellationToken ct);

    Task UnloadAsync(CancellationToken ct);

    /// <summary>Streams one chat completion. Cancelling <paramref name="ct"/> stops the generation on the engine.</summary>
    IAsyncEnumerable<InferenceChunk> StreamChatAsync(InferenceRequest request, CancellationToken ct);
}
