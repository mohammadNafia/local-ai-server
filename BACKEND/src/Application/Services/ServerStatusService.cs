using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Hardware;

namespace LocalAiServer.Application.Services;

public sealed record HealthReport(string Server, string Runtime, string Model, string Database, string Network, string? LoadedModel, string? RuntimeError)
{
    public bool Healthy => Server == "healthy" && Database == "healthy" && Runtime != "error";
}

public sealed record QueueInfo(int Running, int Waiting, int MaxConcurrent);

public sealed record Overview(
    string ServerName,
    string Version,
    bool Online,
    DateTimeOffset StartedAt,
    long UptimeSeconds,
    string? ActiveModelId,
    RuntimeStatus Runtime,
    bool RuntimeDesired,
    QueueInfo Queue,
    int ActiveDevices,
    int TotalDevices,
    int RequestsSinceStart,
    UsageSummary Today,
    SystemMetricsSnapshot System,
    HardwareProfile Hardware,
    IReadOnlyList<string> Urls,
    string? DiscoveryHost,
    JobProgress? EngineJob);

/// <summary>Assembles the dashboard overview and the health report from the other services.</summary>
public sealed class ServerStatusService(
    SettingsService settings,
    RuntimeCoordinator coordinator,
    InferenceQueue queue,
    IDeviceRegistry devices,
    IUsageRepository usage,
    IHardwareInfoProvider hardware,
    ISystemMetrics metrics,
    INetworkInfo network,
    INetworkDiscovery discovery,
    IDatabaseHealth database,
    IClock clock,
    ServerOptions options,
    IRemoteAccess remote)
{
    public DateTimeOffset StartedAt { get; } = clock.UtcNow;

    public IReadOnlyList<string> Urls()
    {
        if (remote.PublicUrl is { } publicUrl) return [publicUrl + "/app"]; // the device app in the cloud (the landing page is "/")
        var list = network.LanAddresses().Select(a => $"http://{a}:{options.Port}").ToList();
        if (discovery.AdvertisedHostName is { } host) list.Add($"http://{host}:{options.Port}");
        return list;
    }

    /// <summary>The address a QR code should carry: the best LAN address (never "localhost": a phone cannot reach that).</summary>
    public string PreferredUrl() => remote.PublicUrl ?? (
        network.LanAddresses().FirstOrDefault() is { } ip ? $"http://{ip}:{options.Port}" : $"http://127.0.0.1:{options.Port}");

    public async Task<Overview> OverviewAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var all = await devices.ListAsync(ct);
        var now = clock.UtcNow;
        var local = TimeZoneInfo.ConvertTime(now, clock.LocalZone);
        var midnight = new DateTimeOffset(local.Date, local.Offset);
        var today = await usage.SummarizeAsync(midnight, ct);
        var sinceStart = await usage.SummarizeAsync(StartedAt, ct);
        return new Overview(s.ServerName, options.Version, true, StartedAt, (long)(now - StartedAt).TotalSeconds, s.ActiveModelId, coordinator.Status,
            coordinator.DesiredRunning, new QueueInfo(queue.Running, queue.Waiting, queue.MaxConcurrent), all.Count(d => d.IsActive), all.Count,
            sinceStart.Requests, today, await metrics.SampleAsync(ct), await hardware.GetProfileAsync(ct), Urls(), discovery.AdvertisedHostName,
            coordinator.EngineJob);
    }

    public async Task<HealthReport> HealthAsync(CancellationToken ct)
    {
        var rt = coordinator.Status;
        var runtime = rt.State switch
        {
            RuntimeState.Ready => "healthy",
            RuntimeState.Starting => "starting",
            RuntimeState.Error => "error",
            RuntimeState.NotInstalled => "not_installed",
            _ => "stopped",
        };
        bool db;
        try { db = await database.PingAsync(ct); }
        catch (Exception) { db = false; }
        var lan = network.LanAddresses().Count > 0;
        var net = remote.PublicUrl is not null ? "internet_" + remote.State : !options.ListenOnLan ? "loopback_only" : lan ? (discovery.IsRunning ? "healthy" : "healthy_no_discovery") : "no_lan";
        return new HealthReport("healthy", runtime, rt.LoadedModelId is null ? "not_loaded" : "loaded", db ? "healthy" : "error", net, rt.LoadedModelId,
            rt.LastError);
    }
}
