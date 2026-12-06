namespace LocalAiServer.Domain.Catalog;

/// <summary>The three outcomes a host user chooses between. Technical names stay under "Advanced".</summary>
public enum ModelTier
{
    Fast,
    Balanced,
    BestQuality,
}

/// <summary>
/// One installable model: a single GGUF file pinned by URL, exact byte size and SHA-256. A downloaded file that does not match both is
/// refused. Instances come from the model catalog file (the single source of truth), never from code.
/// </summary>
public sealed record ModelDefinition(
    string Id,
    ModelTier Tier,
    string DisplayName,
    string Description,
    string FileName,
    string DownloadUrl,
    string Sha256,
    long SizeBytes,
    long MinRamBytes,
    long RecommendedRamBytes,
    int ContextLength,
    string Family,
    string Parameters,
    string Quantization,
    string License)
{
    /// <summary>Provider, use cases, strengths and limitations (English + Arabic). Empty for models without catalog information.</summary>
    public ModelDetails Details { get; init; } = ModelDetails.Empty;

    /// <summary>
    /// Where the definition came from: <c>catalog</c> (the reviewed catalog file), <c>huggingface</c> (pinned by the host from Hugging Face),
    /// or a file already on this computer: <c>local</c>, <c>ollama</c>, <c>lmstudio</c>.
    /// </summary>
    public string Origin { get; init; } = ModelOrigins.Catalog;

    /// <summary>
    /// An existing file used in place (Ollama, LM Studio or a folder the host chose). The server only reads it: it is never moved,
    /// overwritten, re-downloaded or deleted.
    /// </summary>
    public string? LocalPath { get; init; }

    public bool IsExternal => LocalPath is not null;

    /// <summary>True when the model serves a use case (chat, coding, fast, writing, reasoning…). Models without details count as chat.</summary>
    public bool Serves(string useCase) =>
        Details.Uses.Count == 0 ? useCase == ModelUses.Chat : Details.Uses.Contains(useCase, StringComparer.OrdinalIgnoreCase);

    /// <summary>System RAM needed to run on the CPU: weights + working memory (KV cache, compute buffers).</summary>
    public long CpuRamNeededBytes => (long)(SizeBytes * 1.15) + (384L << 20);

    /// <summary>VRAM needed to place every layer on a GPU: weights + context + compute buffers.</summary>
    public long VramNeededBytes => (long)(SizeBytes * 1.2) + (512L << 20);

    public void Validate()
    {
        static void Require(bool ok, string what)
        {
            if (!ok) throw new DomainException("CATALOG_INVALID", what);
        }

        Require(!string.IsNullOrWhiteSpace(Id), "model id is required");
        Require(SizeBytes > 0, $"{Id}: size must be positive");
        Require(MinRamBytes > 0 && RecommendedRamBytes >= MinRamBytes, $"{Id}: recommended RAM must be >= minimum RAM");
        Require(ContextLength is >= 512 and <= 262144, $"{Id}: context length out of range");
        if (IsExternal)
        {
            Require(Path.IsPathFullyQualified(LocalPath!), $"{Id}: local path must be absolute");
            Require(Sha256.Length == 0 || (Sha256.Length == 64 && Sha256.All(Uri.IsHexDigit)), $"{Id}: sha256 must be empty or 64 hex characters");
            return;
        }
        Require(FileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && !FileName.Contains('/') && !FileName.Contains('\\') && !FileName.Contains(".."),
            $"{Id}: file name must be a bare .gguf name");
        Require(Uri.TryCreate(DownloadUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps, $"{Id}: download url must be https");
        Require(Sha256.Length == 64 && Sha256.All(Uri.IsHexDigit), $"{Id}: sha256 must be 64 hex characters");
    }
}

public static class ModelOrigins
{
    public const string Catalog = "catalog";
    public const string HuggingFace = "huggingface";
    public const string Local = "local";
    public const string Ollama = "ollama";
    public const string LmStudio = "lmstudio";
}

public static class ModelUses
{
    public const string Chat = "chat";
    public const string Coding = "coding";
    public const string Fast = "fast";
    public const string Writing = "writing";
    public const string Reasoning = "reasoning";

    /// <summary>The use cases the recommendations page offers.</summary>
    public static readonly string[] Recommended = [Chat, Coding, Fast];
}

/// <summary>Text shown for a model in one language. Missing values fall back to English.</summary>
public sealed record ModelText(string? DisplayName, string? Description, IReadOnlyList<string> Strengths, IReadOnlyList<string> Limitations)
{
    public static readonly ModelText Empty = new(null, null, [], []);
}

/// <summary>
/// What the catalog says about a model beyond the file: who publishes it, what it is good for, and plain-language strengths and
/// limitations per language ("en", "ar"). <see cref="Arabic"/> records Arabic support as stated by the model card: yes, limited, no.
/// <see cref="Estimated"/> marks memory figures derived from the file size (models added from Hugging Face), not reviewed ones.
/// </summary>
public sealed record ModelDetails(
    string Provider,
    IReadOnlyList<string> Uses,
    string? Arabic,
    string? SourceUrl,
    IReadOnlyDictionary<string, ModelText> Text,
    bool Estimated = false)
{
    public static readonly ModelDetails Empty = new("", [], null, null, new Dictionary<string, ModelText>());
}

/// <summary>A pinned inference-engine build (the llama.cpp server for one platform).</summary>
public sealed record EngineDefinition(string Id, string Version, string Platform, string DownloadUrl, string Sha256, long SizeBytes, string Executable,
    string License);
