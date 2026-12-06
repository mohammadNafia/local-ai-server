using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Catalog;
using LocalAiServer.Domain.Hardware;

namespace LocalAiServer.Application.Services;

public sealed record SourceStatus(string? CatalogUpdatedAt, DateTimeOffset? CheckedAt, IReadOnlyList<SourceCheck> Checks);

/// <summary>Hardware the recommendations were computed for: detected, or entered by the host when detection is missing or wrong.</summary>
public sealed record HardwareBasis(string Source, long TotalRamBytes, long? VramBytes, string? GpuName, bool Avx2, bool GpuDetectionAvailable);

public sealed record RecommendationsView(HardwareBasis Hardware, string? GeneralModelId, IReadOnlyList<UseCaseRecommendation> UseCases, IReadOnlyList<ModelFit> Fits);

/// <summary>
/// Model discovery around the catalog: what is already on this computer (cached scan, refreshed on request), live source checks against
/// Hugging Face, and per-use-case recommendations for detected or host-entered hardware.
/// </summary>
public sealed class ModelDiscoveryService(
    ILocalModelScanner scanner,
    IModelHub hub,
    IModelCatalog catalog,
    IModelStore store,
    IUserModelRegistry userModels,
    SettingsService settings)
{
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private LocalScanResult? _scan;
    private SourceStatus? _sources;

    public LocalScanResult? LastScan => _scan;

    public async Task<LocalScanResult> ScanAsync(bool force, CancellationToken ct)
    {
        if (!force && _scan is { } cached && DateTimeOffset.UtcNow - cached.ScannedAt < TimeSpan.FromMinutes(5)) return cached;
        await _scanGate.WaitAsync(ct);
        try
        {
            if (!force && _scan is { } again && DateTimeOffset.UtcNow - again.ScannedAt < TimeSpan.FromMinutes(5)) return again;
            var folders = (await settings.GetAsync(ct)).ModelFolders;
            return _scan = await scanner.ScanAsync(folders, userModels.Models, ct);
        }
        finally { _scanGate.Release(); }
    }

    /// <summary>The scanned model with this key, from a fresh scan (so a path can only come from what the scanner itself found).</summary>
    public async Task<LocalModel> FindScannedAsync(string key, CancellationToken ct)
    {
        var scan = await ScanAsync(force: true, ct);
        return scan.Models.FirstOrDefault(m => m.Key == key) ?? throw new AppException(FriendlyErrors.LocalModelMissing);
    }

    public SourceStatus Sources => _sources ?? new SourceStatus(catalog.UpdatedAt, null, []);

    /// <summary>Checks every downloadable model's source on Hugging Face (a few at a time).</summary>
    public async Task<SourceStatus> CheckSourcesAsync(CancellationToken ct)
    {
        var targets = catalog.Models.Where(m => !m.IsExternal).ToList();
        using var gate = new SemaphoreSlim(4);
        var checks = await Task.WhenAll(targets.Select(async m =>
        {
            await gate.WaitAsync(ct);
            try { return await hub.CheckAsync(m, ct); }
            finally { gate.Release(); }
        }));
        return _sources = new SourceStatus(catalog.UpdatedAt, DateTimeOffset.UtcNow, checks);
    }

    /// <summary>
    /// Recommendations for the detected hardware, or for host-entered values (<paramref name="ramGb"/>, <paramref name="vramGb"/>) when
    /// detection is unavailable or wrong. Entered values replace the detected memory and graphics card for this calculation only.
    /// </summary>
    public RecommendationsView Recommend(HardwareProfile detected, double? ramGb, double? vramGb)
    {
        var manual = ramGb is > 0 || vramGb is not null;
        var hw = detected;
        if (manual)
        {
            var ram = ramGb is > 0 ? (long)(ramGb.Value * (1L << 30)) : detected.TotalRamBytes;
            var gpus = vramGb is > 0 ? new[] { new GpuInfo("Graphics card (entered)", GpuVendor.Other, (long)(vramGb.Value * (1L << 30)), false) } : Array.Empty<GpuInfo>();
            hw = detected with { TotalRamBytes = ram, AvailableRamBytes = ram, Gpus = vramGb is null ? detected.Gpus : gpus };
        }
        var models = catalog.Models;
        var rec = ModelRecommender.Recommend(hw, models);
        var installed = models.Where(m => store.GetState(m) == ModelFileState.Installed).Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var downloadable = models.Where(m => !m.IsExternal).Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gpu = hw.BestDiscreteGpu;
        var basis = new HardwareBasis(manual ? "manual" : "detected", hw.TotalRamBytes, gpu?.VramBytes, gpu?.Name, hw.Avx2, detected.Gpus.Count > 0);
        return new RecommendationsView(basis, rec.RecommendedModelId, UseCaseRecommender.Recommend(models, rec.Models, installed, downloadable), rec.Models);
    }
}
