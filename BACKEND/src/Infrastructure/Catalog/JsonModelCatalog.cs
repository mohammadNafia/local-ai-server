using System.Text.Json;
using System.Text.Json.Serialization;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain;
using LocalAiServer.Domain.Catalog;

namespace LocalAiServer.Infrastructure.Catalog;

/// <summary>
/// Reads <c>catalog/models.json</c>: the single source of truth for model and engine URLs, sizes and checksums. No URL appears anywhere
/// else in the code. Every entry is validated at start; an invalid catalog stops the server instead of downloading something unverified.
/// </summary>
public sealed class JsonModelCatalog : IModelCatalog
{
    private readonly IReadOnlyList<EngineDefinition> _engines;

    public JsonModelCatalog(string path) : this(File.ReadAllText(path), true) { }

    private JsonModelCatalog(string json, bool _)
    {
        var doc = JsonSerializer.Deserialize<CatalogFile>(json, Options) ?? throw new DomainException("CATALOG_INVALID", "empty catalog");
        Models = (doc.Models ?? new()).Select(m => new ModelDefinition(m.Id, m.Tier, m.DisplayName, m.Description, m.FileName, m.DownloadUrl,
            m.Sha256.ToLowerInvariant(), m.SizeBytes, m.MinRamGb * (1L << 30), m.RecommendedRamGb * (1L << 30), m.ContextLength, m.Family,
            m.Parameters, m.Quantization, m.License)).ToList();
        foreach (var m in Models) m.Validate();
        if (Models.Select(m => m.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Models.Count)
            throw new DomainException("CATALOG_INVALID", "duplicate model id");
        _engines = (doc.Engines ?? new()).Select(e => new EngineDefinition(e.Id, e.Version, e.Platform, e.DownloadUrl, e.Sha256.ToLowerInvariant(), e.SizeBytes,
            e.Executable, e.License)).ToList();
    }

    public static JsonModelCatalog FromJson(string json) => new(json, true);

    public IReadOnlyList<ModelDefinition> Models { get; }

    public EngineDefinition? EngineFor(string platform) => _engines.FirstOrDefault(e => e.Platform == platform);

    public ModelDefinition? Find(string id) => Models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private sealed class CatalogFile
    {
        public List<ModelEntry>? Models { get; set; }
        public List<EngineEntry>? Engines { get; set; }
    }

    private sealed class ModelEntry
    {
        public string Id { get; set; } = "";
        public ModelTier Tier { get; set; }
        public string DisplayName { get; set; } = "";
        public string Description { get; set; } = "";
        public string FileName { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public long SizeBytes { get; set; }
        public long MinRamGb { get; set; }
        public long RecommendedRamGb { get; set; }
        public int ContextLength { get; set; }
        public string Family { get; set; } = "";
        public string Parameters { get; set; } = "";
        public string Quantization { get; set; } = "";
        public string License { get; set; } = "";
    }

    private sealed class EngineEntry
    {
        public string Id { get; set; } = "";
        public string Version { get; set; } = "";
        public string Platform { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public long SizeBytes { get; set; }
        public string Executable { get; set; } = "";
        public string License { get; set; } = "";
    }
}
