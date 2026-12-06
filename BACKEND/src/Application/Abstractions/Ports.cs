using LocalAiServer.Domain.Audit;
using LocalAiServer.Domain.Catalog;
using LocalAiServer.Domain.Chat;
using LocalAiServer.Domain.Devices;
using LocalAiServer.Domain.Hardware;
using LocalAiServer.Domain.Usage;

namespace LocalAiServer.Application.Abstractions;

// Every interface here is a port: the Application layer states what it needs, Infrastructure provides it. Nothing in this file knows about
// SQLite, HTTP, processes, sockets or the file system.

/// <summary>The host's clock and time zone. Every model request is told the real current date from here (never from training data).</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
    TimeZoneInfo LocalZone { get; }
}

public interface IDeviceRegistry
{
    Task AddAsync(Device device, CancellationToken ct);
    Task UpdateAsync(Device device, CancellationToken ct);
    Task<Device?> FindByIdAsync(string id, CancellationToken ct);
    Task<Device?> FindByTokenHashAsync(string tokenHash, CancellationToken ct);
    Task<IReadOnlyList<Device>> ListAsync(CancellationToken ct);
}

public interface IConversationRepository
{
    Task AddAsync(Conversation conversation, CancellationToken ct);
    Task UpdateAsync(Conversation conversation, CancellationToken ct);
    Task<Conversation?> FindAsync(string id, CancellationToken ct);
    Task<IReadOnlyList<Conversation>> ListByDeviceAsync(string deviceId, int limit, CancellationToken ct);
    Task AddMessageAsync(string conversationId, ChatMessage message, CancellationToken ct);
    Task<IReadOnlyList<ChatMessage>> GetMessagesAsync(string conversationId, int limit, CancellationToken ct);
    Task ClearMessagesAsync(string conversationId, CancellationToken ct);
    Task DeleteAsync(string conversationId, CancellationToken ct);
}

public interface IAuditLog
{
    Task WriteAsync(string type, string actor, string detail, CancellationToken ct = default);
    Task<IReadOnlyList<AuditEvent>> ListAsync(int limit, CancellationToken ct);
}

public sealed record UsageBucket(DateTimeOffset Start, int Requests, long CompletionTokens);

public sealed record UsageBreakdown(string Key, int Requests, long CompletionTokens, double? AvgTotalMs);

public sealed record UsageSummary(
    int Requests,
    int Errors,
    int Cancelled,
    long PromptTokens,
    long CompletionTokens,
    double? AvgFirstTokenMs,
    double? AvgTotalMs,
    double? AvgTokensPerSecond,
    double? AvgQueuedMs,
    double? P95TotalMs,
    IReadOnlyList<UsageBreakdown> ByModel,
    IReadOnlyList<UsageBreakdown> ByDevice,
    IReadOnlyList<UsageBucket> Hourly);

public interface IUsageRepository
{
    Task AddAsync(UsageRecord record, CancellationToken ct);
    Task<UsageSummary> SummarizeAsync(DateTimeOffset since, CancellationToken ct);
    Task<IReadOnlyList<UsageRecord>> RecentAsync(int limit, CancellationToken ct);
}

public interface ISettingsStore
{
    Task<ServerSettings> GetAsync(CancellationToken ct);
    Task SaveAsync(ServerSettings settings, CancellationToken ct);
}

/// <summary>Database health for the health endpoint.</summary>
public interface IDatabaseHealth
{
    Task<bool> PingAsync(CancellationToken ct);
}

public interface ITokenService
{
    /// <summary>A new long-lived device credential (shown to the device once, never stored).</summary>
    string NewDeviceToken();
    /// <summary>A URL-safe random secret of <paramref name="bytes"/> bytes.</summary>
    string NewSecret(int bytes);
    /// <summary>A 6-digit numeric code for manual entry.</summary>
    string NewManualCode();
    string NewId(string prefix);
    /// <summary>SHA-256 (hex) of a high-entropy secret. Plain SHA-256 is appropriate because the inputs are random, not passwords.</summary>
    string Hash(string secret);
    bool HashEquals(string a, string b);
}

public interface IModelCatalog
{
    IReadOnlyList<ModelDefinition> Models { get; }
    EngineDefinition? EngineFor(string platform);
    ModelDefinition? Find(string id);
    /// <summary>When the reviewed catalog was last updated (from the catalog file), if known.</summary>
    string? UpdatedAt => null;
}

/// <summary>
/// Models the host added themselves: pinned from Hugging Face, or existing files on this computer (Ollama, LM Studio, chosen folders).
/// Persisted in the data folder; the reviewed catalog file is never modified.
/// </summary>
public interface IUserModelRegistry
{
    IReadOnlyList<ModelDefinition> Models { get; }
    Task AddAsync(ModelDefinition model, CancellationToken ct);
    Task<bool> RemoveAsync(string id, CancellationToken ct);
}

/// <summary>A model file or runtime model found on this computer (never modified by the server).</summary>
public sealed record LocalModel(
    string Key,
    string Name,
    // ollama, lmstudio or folder.
    string Runtime,
    string? Path,
    long? SizeBytes,
    string? Family,
    string? Parameters,
    string? Quantization,
    // The runtime that owns it is running and lists it, so it can be used there right now.
    bool ReadyInRuntime,
    // A GGUF file the built-in engine can load in place (read-only).
    bool UsableHere,
    string? Sha256,
    // Set when the host already added this file to the server's models.
    string? RegisteredModelId);

