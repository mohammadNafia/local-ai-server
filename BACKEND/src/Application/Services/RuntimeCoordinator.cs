using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Audit;
using LocalAiServer.Domain.Catalog;
using Microsoft.Extensions.Logging;

namespace LocalAiServer.Application.Services;

/// <summary>Progress of a long operation (engine or model download) as the dashboard shows it.</summary>
public sealed class JobProgress
{
    public string Id { get; init; } = "";
    public string Status { get; set; } = "queued"; // queued | downloading | verifying | completed | failed | cancelled
    public long DoneBytes { get; set; }
    public long TotalBytes { get; set; }
    public long? BytesPerSecond { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; set; }
    public bool IsActive => Status is "queued" or "downloading" or "verifying";
}

/// <summary>
/// Owns the model lifecycle on top of <see cref="ILocalInferenceRuntime"/>: which model should be running, starting/stopping it, and
/// supervision. When the engine process dies unexpectedly while a model should be running, it is restarted automatically (at most
/// <see cref="MaxRestartsPerWindow"/> times in <see cref="RestartWindow"/>, so a model that crashes on load does not loop forever).
/// </summary>
public sealed class RuntimeCoordinator : IDisposable
{
    public const int MaxRestartsPerWindow = 3;
    public static readonly TimeSpan RestartWindow = TimeSpan.FromMinutes(10);

    private readonly ILocalInferenceRuntime _runtime;
    private readonly IModelCatalog _catalog;
    private readonly IModelStore _store;
    private readonly SettingsService _settings;
    private readonly IAuditLog _audit;
    private readonly IClock _clock;
    private readonly ILogger<RuntimeCoordinator> _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<DateTimeOffset> _crashes = new();
    private readonly Lock _engineLock = new();
    private Task? _engineTask;

    public RuntimeCoordinator(ILocalInferenceRuntime runtime, IModelCatalog catalog, IModelStore store, SettingsService settings, IAuditLog audit,
        IClock clock, ILogger<RuntimeCoordinator> log)
    {
        _runtime = runtime;
        _catalog = catalog;
        _store = store;
        _settings = settings;
        _audit = audit;
        _clock = clock;
        _log = log;
        _runtime.Crashed += OnCrashed;
    }

    /// <summary>True while the host wants the AI running (Start pressed, or auto-start). Stop clears it.</summary>
    public bool DesiredRunning { get; private set; }
    public RuntimeStatus Status => _runtime.Status;
    public JobProgress? EngineJob { get; private set; }
    /// <summary>Delay before an automatic restart; shortened by tests.</summary>
    public TimeSpan RestartDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Called once at server start: picks an active model if none is set and, when enabled, loads it in the background.</summary>
    public async Task InitializeAsync(CancellationToken ct)
    {
        var s = await _settings.GetAsync(ct);
        var active = s.ActiveModelId is { } id ? _catalog.Find(id) : null;
        if (active is null || _store.GetState(active) != ModelFileState.Installed)
        {
            var installed = _catalog.Models.Where(m => _store.GetState(m) == ModelFileState.Installed).OrderByDescending(m => m.SizeBytes).FirstOrDefault();
            if (installed is not null && installed.Id != s.ActiveModelId)
                s = await _settings.UpdateAsync(x => x with { ActiveModelId = installed.Id }, "system", ct);
        }
        if (s.AutoStartModel && s.ActiveModelId is not null && _catalog.Find(s.ActiveModelId) is { } m && _store.GetState(m) == ModelFileState.Installed)
        {
            DesiredRunning = true;
            _ = Task.Run(async () =>
            {
                try { await StartAsync("auto-start", CancellationToken.None); }
                catch (Exception e) when (e is RuntimeException or AppException) { _log.LogWarning("Auto-start failed: {Code}", Code(e)); }
            }, CancellationToken.None);
        }
    }

