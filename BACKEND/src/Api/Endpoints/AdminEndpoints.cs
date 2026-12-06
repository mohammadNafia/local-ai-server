using LocalAiServer.Api.Http;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Application.Services;
using LocalAiServer.Domain.Devices;
using LocalAiServer.Domain.Hardware;
using LocalAiServer.Domain.Usage;
using LocalAiServer.Infrastructure;
using LocalAiServer.Infrastructure.Logging;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace LocalAiServer.Api.Endpoints;

public sealed record DeviceDto(string Id, string DisplayName, string Platform, string Status, DateTimeOffset CreatedAt, DateTimeOffset? LastSeenAt,
    DateTimeOffset? RevokedAt, string? LastAddress)
{
    public static DeviceDto From(Device d) =>
        new(d.Id, d.DisplayName, d.Platform, d.Status.ToString().ToLowerInvariant(), d.CreatedAt, d.LastSeenAt, d.RevokedAt, d.LastAddress);
}

public sealed record ConfirmBody(bool Confirm);

public sealed record SelectBody(bool? Start);

public sealed record RenameBody(string? DisplayName);

public sealed record HubAddBody(string? RepoId, string? FileName);

public sealed record UseLocalBody(string? Key, bool? Start);

public sealed record FoldersBody(IReadOnlyList<string>? Folders);

/// <summary>
/// Host management API, used by the dashboard on the host computer only (loopback + Host check + admin key; see
/// <see cref="AdminAuthFilter"/>). Phones and other LAN devices receive 403 for every route here.
/// </summary>
public static class AdminEndpoints
{
    private const string Actor = "host";

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").WithTags("Host (admin)").AddEndpointFilter<AdminAuthFilter>();

        admin.MapGet("/session", async (SettingsService settings, CancellationToken ct) =>
            Results.Json(new { ok = true, serverName = (await settings.GetAsync(ct)).ServerName }));

        // ---- overview, health, hardware --------------------------------------------------------------------------------------
        admin.MapGet("/overview", async (ServerStatusService status, CancellationToken ct) => Results.Json(await status.OverviewAsync(ct)));
        admin.MapGet("/health", async (ServerStatusService status, CancellationToken ct) => Results.Json(await status.HealthAsync(ct)));
        admin.MapGet("/hardware", async (IHardwareInfoProvider hw, IModelCatalog catalog, CancellationToken ct) =>
        {
            var profile = await hw.GetProfileAsync(ct);
            return Results.Json(new { profile, recommendation = ModelRecommender.Recommend(profile, catalog.Models) });
        });

        // ---- models + runtime ------------------------------------------------------------------------------------------------
        admin.MapGet("/models", async (ModelService models, IHardwareInfoProvider hw, IModelCatalog catalog, RuntimeCoordinator coordinator,
            IModelStore store, ModelDiscoveryService discovery, CancellationToken ct) =>
        {
            var profile = await hw.GetProfileAsync(ct);
            var rec = ModelRecommender.Recommend(profile, catalog.Models);
            return Results.Json(new
            {
                models = await models.ListAsync(rec, ct), recommendedModelId = rec.RecommendedModelId, hardwareClass = rec.Class, notes = rec.Notes,
                engine = coordinator.EngineJob, freeDiskBytes = store.FreeDiskBytes(), modelsDirectory = store.ModelsDirectory,
                headroomBytes = ModelService.DiskHeadroomBytes, catalogUpdatedAt = catalog.UpdatedAt, sources = discovery.Sources,
            });
        });
        admin.MapPost("/models/{id}/pause", async (string id, ModelService models) => Results.Json(await models.PauseAsync(id)));

