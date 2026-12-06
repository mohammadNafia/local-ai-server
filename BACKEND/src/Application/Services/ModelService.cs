using System.Collections.Concurrent;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Audit;
using LocalAiServer.Domain.Catalog;
using LocalAiServer.Domain.Hardware;
using Microsoft.Extensions.Logging;

namespace LocalAiServer.Application.Services;

public sealed record ModelView(
    ModelDefinition Model,
    ModelFileState State,
    long PartialBytes,
    bool Active,
    bool Loaded,
    JobProgress? Job,
    ModelFit? Fit);

/// <summary>
/// Model management (ADR-006): list the catalog with install state, download with explicit confirmation and progress, cancel, verify,
/// repair, remove, and select. Downloads run in the background; their progress is read by polling <see cref="List"/>.
/// </summary>
public sealed class ModelService(
    IModelCatalog catalog,
    IModelStore store,
    IUserModelRegistry userModels,
    RuntimeCoordinator coordinator,
    SettingsService settings,
    IAuditLog audit,
    IClock clock,
    ILogger<ModelService> log)
{
    /// <summary>Disk space kept free beyond the model itself.</summary>
    public const long DiskHeadroomBytes = 512L << 20;

    private readonly ConcurrentDictionary<string, (JobProgress Job, CancellationTokenSource Cts, Task Task)> _jobs = new();
    private readonly ConcurrentDictionary<string, bool> _pausing = new();

    public async Task<IReadOnlyList<ModelView>> ListAsync(Recommendation? recommendation, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var loaded = coordinator.Status.LoadedModelId;
        return catalog.Models.Select(m => new ModelView(m, store.GetState(m), store.PartialBytes(m), m.Id == s.ActiveModelId, m.Id == loaded,
            _jobs.TryGetValue(m.Id, out var j) ? j.Job : null, recommendation?.Models.FirstOrDefault(f => f.ModelId == m.Id))).ToList();
    }

    public ModelDefinition Get(string id) => catalog.Find(id) ?? throw new AppException(FriendlyErrors.NotFound);

    /// <summary>
    /// Starts downloading a model. Large downloads are never silent: <paramref name="confirmed"/> must be true (the dashboard shows the size
    /// first). Resumes a partial file. Installs the engine first when it is missing.
    /// </summary>
    public async Task<JobProgress> InstallAsync(string id, bool confirmed, string actor, CancellationToken ct)
    {
        var model = Get(id);
        if (model.IsExternal) throw new AppException(FriendlyErrors.LocalFileOnly);
        if (!confirmed) throw new AppException(FriendlyErrors.ConfirmationRequired);
        if (_jobs.TryGetValue(id, out var running) && running.Job.IsActive) return running.Job;
        if (store.GetState(model) == ModelFileState.Installed)
            return new JobProgress { Id = id, Status = "completed", DoneBytes = model.SizeBytes, TotalBytes = model.SizeBytes, StartedAt = clock.UtcNow, FinishedAt = clock.UtcNow };
        if (store.GetState(model) == ModelFileState.Corrupt) store.Delete(model);
        var need = model.SizeBytes - store.PartialBytes(model) + DiskHeadroomBytes;
        if (store.FreeDiskBytes() is { } free && free < need) throw new AppException(FriendlyErrors.NotEnoughDisk);

        var job = new JobProgress { Id = id, Status = "downloading", TotalBytes = model.SizeBytes, DoneBytes = store.PartialBytes(model), StartedAt = clock.UtcNow };
        var cts = new CancellationTokenSource();
        await audit.WriteAsync(AuditEventTypes.ModelInstallStarted, actor, $"{model.Id} ({model.SizeBytes} bytes)", ct);
        var task = Task.Run(() => RunInstallAsync(model, job, actor, cts.Token), CancellationToken.None);
        _jobs[id] = (job, cts, task);
        return job;
    }

    private async Task RunInstallAsync(ModelDefinition model, JobProgress job, string actor, CancellationToken ct)
    {
        try
        {
            await coordinator.EnsureEngineAsync(ct);
            log.LogInformation("Downloading model {Model} ({Bytes} bytes)", model.Id, model.SizeBytes);
            await store.DownloadAsync(model, new SpeedProgress(job, clock), ct);
            job.Status = "completed";
            job.DoneBytes = model.SizeBytes;
            job.BytesPerSecond = null;
            job.FinishedAt = clock.UtcNow;
            log.LogInformation("Model {Model} downloaded and verified", model.Id);
            await audit.WriteAsync(AuditEventTypes.ModelInstalled, actor, $"{model.Id} (sha256 verified)");
            var s = await settings.GetAsync();
            if (s.ActiveModelId is null || catalog.Find(s.ActiveModelId) is not { } active || store.GetState(active) != ModelFileState.Installed)
            {
                await settings.UpdateAsync(x => x with { ActiveModelId = model.Id }, "system");
                await audit.WriteAsync(AuditEventTypes.ModelSelected, "system", $"{model.Id} (first installed model)");
                if (s.AutoStartModel) _ = StartQuietlyAsync();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            var paused = _pausing.TryRemove(model.Id, out _);
            if (!paused) store.DiscardPartial(model);
            job.Status = paused ? "paused" : "cancelled";
            job.BytesPerSecond = null;
            job.FinishedAt = clock.UtcNow;
            log.LogInformation("Download of {Model} cancelled", model.Id);
        }
        catch (Exception e)
        {
            var code = e switch { AppException a => a.Code, RuntimeException r => r.Code, _ => FriendlyErrors.DownloadFailed };
            job.Status = "failed";
            job.ErrorCode = code;
            job.ErrorMessage = FriendlyErrors.For(code);
            job.BytesPerSecond = null;
            job.FinishedAt = clock.UtcNow;
            log.LogError("Download of {Model} failed: {Code} {Message}", model.Id, code, e.Message);
            await audit.WriteAsync(code == FriendlyErrors.ChecksumMismatch ? AuditEventTypes.ModelCorrupt : AuditEventTypes.ModelInstallFailed, actor,
                $"{model.Id}: {code}");
        }
    }

    private async Task StartQuietlyAsync()
    {
        try { await coordinator.StartAsync("auto-start", CancellationToken.None); }
        catch (Exception e) when (e is RuntimeException or AppException) { log.LogWarning("Auto-start after install failed: {Code}", RuntimeCoordinator.Code(e)); }
    }

    /// <summary>Stops a download; the partial file is removed once the download task has really ended.</summary>
    public Task<JobProgress?> CancelAsync(string id) => StopAsync(id, keepPartial: false);

    /// <summary>Stops a download but keeps the downloaded part, so Install resumes it later (HTTP Range).</summary>
    public Task<JobProgress?> PauseAsync(string id) => StopAsync(id, keepPartial: true);

    private async Task<JobProgress?> StopAsync(string id, bool keepPartial)
    {
        if (!_jobs.TryGetValue(id, out var j) || !j.Job.IsActive)
        {
            // a paused download is cancelled by discarding what was kept
            if (!keepPartial && catalog.Find(id) is { } m && store.GetState(m) == ModelFileState.Partial) store.DiscardPartial(m);
            return j.Job;
        }
        if (keepPartial) _pausing[id] = true;
        await j.Cts.CancelAsync();
        try { await j.Task.WaitAsync(TimeSpan.FromSeconds(30)); } catch (TimeoutException) { }
        return j.Job;
    }

    /// <summary>Re-hashes an installed model. A mismatch marks it corrupt; the host can then repair (re-download).</summary>
    public async Task<bool> VerifyAsync(string id, string actor, CancellationToken ct)
    {
        var model = Get(id);
        if (store.GetState(model) is ModelFileState.NotInstalled or ModelFileState.Partial) throw new AppException(RuntimeErrors.ModelNotInstalled);
        var ok = await store.VerifyAsync(model, ct);
        await audit.WriteAsync(ok ? AuditEventTypes.ModelVerified : AuditEventTypes.ModelCorrupt, actor, $"{model.Id}: {(ok ? "checksum ok" : "checksum mismatch")}", ct);
        if (!ok && coordinator.Status.LoadedModelId == model.Id) await coordinator.StopAsync(actor, ct);
        return ok;
    }

    /// <summary>Repair = delete the damaged file and download it again (confirmation required, as for any large download).</summary>
    public async Task<JobProgress> RepairAsync(string id, bool confirmed, string actor, CancellationToken ct)
    {
        var model = Get(id);
        if (!confirmed) throw new AppException(FriendlyErrors.ConfirmationRequired);
        if (coordinator.Status.LoadedModelId == model.Id) await coordinator.StopAsync(actor, ct);
        store.Delete(model);
        return await InstallAsync(id, confirmed: true, actor, ct);
    }

    /// <summary>
    /// Removes a model. Catalog and Hugging Face models: the downloaded file is deleted. Files that were already on this computer are only
    /// forgotten: the server never deletes, moves or overwrites them.
    /// </summary>
    public async Task RemoveAsync(string id, string actor, CancellationToken ct)
    {
        var model = Get(id);
        await CancelAsync(id);
        if (coordinator.Status.LoadedModelId == model.Id) await coordinator.StopAsync(actor, ct);
        store.Delete(model);
        _jobs.TryRemove(id, out _);
        if (model.Origin != ModelOrigins.Catalog) await userModels.RemoveAsync(model.Id, ct);
        var s = await settings.GetAsync(ct);
        if (s.ActiveModelId == model.Id)
        {
            var next = catalog.Models.Where(m => store.GetState(m) == ModelFileState.Installed).OrderByDescending(m => m.SizeBytes).FirstOrDefault();
            await settings.UpdateAsync(x => x with { ActiveModelId = next?.Id }, "system", ct);
        }
        await audit.WriteAsync(AuditEventTypes.ModelRemoved, actor, model.Id, ct);
    }

    /// <summary>
    /// Pins one GGUF file from a Hugging Face repository at its current commit (URL with the commit, exact size and SHA-256 from the Hugging
    /// Face API), so it downloads and verifies exactly like a catalog model. Memory needs are estimated from the file size and marked so.
    /// </summary>
    public async Task<ModelDefinition> AddFromHubAsync(IModelHub hub, string repoId, string fileName, string actor, CancellationToken ct)
    {
        var files = await hub.FilesAsync(repoId, ct);
        var f = files.Files.FirstOrDefault(x => x.FileName == fileName) ?? throw new AppException(FriendlyErrors.NotFound);
        var id = "hf-" + Slug(repoId + "-" + Path.GetFileNameWithoutExtension(f.FileName));
        if (catalog.Find(id) is { } existing) return existing;
        var (min, rec) = EstimateRam(f.SizeBytes);
        var name = repoId.Split('/').Last().Replace("-GGUF", "", StringComparison.OrdinalIgnoreCase).Replace("_", " ");
        var model = new ModelDefinition(id, f.SizeBytes < (2L << 30) ? ModelTier.Fast : f.SizeBytes < (4L << 30) ? ModelTier.Balanced : ModelTier.BestQuality,
            name, $"Added from Hugging Face ({repoId}).", f.FileName,
            $"https://huggingface.co/{repoId}/resolve/{files.Revision}/{Uri.EscapeDataString(f.FileName)}", f.Sha256.ToLowerInvariant(), f.SizeBytes,
            min, rec, 8192, repoId.Split('/').Last(), "", f.Quantization, files.License ?? "see model card")
        {
            Origin = ModelOrigins.HuggingFace,
            Details = new ModelDetails(repoId.Split('/')[0], [], null, $"https://huggingface.co/{repoId}", new Dictionary<string, ModelText>(), Estimated: true),
        };
        await userModels.AddAsync(model, ct);
        await audit.WriteAsync(AuditEventTypes.ModelSelected, actor, $"added {id} from huggingface:{repoId}@{files.Revision}", ct);
        return model;
    }

    /// <summary>
    /// Adds a model file that is already on this computer, used in place (read-only). The file must be one the last scan found.
    /// </summary>
    public async Task<ModelDefinition> AddLocalAsync(LocalModel found, string actor, CancellationToken ct)
    {
        if (!found.UsableHere || found.Path is null || !File.Exists(found.Path)) throw new AppException(FriendlyErrors.LocalModelMissing);
        if (found.RegisteredModelId is { } known && catalog.Find(known) is { } already) return already;
        var size = new FileInfo(found.Path).Length;
        var id = $"{found.Runtime}-" + Slug(found.Name);
        var (min, rec) = EstimateRam(size);
        var origin = found.Runtime switch { "ollama" => ModelOrigins.Ollama, "lmstudio" => ModelOrigins.LmStudio, _ => ModelOrigins.Local };
        var model = new ModelDefinition(id, size < (2L << 30) ? ModelTier.Fast : size < (4L << 30) ? ModelTier.Balanced : ModelTier.BestQuality,
            found.Name, $"Already on this computer ({found.Runtime}).", Path.GetFileName(found.Path), "", found.Sha256 ?? "", size, min, rec, 8192,
            found.Family ?? "", found.Parameters ?? "", found.Quantization ?? "", "see the model's own licence")
        {
            Origin = origin,
            LocalPath = found.Path,
            Details = new ModelDetails(found.Runtime, [], null, null, new Dictionary<string, ModelText>(), Estimated: true),
        };
        await userModels.AddAsync(model, ct);
        await audit.WriteAsync(AuditEventTypes.ModelSelected, actor, $"added local {id} ({found.Runtime}, used in place)", ct);
        return model;
    }

    /// <summary>Memory estimate for models without reviewed figures: the CPU need rounded up, and 1.5× that as comfortable.</summary>
    public static (long Min, long Recommended) EstimateRam(long sizeBytes)
    {
        const long gib = 1L << 30;
        var need = (long)(sizeBytes * 1.15) + (384L << 20) + gib;
        var min = (need + gib - 1) / gib * gib;
        return (min, (long)Math.Ceiling(min * 1.5 / gib) * gib);
    }

    private static string Slug(string s)
    {
        var chars = s.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var slug = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return slug.Length > 60 ? slug[..60].TrimEnd('-') : slug;
    }

    /// <summary>Makes an installed model the active one and loads it (unloading the previous one).</summary>
    public async Task SelectAsync(string id, bool start, string actor, CancellationToken ct)
    {
        var model = Get(id);
        var state = store.GetState(model);
        if (state == ModelFileState.Corrupt) throw new AppException(RuntimeErrors.ModelCorrupt);
        if (state != ModelFileState.Installed) throw new AppException(RuntimeErrors.ModelNotInstalled);
        var before = (await settings.GetAsync(ct)).ActiveModelId;
        await settings.UpdateAsync(x => x with { ActiveModelId = model.Id }, actor, ct);
        if (before != model.Id) await audit.WriteAsync(AuditEventTypes.ModelSelected, actor, $"{before ?? "none"} → {model.Id}", ct);
        if (start) await coordinator.StartAsync(actor, ct);
    }
}
