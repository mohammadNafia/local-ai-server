namespace LocalAiServer.Domain.Devices;

/// <summary>Lifecycle of a paired device. A revoked device can never be re-activated: it must pair again and gets a new identity.</summary>
public enum DeviceStatus
{
    Active,
    Revoked,
}

/// <summary>
/// A client device (phone, tablet, another PC, a script) that paired with this server. The device holds a bearer token; the server stores only
/// the SHA-256 hash of that token, so a copy of the database does not let anyone impersonate a device.
/// </summary>
public sealed class Device
{
    public const int MaxNameLength = 60;

    public Device(string id, string displayName, string platform, string tokenHash, DateTimeOffset createdAt)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new DomainException("DEVICE_ID_REQUIRED", "A device needs an id.");
        if (string.IsNullOrWhiteSpace(tokenHash)) throw new DomainException("TOKEN_HASH_REQUIRED", "A device needs a token hash.");
        Id = id;
        DisplayName = NormalizeName(displayName);
        Platform = NormalizePlatform(platform);
        TokenHash = tokenHash;
        CreatedAt = createdAt;
        Status = DeviceStatus.Active;
    }

    /// <summary>Rehydration constructor used by repositories.</summary>
    public Device(string id, string displayName, string platform, string tokenHash, DeviceStatus status, DateTimeOffset createdAt,
        DateTimeOffset? lastSeenAt, DateTimeOffset? revokedAt, string? lastAddress)
    {
        Id = id;
        DisplayName = displayName;
        Platform = platform;
        TokenHash = tokenHash;
        Status = status;
        CreatedAt = createdAt;
        LastSeenAt = lastSeenAt;
        RevokedAt = revokedAt;
        LastAddress = lastAddress;
    }

    public string Id { get; }
    public string DisplayName { get; private set; }
    public string Platform { get; }
    public string TokenHash { get; }
    public DeviceStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset? LastSeenAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? LastAddress { get; private set; }

    public bool IsActive => Status == DeviceStatus.Active;

    public void Rename(string name) => DisplayName = NormalizeName(name);

    public void Revoke(DateTimeOffset now)
    {
        if (Status == DeviceStatus.Revoked) return;
        Status = DeviceStatus.Revoked;
        RevokedAt = now;
    }

    /// <summary>Records activity. Returns true when the stored value should be written (throttled to once a minute).</summary>
    public bool Touch(DateTimeOffset now, string? address)
    {
        var changedAddress = address is not null && address != LastAddress;
        if (!changedAddress && LastSeenAt is { } seen && now - seen < TimeSpan.FromMinutes(1)) return false;
        LastSeenAt = now;
        if (address is not null) LastAddress = address;
        return true;
    }

    public static string NormalizeName(string? name)
    {
        var cleaned = new string((name ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0) throw new DomainException("DEVICE_NAME_REQUIRED", "Give the device a name.");
        return cleaned.Length > MaxNameLength ? cleaned[..MaxNameLength] : cleaned;
    }

    public static string NormalizePlatform(string? platform)
    {
        var p = (platform ?? "unknown").Trim().ToLowerInvariant();
        return p is "android" or "ios" or "windows" or "macos" or "linux" or "web" or "script" ? p : "unknown";
    }
}