    /// <summary>Installs the engine (once). Concurrent callers share one download.</summary>
    public Task EnsureEngineAsync(CancellationToken ct)
    {
        if (_runtime.Status.EngineInstalled) return Task.CompletedTask;
        lock (_engineLock)
        {
            if (_engineTask is { IsCompleted: false }) return _engineTask.WaitAsync(ct);
            var job = new JobProgress { Id = "engine", Status = "downloading", StartedAt = _clock.UtcNow };
            EngineJob = job;
            var progress = new SpeedProgress(job, _clock);
            _engineTask = Task.Run(async () =>
            {
                try
                {
                    await _runtime.EnsureEngineAsync(progress, CancellationToken.None);
                    job.Status = "completed";
                    job.FinishedAt = _clock.UtcNow;
                    await _audit.WriteAsync(AuditEventTypes.EngineInstalled, "system", _runtime.Status.EngineVersion ?? "engine");
                }
                catch (Exception e)
                {
                    job.Status = "failed";
                    job.ErrorCode = Code(e);
                    job.ErrorMessage = FriendlyErrors.For(job.ErrorCode);
                    job.FinishedAt = _clock.UtcNow;
                    throw;
                }
            }, CancellationToken.None);
            return _engineTask.WaitAsync(ct);
        }
    }

    /// <summary>Loads the active model (if it is not already loaded). Throws with a <see cref="RuntimeErrors"/> code on failure.</summary>
    public async Task<ModelDefinition> StartAsync(string actor, CancellationToken ct)
    {
        var model = await ActiveModelAsync(ct);
        DesiredRunning = true;
        await EnsureEngineAsync(ct);
        await _gate.WaitAsync(ct);
        try
        {
            var st = _runtime.Status;
            if (st.State == RuntimeState.Ready && st.LoadedModelId == model.Id) return model;
            var s = await _settings.GetAsync(ct);
            var options = new RuntimeLoadOptions(s.ContextTokens, s.MaxConcurrentRequests, s.ForceCpu);
            _log.LogInformation("Loading model {Model} (context {Context} x {Parallel})", model.Id, s.ContextTokens, s.MaxConcurrentRequests);
            await _runtime.LoadAsync(model, _store.PathFor(model), options, ct);
            var loaded = _runtime.Status;
            _log.LogInformation("Model {Model} ready in {Ms} ms on {Accelerator}", model.Id, loaded.LastLoadMs, loaded.Accelerator);
            await _audit.WriteAsync(AuditEventTypes.RuntimeStarted, actor,
                $"{model.Id} on {loaded.Accelerator ?? "CPU"}{(loaded.AcceleratorDevice is { } d ? $" ({d})" : "")} in {loaded.LastLoadMs} ms", CancellationToken.None);
            return model;
        }
        finally { _gate.Release(); }
    }