        // ---- discovery: recommendations, models already on this computer, Hugging Face ----------------------------------------
        admin.MapGet("/recommendations", async (double? ramGb, double? vramGb, IHardwareInfoProvider hw, ModelDiscoveryService discovery,
            IModelStore store, CancellationToken ct) =>
        {
            var profile = await hw.GetProfileAsync(ct);
            return Results.Json(new { view = discovery.Recommend(profile, ramGb, vramGb), profile, freeDiskBytes = store.FreeDiskBytes() });
        });
        admin.MapGet("/local-models", async (bool? refresh, ModelDiscoveryService discovery, SettingsService settings, CancellationToken ct) =>
            Results.Json(new { scan = await discovery.ScanAsync(refresh == true, ct), folders = (await settings.GetAsync(ct)).ModelFolders }));
        admin.MapPut("/local-models/folders", async (FoldersBody body, SettingsService settings, ModelDiscoveryService discovery, CancellationToken ct) =>
        {
            var s = await settings.UpdateAsync(x => x with { ModelFolders = body.Folders ?? [] }, Actor, ct);
            return Results.Json(new { scan = await discovery.ScanAsync(force: true, ct), folders = s.ModelFolders });
        });
        admin.MapPost("/local-models/use", async (UseLocalBody body, ModelDiscoveryService discovery, ModelService models, CancellationToken ct) =>
        {
            var found = await discovery.FindScannedAsync(body.Key ?? "", ct);
            var model = await models.AddLocalAsync(found, Actor, ct);
            if (body.Start != false) await models.SelectAsync(model.Id, start: true, Actor, ct);
            await discovery.ScanAsync(force: true, ct);
            return Results.Json(new { ok = true, modelId = model.Id });
        });
        admin.MapGet("/hub/search", async (string? q, IModelHub hub, CancellationToken ct) => Results.Json(await hub.SearchAsync(q ?? "", 24, ct)));
        admin.MapGet("/hub/files", async (string repo, IModelHub hub, CancellationToken ct) => Results.Json(await hub.FilesAsync(repo, ct)));
        admin.MapPost("/hub/add", async (HubAddBody body, IModelHub hub, ModelService models, CancellationToken ct) =>
            Results.Json(await models.AddFromHubAsync(hub, body.RepoId ?? "", body.FileName ?? "", Actor, ct)));
        admin.MapPost("/catalog/check", async (ModelDiscoveryService discovery, CancellationToken ct) => Results.Json(await discovery.CheckSourcesAsync(ct)));
        admin.MapPost("/models/{id}/install", async (string id, ConfirmBody? body, ModelService models, CancellationToken ct) =>
            Results.Json(await models.InstallAsync(id, body?.Confirm == true, Actor, ct), statusCode: 202));
        admin.MapPost("/models/{id}/cancel", async (string id, ModelService models) => Results.Json(await models.CancelAsync(id)));
        admin.MapPost("/models/{id}/verify", async (string id, ModelService models, CancellationToken ct) =>
            Results.Json(new { ok = await models.VerifyAsync(id, Actor, ct) }));
        admin.MapPost("/models/{id}/repair", async (string id, ConfirmBody? body, ModelService models, CancellationToken ct) =>
            Results.Json(await models.RepairAsync(id, body?.Confirm == true, Actor, ct), statusCode: 202));
        admin.MapDelete("/models/{id}", async (string id, ModelService models, CancellationToken ct) =>
        {
            await models.RemoveAsync(id, Actor, ct);
            return Results.NoContent();
        });
        admin.MapPost("/models/{id}/select", async (string id, SelectBody? body, ModelService models, CancellationToken ct) =>
        {
            await models.SelectAsync(id, body?.Start ?? true, Actor, ct);
            return Results.Json(new { ok = true });
        });
        admin.MapGet("/runtime", (RuntimeCoordinator c) => Results.Json(new { status = c.Status, desiredRunning = c.DesiredRunning, engineJob = c.EngineJob }));
        admin.MapPost("/runtime/start", async (RuntimeCoordinator c, CancellationToken ct) =>
        {
            var model = await c.StartAsync(Actor, ct);
            return Results.Json(new { ok = true, modelId = model.Id, status = c.Status });
        });
        admin.MapPost("/runtime/stop", async (RuntimeCoordinator c, CancellationToken ct) =>
        {
            await c.StopAsync(Actor, ct);
            return Results.Json(new { ok = true, status = c.Status });
        });

        // ---- devices + pairing -----------------------------------------------------------------------------------------------
        admin.MapGet("/devices", async (DeviceService devices, CancellationToken ct) => Results.Json((await devices.ListAsync(ct)).Select(DeviceDto.From)));
        admin.MapPatch("/devices/{id}", async (string id, RenameBody body, DeviceService devices, CancellationToken ct) =>
            Results.Json(DeviceDto.From(await devices.RenameAsync(id, body.DisplayName ?? "", Actor, ct))));
        admin.MapDelete("/devices/{id}", async (string id, DeviceService devices, CancellationToken ct) =>
            Results.Json(DeviceDto.From(await devices.RevokeAsync(id, Actor, ct))));

        admin.MapPost("/pairing", async (bool? forceNew, PairingService pairing, ServerStatusService status, IQrCodeRenderer qr, IRemoteAccess remote, CancellationToken ct) =>
        {
            // the Hub window and the dashboard share the open QR; ?forceNew=true replaces it ("New code")
            var t = forceNew == true ? await pairing.StartSessionAsync(Actor, ct) : await pairing.GetOrStartSessionAsync(Actor, ct);
            var url = PairingUrl(status.PreferredUrl(), t.LinkCode, remote.HostId);
            return Results.Json(new { sessionId = t.SessionId, url, manualCode = t.ManualCode, expiresAt = t.ExpiresAt, qrSvg = qr.Svg(url), serverUrls = status.Urls() });
        });
        admin.MapGet("/pairing/{sessionId}", (string sessionId, PairingService pairing) => Results.Json(new { open = pairing.IsSessionOpen(sessionId) }));
        admin.MapGet("/pairing-requests", (PairingService pairing) => Results.Json(pairing.Pending()));
        admin.MapPost("/pairing-requests/{id}/approve", async (string id, PairingService pairing, CancellationToken ct) =>
        {
            await pairing.ApproveAsync(id, Actor, ct);
            return Results.Json(new { ok = true });
        });
        admin.MapPost("/pairing-requests/{id}/deny", async (string id, PairingService pairing, CancellationToken ct) =>
        {
            await pairing.DenyAsync(id, Actor, ct);
            return Results.Json(new { ok = true });
        });

