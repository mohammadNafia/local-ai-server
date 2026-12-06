using LocalAiServer.Domain.Catalog;

namespace LocalAiServer.Domain.Hardware;

public enum HardwareClass
{
    /// <summary>Cannot run even the smallest model (too little memory, or no AVX2 CPU and no GPU).</summary>
    Unsupported,
    Low,
    Medium,
    High,
}

public enum Suitability
{
    /// <summary>Fits comfortably; this is a good choice for this computer.</summary>
    Good,
    /// <summary>Will run, but slowly or with little memory to spare.</summary>
    Possible,
    /// <summary>Not enough memory: loading it would push other programs to disk or fail.</summary>
    TooLarge,
}

/// <summary>
/// How one model fits this computer. <see cref="NeededBytes"/> and <see cref="AvailableBytes"/> are the memory the model needs and the memory
/// it would use (video memory when <see cref="RunsOnGpu"/>, system RAM otherwise), so clients can explain the result in any language.
/// </summary>
public sealed record ModelFit(string ModelId, Suitability Suitability, bool RunsOnGpu, string Reason)
{
    public long NeededBytes { get; init; }
    public long AvailableBytes { get; init; }
    /// <summary>gpu, cpu, or cpuNoAvx2 (runs on a processor without AVX2: slow).</summary>
    public string Basis { get; init; } = "cpu";
}

public sealed record Recommendation(HardwareClass Class, string? RecommendedModelId, IReadOnlyList<ModelFit> Models, IReadOnlyList<string> Notes);

/// <summary>
/// Pure recommendation rules (no I/O), so they are unit tested against synthetic machines:
/// <list type="number">
/// <item>A model "runs on the GPU" when a discrete GPU has dedicated memory for every layer (<see cref="ModelDefinition.VramNeededBytes"/>).</item>
/// <item>Otherwise it runs on the CPU and needs <see cref="ModelDefinition.CpuRamNeededBytes"/> of system RAM; the catalog's
/// <c>recommendedRam</c> separates Good from Possible; below <c>minRam</c> it is TooLarge.</item>
/// <item>The recommended model is the largest Good general-chat model; when none is Good, the smallest Possible one. Specialist models
/// (coding only) are never the general recommendation; <see cref="UseCaseRecommender"/> recommends them for their own use.</item>
/// <item>A CPU without AVX2 and without a usable GPU is marked Possible at best: llama.cpp still runs but very slowly.</item>
/// </list>
/// </summary>
public static class ModelRecommender
{
    public static Recommendation Recommend(HardwareProfile hw, IReadOnlyList<ModelDefinition> catalog)
    {
        var notes = new List<string>();
        var gpu = hw.BestDiscreteGpu;
        if (gpu is not null) notes.Add($"Graphics card available for acceleration: {gpu.Name}.");
        else notes.Add("No suitable graphics card detected: the processor will run the model.");
        if (!hw.Avx2) notes.Add("This processor has no AVX2 support, so models will run noticeably slower.");

        var fits = new List<ModelFit>();
        foreach (var m in catalog.OrderBy(m => m.SizeBytes))
        {
            var onGpu = gpu?.VramBytes is { } vram && vram >= m.VramNeededBytes;
            Suitability s;
            string reason;
            if (onGpu)
            {
                // the engine itself still needs some system memory when weights live on the GPU
                s = hw.TotalRamBytes >= Math.Min(m.MinRamBytes, 4L << 30) ? Suitability.Good : Suitability.Possible;
                reason = $"Runs on the graphics card ({Gb(m.VramNeededBytes)} of {Gb(gpu!.VramBytes!.Value)} video memory).";
            }
            else if (hw.TotalRamBytes < m.MinRamBytes || hw.TotalRamBytes < m.CpuRamNeededBytes + (1L << 30))
            {
                s = Suitability.TooLarge;
                reason = $"Needs at least {Gb(m.MinRamBytes)} of memory; this computer has {Gb(hw.TotalRamBytes)}.";
            }
            else if (hw.TotalRamBytes >= m.RecommendedRamBytes && hw.Avx2)
            {
                s = Suitability.Good;
                reason = $"Runs on the processor with {Gb(hw.TotalRamBytes)} of memory.";
            }
            else
            {
                s = Suitability.Possible;
                reason = hw.Avx2 ? $"Runs on the processor, but {Gb(m.RecommendedRamBytes)} of memory is recommended." : "Runs, but slowly on this processor.";
            }
            fits.Add(new ModelFit(m.Id, s, onGpu, reason)
            {
                NeededBytes = onGpu ? m.VramNeededBytes : m.CpuRamNeededBytes,
                AvailableBytes = onGpu ? gpu!.VramBytes!.Value : hw.TotalRamBytes,
                Basis = onGpu ? "gpu" : hw.Avx2 ? "cpu" : "cpuNoAvx2",
            });
        }

        var general = catalog.Where(m => m.Serves(ModelUses.Chat)).Select(m => m.Id).ToHashSet();
        var good = fits.Where(f => f.Suitability == Suitability.Good && general.Contains(f.ModelId)).ToList();
        var recommended = good.Count > 0
            ? good.Last().ModelId
            : fits.FirstOrDefault(f => f.Suitability == Suitability.Possible && general.Contains(f.ModelId))?.ModelId;

        HardwareClass cls;
        if (recommended is null) cls = HardwareClass.Unsupported;
        else
        {
            var tier = catalog.First(m => m.Id == recommended).Tier;
            cls = good.Count == 0 ? HardwareClass.Low : tier switch
            {
                ModelTier.Fast => HardwareClass.Low,
                ModelTier.Balanced => HardwareClass.Medium,
                _ => HardwareClass.High,
            };
        }
        if (cls == HardwareClass.Unsupported) notes.Add("This computer does not have enough memory for any model in the catalog.");
        return new Recommendation(cls, recommended, fits, notes);
    }

    private static string Gb(long bytes) => $"{bytes / (double)(1L << 30):0.#} GB";
}
