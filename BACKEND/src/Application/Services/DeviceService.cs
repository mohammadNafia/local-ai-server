using System.Collections.Concurrent;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Audit;
using LocalAiServer.Domain.Devices;

namespace LocalAiServer.Application.Services;

/// <summary>Authenticates device tokens and lets the host view, rename and revoke devices.</summary>
public sealed class DeviceService(IDeviceRegistry registry, ITokenService tokens, IClock clock, IAuditLog audit)
{
    public const string TokenPrefix = "lai_";
    public const string HostDeviceId = "host";
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastFailureAudit = new();

    /// <summary>
    /// Resolves a bearer token to an active device. Malformed and unknown tokens are rejected the same way (no oracle); a revoked device gets
    /// its own code so its app can send the user back to pairing.
    /// </summary>
    public async Task<Device> AuthenticateAsync(string? token, string? address, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length is < 20 or > 200 || !token.StartsWith(TokenPrefix, StringComparison.Ordinal))
        {
            await AuditFailureAsync(address, "missing or malformed token", ct);
            throw new AppException(FriendlyErrors.Unauthorized);
        }
        var device = await registry.FindByTokenHashAsync(tokens.Hash(token), ct);
        if (device is null)
        {
            await AuditFailureAsync(address, "unknown token", ct);
            throw new AppException(FriendlyErrors.Unauthorized);
        }
        if (!device.IsActive)
        {
            await AuditFailureAsync(address, $"revoked device {device.Id}", ct);
            throw new AppException(FriendlyErrors.DeviceRevoked);
        }
        if (device.Touch(clock.UtcNow, address)) await registry.UpdateAsync(device, ct);
        return device;
    }

    /// <summary>Audit failures at most once a minute per address and reason, so a misbehaving client cannot flood the history.</summary>
    private async Task AuditFailureAsync(string? address, string reason, CancellationToken ct)
    {
        var key = (address ?? "?") + "|" + reason;
        var now = clock.UtcNow;
        if (_lastFailureAudit.TryGetValue(key, out var last) && now - last < TimeSpan.FromMinutes(1)) return;
        _lastFailureAudit[key] = now;
        await audit.WriteAsync(AuditEventTypes.AuthFailed, address ?? "unknown", reason, ct);
    }

    public Task<IReadOnlyList<Device>> ListAsync(CancellationToken ct = default) => registry.ListAsync(ct);

    public async Task<Device> RenameAsync(string id, string name, string actor, CancellationToken ct = default)
    {
        var device = await registry.FindByIdAsync(id, ct) ?? throw new AppException(FriendlyErrors.NotFound);
        var before = device.DisplayName;
        device.Rename(name);
        await registry.UpdateAsync(device, ct);
        await audit.WriteAsync(AuditEventTypes.DeviceRenamed, actor, $"{device.Id}: \"{before}\" → \"{device.DisplayName}\"", ct);
        return device;
    }

    /// <summary>Revokes one device. Other devices are unaffected: each has its own token.</summary>
    public async Task<Device> RevokeAsync(string id, string actor, CancellationToken ct = default)
    {
        var device = await registry.FindByIdAsync(id, ct) ?? throw new AppException(FriendlyErrors.NotFound);
        if (device.IsActive)
        {
            device.Revoke(clock.UtcNow);
            await registry.UpdateAsync(device, ct);
            await audit.WriteAsync(AuditEventTypes.DeviceRevoked, actor, $"\"{device.DisplayName}\" ({device.Id})", ct);
        }
        return device;
    }
}
