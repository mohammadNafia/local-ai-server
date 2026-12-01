using System.IO.Compression;
using System.Runtime.InteropServices;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Catalog;
using LocalAiServer.Infrastructure.Models;
using Microsoft.Extensions.Logging;

namespace LocalAiServer.Infrastructure.Runtime;

/// <summary>
/// Installs the pinned llama.cpp build from the catalog: an offline copy shipped next to the application (<c>engine\&lt;zip&gt;</c>) is used
/// when its SHA-256 matches, otherwise the zip is downloaded and verified. It is extracted to a staging folder and moved into place
/// atomically; the marker file records the SHA-256 of the extracted <c>llama-server.exe</c>, so a damaged engine can be detected later
/// (self-repair: <see cref="ForgetIfDamagedAsync"/>).
/// </summary>
public sealed class EngineInstaller(IModelCatalog catalog, DataPaths paths, VerifiedDownloader downloader, ILogger<EngineInstaller> log)
{
    public static string CurrentPlatform =>
        OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.X64 ? "win-x64"
        : OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "win-arm64"
        : RuntimeInformation.RuntimeIdentifier;

    public EngineDefinition? Engine => catalog.EngineFor(CurrentPlatform);

    public string EngineDir(EngineDefinition e) => Path.Combine(paths.EngineRoot, e.Id);
    public string Executable(EngineDefinition e) => Path.Combine(EngineDir(e), e.Executable);
    private string Marker(EngineDefinition e) => Path.Combine(EngineDir(e), ".verified");

    public bool IsInstalled => Engine is { } e && File.Exists(Executable(e)) && File.Exists(Marker(e));

    public async Task EnsureAsync(IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var engine = Engine ?? throw new RuntimeException(RuntimeErrors.Unsupported, FriendlyErrors.For(RuntimeErrors.Unsupported));
        if (IsInstalled) return;
        var zipName = Path.GetFileName(new Uri(engine.DownloadUrl).LocalPath);
        var zip = Path.Combine(paths.Downloads, zipName);
        string? bundled = Path.Combine(AppContext.BaseDirectory, "engine", zipName);
        try
        {
            if (File.Exists(bundled) && await VerifiedDownloader.HashFileAsync(bundled, ct) == engine.Sha256)
            {
                log.LogInformation("Installing the engine from the bundled offline copy");
                zip = bundled;
            }
            else
            {
                bundled = null;
                log.LogInformation("Downloading the inference engine {Engine} ({Bytes} bytes)", engine.Id, engine.SizeBytes);
                await downloader.DownloadAsync(engine.DownloadUrl, engine.Sha256, engine.SizeBytes, zip, progress, ct);
            }
            var dir = EngineDir(engine);
            var staging = dir + ".staging";
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            ZipFile.ExtractToDirectory(zip, staging);
            if (!File.Exists(Path.Combine(staging, engine.Executable)))
                throw new RuntimeException(RuntimeErrors.EngineDownloadFailed, "The engine archive does not contain " + engine.Executable);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            Directory.Move(staging, dir);
            await File.WriteAllTextAsync(Marker(engine), await VerifiedDownloader.HashFileAsync(Executable(engine), ct), ct);
            if (bundled is null) File.Delete(zip);
            log.LogInformation("Inference engine {Engine} installed and verified", engine.Id);
        }
        catch (AppException e)
        {
            log.LogError("Engine download failed: {Code}", e.Code);
            throw new RuntimeException(RuntimeErrors.EngineDownloadFailed, e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log.LogError(e, "Engine install failed");
            throw new RuntimeException(RuntimeErrors.EngineDownloadFailed, FriendlyErrors.For(RuntimeErrors.EngineDownloadFailed));
        }
    }

    /// <summary>
    /// After a failed start: when <c>llama-server.exe</c> no longer matches the hash recorded at install (antivirus quarantine, disk damage,
    /// manual edits), the marker is removed so the next start downloads and verifies the engine again.
    /// </summary>
    public async Task<bool> ForgetIfDamagedAsync(CancellationToken ct)
    {
        if (Engine is not { } e) return false;
        try
        {
            var recorded = File.Exists(Marker(e)) ? (await File.ReadAllTextAsync(Marker(e), ct)).Trim() : null;
            if (!File.Exists(Executable(e)) || recorded is null || await VerifiedDownloader.HashFileAsync(Executable(e), ct) != recorded)
            {
                if (File.Exists(Marker(e))) File.Delete(Marker(e));
                log.LogWarning("The engine files are damaged; they will be downloaded again");
                return true;
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        return false;
    }
}