/// <summary>One runtime or folder that was checked, and what was found.</summary>
public sealed record LocalSource(
    string Id,
    // ollama, lmstudio or folder.
    string Kind,
    string? Location,
    bool Installed,
    bool Running,
    int ModelCount,
    // null, NOT_FOUND, PERMISSION_DENIED or UNREADABLE.
    string? Error);

public sealed record LocalScanResult(DateTimeOffset ScannedAt, IReadOnlyList<LocalSource> Sources, IReadOnlyList<LocalModel> Models);

/// <summary>
/// Finds models already on this computer through runtime APIs (Ollama, LM Studio) and known model folders, plus folders the host chose.
/// It never scans the whole disk and never writes, moves or deletes anything it finds.
/// </summary>
public interface ILocalModelScanner
{
    Task<LocalScanResult> ScanAsync(IReadOnlyList<string> extraFolders, IReadOnlyList<ModelDefinition> registered, CancellationToken ct);
}

public sealed record HubRepo(string Id, string Author, long Downloads, long Likes, DateTimeOffset? LastModified, string? License, string? PipelineTag);

public sealed record HubFile(string FileName, long SizeBytes, string Sha256, string Quantization);

public sealed record HubRepoFiles(string RepoId, string Revision, string? License, IReadOnlyList<HubFile> Files);

public sealed record SourceCheck(string ModelId, string? RepoId, bool Available, string? Error, long? Downloads, long? Likes, DateTimeOffset? RepoLastModified,
    bool NewerRevision);

/// <summary>Live model information from Hugging Face (search, file listing with sizes and SHA-256, and catalog source checks).</summary>
public interface IModelHub
{
    Task<IReadOnlyList<HubRepo>> SearchAsync(string query, int limit, CancellationToken ct);
    Task<HubRepoFiles> FilesAsync(string repoId, CancellationToken ct);
    Task<SourceCheck> CheckAsync(ModelDefinition model, CancellationToken ct);
}

public enum ModelFileState
{
    NotInstalled,
    /// <summary>A download was interrupted; it can resume.</summary>
    Partial,
    /// <summary>On disk and verified against the pinned SHA-256.</summary>
    Installed,
    /// <summary>A file is present but its size or checksum does not match the catalog: it must be repaired before use.</summary>
    Corrupt,
}

public sealed record DownloadProgress(long DoneBytes, long TotalBytes);

/// <summary>Model files on disk: one application-managed folder; files are never stored in the database.</summary>
public interface IModelStore
{
    string ModelsDirectory { get; }
    string PathFor(ModelDefinition model);
    ModelFileState GetState(ModelDefinition model);
    long PartialBytes(ModelDefinition model);
    /// <summary>Downloads (resuming a partial file), verifies size + SHA-256, and marks the model installed. A mismatch deletes the file.</summary>
    Task DownloadAsync(ModelDefinition model, IProgress<DownloadProgress> progress, CancellationToken ct);
    /// <summary>Re-hashes the installed file. Returns false (and removes the "verified" mark) when it no longer matches.</summary>
    Task<bool> VerifyAsync(ModelDefinition model, CancellationToken ct);
    void Delete(ModelDefinition model);
    void DiscardPartial(ModelDefinition model);
    long? FreeDiskBytes();
}

public interface IHardwareInfoProvider
{
    Task<HardwareProfile> GetProfileAsync(CancellationToken ct);
}

public sealed record GpuUsage(string Name, double? UtilizationPercent, long? MemoryUsedBytes, long? MemoryTotalBytes);

public sealed record SystemMetricsSnapshot(double? CpuPercent, long TotalRamBytes, long AvailableRamBytes, IReadOnlyList<GpuUsage> Gpus);

public interface ISystemMetrics
{
    Task<SystemMetricsSnapshot> SampleAsync(CancellationToken ct);
}

public interface INetworkInfo
{
    /// <summary>IPv4 addresses of active LAN adapters, best first (Wi-Fi/Ethernet with a gateway before virtual adapters).</summary>
    IReadOnlyList<string> LanAddresses();
}

public sealed record DiscoveryAdvertisement(string InstanceName, string HostName, int Port, IReadOnlyDictionary<string, string> Txt);

/// <summary>Announces the server on the local network (mDNS / DNS-SD) so clients find it without typing an address.</summary>
public interface INetworkDiscovery
{
    bool IsRunning { get; }
    string? AdvertisedHostName { get; }
    Task StartAsync(DiscoveryAdvertisement advertisement, CancellationToken ct);
    Task StopAsync();
}

/// <summary>The outbound tunnel to the internet relay (devices anywhere reach the server through it).</summary>
public interface IRemoteAccess
{
    /// <summary>The relay's public address while internet access is switched on (whether or not the tunnel is up right now).</summary>
    string? PublicUrl { get; }
    /// <summary>This computer's id in the cloud (the device app and dashboard address it as /h/&lt;id&gt;).</summary>
    string? HostId { get; }
    /// <summary>off, connecting, connected or error.</summary>
    string State { get; }
    string? LastError { get; }
    DateTimeOffset? ConnectedSince { get; }
    /// <summary>Start, restart or stop the tunnel to match the settings.</summary>
    Task ApplyAsync(bool enabled, string? relayUrl, string? relaySecret);
    Task StopAsync();
}

public interface IQrCodeRenderer
{
    string Svg(string text);
    byte[] Png(string text, int pixelsPerModule);
}
