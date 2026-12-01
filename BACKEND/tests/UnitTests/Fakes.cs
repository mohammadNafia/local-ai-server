using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Audit;
using LocalAiServer.Domain.Devices;

namespace LocalAiServer.UnitTests;

public sealed class FakeClock(DateTimeOffset now, TimeZoneInfo? zone = null) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = now;
    public TimeZoneInfo LocalZone { get; set; } = zone ?? TimeZoneInfo.Utc;
    public void Advance(TimeSpan by) => UtcNow += by;
}

public sealed class MemoryDevices : IDeviceRegistry
{
    public readonly List<Device> Items = new();
    public Task AddAsync(Device device, CancellationToken ct) { Items.Add(device); return Task.CompletedTask; }
    public Task UpdateAsync(Device device, CancellationToken ct) => Task.CompletedTask;
    public Task<Device?> FindByIdAsync(string id, CancellationToken ct) => Task.FromResult(Items.FirstOrDefault(d => d.Id == id));
    public Task<Device?> FindByTokenHashAsync(string tokenHash, CancellationToken ct) => Task.FromResult(Items.FirstOrDefault(d => d.TokenHash == tokenHash));
    public Task<IReadOnlyList<Device>> ListAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Device>>(Items.ToList());
}

public sealed class MemoryAudit : IAuditLog
{
    public readonly List<(string Type, string Actor, string Detail)> Events = new();
    public Task WriteAsync(string type, string actor, string detail, CancellationToken ct = default)
    {
        lock (Events) Events.Add((type, actor, detail));
        return Task.CompletedTask;
    }
    public Task<IReadOnlyList<AuditEvent>> ListAsync(int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AuditEvent>>(Events.Select((e, i) => new AuditEvent(i, DateTimeOffset.UtcNow, e.Type, e.Actor, e.Detail)).ToList());
}

public sealed class MemorySettings(ServerSettings? initial = null) : ISettingsStore
{
    public ServerSettings Value = initial ?? new ServerSettings();
    public Task<ServerSettings> GetAsync(CancellationToken ct) => Task.FromResult(Value);
    public Task SaveAsync(ServerSettings settings, CancellationToken ct) { Value = settings; return Task.CompletedTask; }
}
