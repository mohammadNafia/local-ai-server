using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Application.Services;
using LocalAiServer.Domain.Audit;
using LocalAiServer.Infrastructure.Persistence;
using LocalAiServer.Infrastructure.Security;

namespace LocalAiServer.Api.Hosting;

/// <summary>
/// Start-up and shut-down of the server: database migration, settings → queue, model auto-start, LAN discovery, audit entries; and
/// reactions to settings changes (concurrency, discovery, server name). Shutdown stops discovery (goodbye packet) and the engine.
/// </summary>
public sealed class ServerLifecycle(
    SqliteDatabase db,
    SettingsService settings,
    InferenceQueue queue,
    RuntimeCoordinator coordinator,
    INetworkDiscovery discovery,
    IRemoteAccess remote,
    ILocalInferenceRuntime runtime,
    IAuditLog audit,
    AdminKeyStore adminKey,
    ServerOptions options,
    ILogger<ServerLifecycle> log) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        await db.MigrateAsync(ct);
        _ = adminKey.Key; // create the dashboard key on first start
        var s = await settings.GetAsync(ct);
        queue.MaxConcurrent = s.MaxConcurrentRequests;
        settings.Changed += OnSettingsChanged;
        await audit.WriteAsync(AuditEventTypes.ServerStarted, "system", $"version {options.Version}, port {options.Port}, {(options.ListenOnLan ? "LAN" : "loopback only")}", ct);
        log.LogInformation("Local AI Server {Version} starting on port {Port} ({Scope}); data in {Dir}", options.Version, options.Port,
            options.ListenOnLan ? "LAN" : "loopback only", options.DataDirectory);
        await coordinator.InitializeAsync(ct);
        // internet-only mode: no LAN announcement, devices come through the relay
        if (s.DiscoveryEnabled && options.ListenOnLan && !InternetOnly(s)) await StartDiscoveryAsync(s);
        await ApplyRemoteAsync(s);
    }

    /// <summary>The cloud in use: the owner's own address, else the default cloud of this build.</summary>
    private string? CloudUrl(ServerSettings s) => s.RelayUrl ?? options.CloudUrl;

    private bool InternetOnly(ServerSettings s) => s.RemoteAccessEnabled && CloudUrl(s) is not null;

    private Task ApplyRemoteAsync(ServerSettings s) => remote.ApplyAsync(s.RemoteAccessEnabled, CloudUrl(s), s.RelaySecret);

    private Task StartDiscoveryAsync(ServerSettings s) => discovery.StartAsync(new DiscoveryAdvertisement(s.ServerName, options.DiscoveryHostName, options.Port,
        new Dictionary<string, string> { ["v"] = options.Version, ["api"] = "/api", ["openai"] = s.OpenAiApiEnabled ? "/v1" : "off", ["pair"] = "required" }),
        CancellationToken.None);

    private void OnSettingsChanged(ServerSettings before, ServerSettings after)
    {
        queue.MaxConcurrent = after.MaxConcurrentRequests;
        _ = Task.Run(async () =>
        {
            try
            {
                if (options.ListenOnLan && (before.DiscoveryEnabled != after.DiscoveryEnabled || before.ServerName != after.ServerName
                                            || before.OpenAiApiEnabled != after.OpenAiApiEnabled || InternetOnly(before) != InternetOnly(after)))
                {
                    await discovery.StopAsync();
                    if (after.DiscoveryEnabled && !InternetOnly(after)) await StartDiscoveryAsync(after);
                }
                await ApplyRemoteAsync(after);
                // the engine's slot count and context size are fixed at load: reload when they change
                var reload = before.MaxConcurrentRequests != after.MaxConcurrentRequests || before.ContextTokens != after.ContextTokens
                             || before.ForceCpu != after.ForceCpu;
                if (reload && coordinator.Status.State == RuntimeState.Ready)
                {
                    log.LogInformation("Reloading the model to apply new engine settings");
                    await coordinator.StopAsync("settings", CancellationToken.None);
                    await coordinator.StartAsync("settings", CancellationToken.None);
                }
            }
            catch (Exception e) when (e is RuntimeException or AppException)
            {
                log.LogWarning("Could not apply settings change: {Message}", e.Message);
            }
        });
    }

    public async Task StopAsync(CancellationToken ct)
    {
        settings.Changed -= OnSettingsChanged;
        await discovery.StopAsync();
        await remote.StopAsync();
        await runtime.DisposeAsync();
        try { await audit.WriteAsync(AuditEventTypes.ServerStopped, "system", "shutdown", CancellationToken.None); }
        catch (Exception e) { log.LogDebug("Could not audit shutdown: {Message}", e.Message); }
        log.LogInformation("Local AI Server stopped");
    }
}
