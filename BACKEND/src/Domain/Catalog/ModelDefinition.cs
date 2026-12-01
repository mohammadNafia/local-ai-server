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
        Require(FileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && !FileName.Contains('/') && !FileName.Contains('\\') && !FileName.Contains(".."),
            $"{Id}: file name must be a bare .gguf name");
        Require(Uri.TryCreate(DownloadUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps, $"{Id}: download url must be https");
        Require(Sha256.Length == 64 && Sha256.All(Uri.IsHexDigit), $"{Id}: sha256 must be 64 hex characters");
        Require(SizeBytes > 0, $"{Id}: size must be positive");
        Require(MinRamBytes > 0 && RecommendedRamBytes >= MinRamBytes, $"{Id}: recommended RAM must be >= minimum RAM");
        Require(ContextLength is >= 512 and <= 262144, $"{Id}: context length out of range");
    }
}

/// <summary>A pinned inference-engine build (the llama.cpp server for one platform).</summary>
public sealed record EngineDefinition(string Id, string Version, string Platform, string DownloadUrl, string Sha256, long SizeBytes, string Executable,
    string License);
