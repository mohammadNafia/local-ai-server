using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Hardware;
using Microsoft.Win32;

namespace LocalAiServer.Infrastructure.Hardware;

/// <summary>Windows memory status (total / available physical RAM) without extra dependencies.</summary>
internal static class NativeMemory
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    public static (long Total, long Available) Read()
    {
        if (OperatingSystem.IsWindows())
        {
            var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            try
            {
                if (GlobalMemoryStatusEx(ref s)) return ((long)s.TotalPhys, (long)s.AvailPhys);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        }
        var gc = GC.GetGCMemoryInfo();
        return (gc.TotalAvailableMemoryBytes, Math.Max(0, gc.TotalAvailableMemoryBytes - gc.MemoryLoadBytes));
    }
}

/// <summary>
/// Detects OS, CPU (name, cores, AVX/AVX2/AVX-512), RAM, disk and GPUs. GPU sources, best first:
/// <list type="number">
/// <item><c>nvidia-smi</c> for NVIDIA cards (exact VRAM);</item>
/// <item>the Windows display-adapter registry class (name + 64-bit <c>HardwareInformation.qwMemorySize</c>; works for AMD and Intel too).</item>
/// </list>
/// Static facts are read once; free RAM and disk are read on every call.
/// </summary>
public sealed class HardwareInfoProvider(DataPaths paths) : IHardwareInfoProvider
{
    private (string Cpu, IReadOnlyList<GpuInfo> Gpus)? _static;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<HardwareProfile> GetProfileAsync(CancellationToken ct)
    {
        if (_static is null)
        {
            await _gate.WaitAsync(ct);
            try { _static ??= (CpuName(), await GpusAsync(ct)); }
            finally { _gate.Release(); }
        }
        var (total, available) = NativeMemory.Read();
        return new HardwareProfile(RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture.ToString(), _static.Value.Cpu,
            Environment.ProcessorCount, total, available, Models.VerifiedDownloader.FreeBytes(paths.Root), Avx.IsSupported, Avx2.IsSupported,
            Avx512F.IsSupported, _static.Value.Gpus);
    }

    private static string CpuName()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                if (key?.GetValue("ProcessorNameString") is string name && name.Trim().Length > 0) return name.Trim();
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "Unknown processor";
    }

    private static async Task<IReadOnlyList<GpuInfo>> GpusAsync(CancellationToken ct)
    {
        var list = new List<GpuInfo>();
        foreach (var (name, vram) in await NvidiaSmi.QueryAsync("name,memory.total", ct))
            list.Add(new GpuInfo(name, GpuVendor.Nvidia, vram, false));
        foreach (var (name, vram) in RegistryAdapters())
        {
            if (list.Any(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
            var integrated = HardwareProfile.IsIntegratedName(name);
            list.Add(new GpuInfo(name, HardwareProfile.VendorFromName(name), vram, integrated));
        }
        return list;
    }

    /// <summary>Display adapters from <c>HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-…}</c> (the Windows display class).</summary>
    private static IEnumerable<(string Name, long? Vram)> RegistryAdapters()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        RegistryKey? cls = null;
        try { cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { }
        if (cls is null) yield break;
        using (cls)
        {
            foreach (var sub in cls.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)))
            {
                string? name = null;
                long? vram = null;
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    name = k?.GetValue("DriverDesc") as string;
                    var q = k?.GetValue("HardwareInformation.qwMemorySize");
                    vram = q switch { long l => l, byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0), _ => null };
                    if (vram is null && k?.GetValue("HardwareInformation.MemorySize") is { } m)
                        vram = m switch { int i => (uint)i, byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0), _ => null };
                }
                catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
                if (!string.IsNullOrWhiteSpace(name)) yield return (name.Trim(), vram is > 0 ? vram : null);
            }
        }
    }
}

/// <summary>Runs <c>nvidia-smi</c> (present wherever an NVIDIA driver is installed). Missing tool = no NVIDIA GPU data, never an error.</summary>
internal static class NvidiaSmi
{
    public static async Task<IReadOnlyList<(string Name, long? MemoryTotal)>> QueryAsync(string fields, CancellationToken ct)
    {
        var rows = await RawAsync(fields, ct);
        return rows.Where(r => r.Length >= 2).Select(r => (r[0], Mb(r[1]))).ToList();
    }

    public static async Task<IReadOnlyList<string[]>> RawAsync(string fields, CancellationToken ct)
    {
        var rows = new List<string[]>();
        try
        {
            var psi = new ProcessStartInfo("nvidia-smi") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("--query-gpu=" + fields);
            psi.ArgumentList.Add("--format=csv,noheader,nounits");
            using var p = Process.Start(psi);
            if (p is null) return rows;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            var output = await p.StandardOutput.ReadToEndAsync(cts.Token);
            await p.WaitForExitAsync(cts.Token);
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                rows.Add(line.Split(',', StringSplitOptions.TrimEntries));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or OperationCanceledException) { }
        return rows;
    }

    public static long? Mb(string v) => long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mb) ? mb * 1024 * 1024 : null;
}

/// <summary>Live CPU %, RAM and GPU usage for the dashboard. CPU uses <c>GetSystemTimes</c> deltas; GPU data is cached for 3 s.</summary>
public sealed class SystemMetrics : ISystemMetrics
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    private readonly Lock _lock = new();
    private (long Idle, long Total)? _last;
    private double? _lastCpu;
    private (DateTimeOffset At, IReadOnlyList<GpuUsage> Gpus)? _gpuCache;

    public async Task<SystemMetricsSnapshot> SampleAsync(CancellationToken ct)
    {
        var (total, available) = NativeMemory.Read();
        return new SystemMetricsSnapshot(Cpu(), total, available, await GpusAsync(ct));
    }

    private double? Cpu()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user)) return _lastCpu;
            var all = kernel + user; // kernel time includes idle time
            lock (_lock)
            {
                if (_last is { } prev && all - prev.Total > 0)
                {
                    var busy = 1.0 - (double)(idle - prev.Idle) / (all - prev.Total);
                    _lastCpu = Math.Round(Math.Clamp(busy * 100, 0, 100), 1);
                }
                _last = (idle, all);
                return _lastCpu;
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    private async Task<IReadOnlyList<GpuUsage>> GpusAsync(CancellationToken ct)
    {
        if (_gpuCache is { } c && DateTimeOffset.UtcNow - c.At < TimeSpan.FromSeconds(3)) return c.Gpus;
        var rows = await NvidiaSmi.RawAsync("name,utilization.gpu,memory.used,memory.total", ct);
        var list = rows.Where(r => r.Length >= 4).Select(r => new GpuUsage(r[0],
            double.TryParse(r[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var u) ? u : null, NvidiaSmi.Mb(r[2]), NvidiaSmi.Mb(r[3]))).ToList();
        _gpuCache = (DateTimeOffset.UtcNow, list);
        return list;
    }
}
