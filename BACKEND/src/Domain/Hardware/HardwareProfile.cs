namespace LocalAiServer.Domain.Hardware;

public enum GpuVendor
{
    Unknown,
    Nvidia,
    Amd,
    Intel,
    Other,
}

/// <summary>A graphics adapter. <see cref="VramBytes"/> is dedicated memory when known; integrated adapters share system RAM.</summary>
public sealed record GpuInfo(string Name, GpuVendor Vendor, long? VramBytes, bool IsIntegrated);

/// <summary>What this computer offers for local inference, as detected at one moment.</summary>
public sealed record HardwareProfile(
    string OperatingSystem,
    string Architecture,
    string CpuName,
    int LogicalCores,
    long TotalRamBytes,
    long AvailableRamBytes,
    long? DiskFreeBytes,
    bool Avx,
    bool Avx2,
    bool Avx512,
    IReadOnlyList<GpuInfo> Gpus)
{
    /// <summary>The discrete GPU with the most dedicated memory (integrated graphics are never used for inference: usually slower than the CPU).</summary>
    public GpuInfo? BestDiscreteGpu => Gpus.Where(g => !g.IsIntegrated && g.VramBytes is > 0).OrderByDescending(g => g.VramBytes).FirstOrDefault();

    public static GpuVendor VendorFromName(string name)
    {
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase)) return GpuVendor.Nvidia;
        if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return GpuVendor.Amd;
        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return GpuVendor.Intel;
        return string.IsNullOrWhiteSpace(name) ? GpuVendor.Unknown : GpuVendor.Other;
    }

    /// <summary>
    /// Integrated graphics share system RAM and are not used: Intel UHD/Iris/"Graphics" (Arc A/B discrete cards are allowed) and AMD APU
    /// "Radeon(TM) Graphics" / Vega / "Radeon 7xxM". Virtual and basic display adapters count as integrated too.
    /// </summary>
    public static bool IsIntegratedName(string name)
    {
        var n = name ?? string.Empty;
        if (n.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase) || n.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Remote Display", StringComparison.OrdinalIgnoreCase)) return true;
        if (n.Contains("Intel", StringComparison.OrdinalIgnoreCase))
            return !System.Text.RegularExpressions.Regex.IsMatch(n, @"Arc(\(TM\))? [AB]\d", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return System.Text.RegularExpressions.Regex.IsMatch(n, @"Radeon(\(TM\))? Graphics|Vega \d+ Graphics|Radeon(\(TM\))? \d+M\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}