        // ---- usage, audit, logs, settings ------------------------------------------------------------------------------------
        admin.MapGet("/usage", async (int? hours, IUsageRepository usage, IClock clock, CancellationToken ct) =>
        {
            var since = clock.UtcNow - TimeSpan.FromHours(Math.Clamp(hours ?? 24, 1, 24 * 90));
            return Results.Json(new { since, summary = await usage.SummarizeAsync(since, ct), recent = await usage.RecentAsync(50, ct) });
        });
        admin.MapGet("/audit", async (int? limit, IAuditLog audit, CancellationToken ct) =>
            Results.Json(await audit.ListAsync(Math.Clamp(limit ?? 100, 1, 1000), ct)));
        admin.MapGet("/logs", (int? lines, DataPaths paths) => Results.Json(new { lines = TailLogs(paths, Math.Clamp(lines ?? 200, 1, 2000)) }));
        admin.MapGet("/settings", async (SettingsService settings, ServerOptions options, CancellationToken ct) =>
            Results.Json(new { settings = await settings.GetAsync(ct), port = options.Port, dataDirectory = options.DataDirectory, listenOnLan = options.ListenOnLan }));
        admin.MapGet("/remote", (IRemoteAccess remote) =>
            Results.Json(new { state = remote.State, publicUrl = remote.PublicUrl, hostId = remote.HostId, lastError = remote.LastError, connectedSince = remote.ConnectedSince }));
        admin.MapPut("/settings", async (ServerSettings body, SettingsService settings, CancellationToken ct) =>
            Results.Json(await settings.UpdateAsync(_ => body, Actor, ct)));

        // ---- the host's own test chat (device id "host") ---------------------------------------------------------------------
        admin.MapGet("/chat/conversations", async (ChatService chat, CancellationToken ct) =>
            Results.Json((await chat.ListAsync(DeviceService.HostDeviceId, ct)).Select(ConversationDto.From)));
        admin.MapGet("/chat/conversations/{id}", async (string id, ChatService chat, CancellationToken ct) =>
        {
            var (c, messages) = await chat.GetAsync(DeviceService.HostDeviceId, id, ct);
            return Results.Json(new { conversation = ConversationDto.From(c), messages = messages.Select(MessageDto.From) });
        });
        admin.MapDelete("/chat/conversations/{id}", async (string id, ChatService chat, CancellationToken ct) =>
        {
            await chat.DeleteAsync(DeviceService.HostDeviceId, id, ct);
            return Results.NoContent();
        });
        admin.MapPost("/chat/stream", (ChatRequestBody body, HttpContext http, ChatService chat, IOptions<JsonOptions> json) =>
            DeviceEndpoints.StreamAsync(http, DeviceService.HostDeviceId, UsageRecord.SourceHost, body, chat, json.Value.SerializerOptions));
        admin.MapPost("/chat/{requestId}/cancel", (string requestId, ActiveRequests active) =>
            Results.Json(new { cancelled = active.Cancel(requestId, DeviceService.HostDeviceId) }));
    }

    /// <summary>The QR content: the client page on the host's LAN address, with the one-time code in the fragment (never sent in HTTP logs).</summary>
    public static string PairingUrl(string baseUrl, string linkCode, string? hostId = null) =>
        hostId is null ? $"{baseUrl}/pair#code={Uri.EscapeDataString(linkCode)}" : $"{baseUrl}/pair#host={hostId}&code={Uri.EscapeDataString(linkCode)}";

    private static IReadOnlyList<string> TailLogs(DataPaths paths, int lines)
    {
        var file = Directory.Exists(paths.Logs) ? Directory.GetFiles(paths.Logs, "server-*.log").OrderDescending().FirstOrDefault() : null;
        if (file is null) return Array.Empty<string>();
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            var all = new Queue<string>();
            while (reader.ReadLine() is { } line)
            {
                all.Enqueue(JsonFileLoggerProvider.Redact(line));
                if (all.Count > lines) all.Dequeue();
            }
            return all.ToArray();
        }
        catch (IOException) { return Array.Empty<string>(); }
    }
}
