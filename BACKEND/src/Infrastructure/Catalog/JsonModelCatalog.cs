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
        Models = (doc.Models ?? new()).Select(m => m.ToDefinition()).ToList();
        UpdatedAt = doc.UpdatedAt;
        foreach (var m in Models) m.Validate();
        if (Models.Select(m => m.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Models.Count)
            throw new DomainException("CATALOG_INVALID", "duplicate model id");
        _engines = (doc.Engines ?? new()).Select(e => new EngineDefinition(e.Id, e.Version, e.Platform, e.DownloadUrl, e.Sha256.ToLowerInvariant(), e.SizeBytes,
            e.Executable, e.License)).ToList();
    }

    public static JsonModelCatalog FromJson(string json) => new(json, true);

    public IReadOnlyList<ModelDefinition> Models { get; }

    /// <summary>When the catalog file was last reviewed (its "updatedAt"), as written there.</summary>
    public string? UpdatedAt { get; }

    public EngineDefinition? EngineFor(string platform) => _engines.FirstOrDefault(e => e.Platform == platform);

    public ModelDefinition? Find(string id) => Models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private sealed class CatalogFile
    {
        public string? UpdatedAt { get; set; }
        public List<ModelEntry>? Models { get; set; }
        public List<EngineEntry>? Engines { get; set; }
    }

    internal sealed class TextEntry
    {
        public string? DisplayName { get; set; }
        public string? Description { get; set; }
        public List<string>? Strengths { get; set; }
        public List<string>? Limitations { get; set; }
    }

    internal sealed class ModelEntry
    {
        public string? Provider { get; set; }
        public List<string>? Uses { get; set; }
        public string? Arabic { get; set; }
        public string? SourceUrl { get; set; }
        public List<string>? Strengths { get; set; }
        public List<string>? Limitations { get; set; }
        public TextEntry? Ar { get; set; }
        public bool Estimated { get; set; }
        public string? Origin { get; set; }
        public string? LocalPath { get; set; }
        /// <summary>Exact RAM in bytes (user-added models); when 0 the GiB values are used.</summary>
        public long MinRamBytes { get; set; }
        public long RecommendedRamBytes { get; set; }

        public ModelDefinition ToDefinition()
        {
            var text = new Dictionary<string, ModelText>
            {
                ["en"] = new(DisplayName, Description, Strengths ?? [], Limitations ?? []),
            };
            if (Ar is not null) text["ar"] = new(Ar.DisplayName, Ar.Description, Ar.Strengths ?? [], Ar.Limitations ?? []);
            return new ModelDefinition(Id, Tier, DisplayName, Description, FileName, DownloadUrl, Sha256.ToLowerInvariant(), SizeBytes,
                MinRamBytes > 0 ? MinRamBytes : MinRamGb * (1L << 30), RecommendedRamBytes > 0 ? RecommendedRamBytes : RecommendedRamGb * (1L << 30),
                ContextLength, Family, Parameters, Quantization, License)
            {
                Details = new ModelDetails(Provider ?? "", Uses ?? [], Arabic, SourceUrl, text, Estimated),
                Origin = Origin ?? ModelOrigins.Catalog,
                LocalPath = string.IsNullOrWhiteSpace(LocalPath) ? null : LocalPath,
            };
        }

        public static ModelEntry From(ModelDefinition m)
        {
            var en = m.Details.Text.GetValueOrDefault("en") ?? ModelText.Empty;
            var ar = m.Details.Text.GetValueOrDefault("ar");
            return new ModelEntry
            {
                Id = m.Id, Tier = m.Tier, DisplayName = m.DisplayName, Description = m.Description, FileName = m.FileName, DownloadUrl = m.DownloadUrl,
                Sha256 = m.Sha256, SizeBytes = m.SizeBytes, MinRamBytes = m.MinRamBytes, RecommendedRamBytes = m.RecommendedRamBytes,
                ContextLength = m.ContextLength, Family = m.Family, Parameters = m.Parameters, Quantization = m.Quantization, License = m.License,
                Provider = m.Details.Provider, Uses = m.Details.Uses.ToList(), Arabic = m.Details.Arabic, SourceUrl = m.Details.SourceUrl,
                Strengths = en.Strengths.ToList(), Limitations = en.Limitations.ToList(), Estimated = m.Details.Estimated, Origin = m.Origin,
                LocalPath = m.LocalPath,
                Ar = ar is null ? null : new TextEntry { DisplayName = ar.DisplayName, Description = ar.Description, Strengths = ar.Strengths.ToList(), Limitations = ar.Limitations.ToList() },
            };
        }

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