    public async Task StopAsync(string actor, CancellationToken ct)
    {
        DesiredRunning = false;
        await _gate.WaitAsync(ct);
        try
        {
            var was = _runtime.Status.LoadedModelId;
            await _runtime.UnloadAsync(ct);
            if (was is not null) await _audit.WriteAsync(AuditEventTypes.RuntimeStopped, actor, was, CancellationToken.None);
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Used before every generation: returns the loaded active model, loading it when the host wants the AI running but it is not loaded
    /// (first request after start, after a crash, after a model switch). Returns whether a load happened.
    /// </summary>
    public async Task<(ModelDefinition Model, bool Loaded)> EnsureReadyAsync(CancellationToken ct)
    {
        var model = await ActiveModelAsync(ct);
        var st = _runtime.Status;
        if (st.State == RuntimeState.Ready && st.LoadedModelId == model.Id) return (model, false);
        if (!DesiredRunning) throw new RuntimeException(RuntimeErrors.NotLoaded, FriendlyErrors.For(RuntimeErrors.NotLoaded));
        await StartAsync("on-demand", ct);
        return (model, true);
    }

    /// <summary>
    /// Fails fast (without loading anything) when a request could not be answered: no model, model missing/corrupt, or the host stopped
    /// the AI. Called before a chat turn is saved, so failed attempts do not leave empty conversations behind.
    /// </summary>
    public async Task PreflightAsync(CancellationToken ct)
    {
        var model = await ActiveModelAsync(ct);
        var st = _runtime.Status;
        var ready = st.State == RuntimeState.Ready && st.LoadedModelId == model.Id;
        if (!ready && !DesiredRunning) throw new RuntimeException(RuntimeErrors.NotLoaded, FriendlyErrors.For(RuntimeErrors.NotLoaded));
    }

    public async Task<ModelDefinition> ActiveModelAsync(CancellationToken ct)
    {
        var s = await _settings.GetAsync(ct);
        var model = (s.ActiveModelId is { } id ? _catalog.Find(id) : null)
                    ?? throw new RuntimeException(RuntimeErrors.NoModel, FriendlyErrors.For(RuntimeErrors.NoModel));
        switch (_store.GetState(model))
        {
            case ModelFileState.Installed: return model;
            case ModelFileState.Corrupt: throw new RuntimeException(RuntimeErrors.ModelCorrupt, FriendlyErrors.For(RuntimeErrors.ModelCorrupt));
            default: throw new RuntimeException(RuntimeErrors.ModelNotInstalled, FriendlyErrors.For(RuntimeErrors.ModelNotInstalled));
        }
    }

    private void OnCrashed(string modelId)
    {
        _ = Task.Run(async () =>
        {
            _log.LogError("Inference engine exited unexpectedly while serving {Model}", modelId);
            await _audit.WriteAsync(AuditEventTypes.RuntimeCrashed, "system", modelId);
            if (!DesiredRunning) return;
            var now = _clock.UtcNow;
            lock (_crashes)
            {
                _crashes.RemoveAll(t => now - t > RestartWindow);
                if (_crashes.Count >= MaxRestartsPerWindow)
                {
                    _log.LogError("Not restarting: {Count} crashes within {Window}", _crashes.Count, RestartWindow);
                    return;
                }
                _crashes.Add(now);
            }
            await Task.Delay(RestartDelay);
            try
            {
                await StartAsync("supervisor", CancellationToken.None);
                await _audit.WriteAsync(AuditEventTypes.RuntimeRestarted, "supervisor", modelId);
            }
            catch (Exception e) when (e is RuntimeException or AppException)
            {
                _log.LogError("Automatic restart failed: {Code}", Code(e));
            }
        });
    }

    internal static string Code(Exception e) => e switch
    {
        RuntimeException r => r.Code,
        AppException a => a.Code,
        _ => RuntimeErrors.EngineDownloadFailed,
    };

    public void Dispose() => _runtime.Crashed -= OnCrashed;
}

/// <summary>Updates a <see cref="JobProgress"/> from download callbacks and computes a smoothed speed every 2 seconds.</summary>
internal sealed class SpeedProgress(JobProgress job, IClock clock) : IProgress<DownloadProgress>
{
    private long _lastBytes = -1;
    private DateTimeOffset _lastAt;

    public void Report(DownloadProgress value)
    {
        job.DoneBytes = value.DoneBytes;
        job.TotalBytes = value.TotalBytes;
        if (value.DoneBytes >= value.TotalBytes && value.TotalBytes > 0) job.Status = "verifying";
        var now = clock.UtcNow;
        if (_lastBytes < 0) { _lastBytes = value.DoneBytes; _lastAt = now; return; }
        var elapsed = now - _lastAt;
        if (elapsed >= TimeSpan.FromSeconds(2))
        {
            job.BytesPerSecond = (long)((value.DoneBytes - _lastBytes) / elapsed.TotalSeconds);
            _lastBytes = value.DoneBytes;
            _lastAt = now;
        }
    }
}
