namespace LocalAiServer.Domain.Pairing;

/// <summary>
/// A short-lived invitation created by the host ("Pair a device"). It carries two secrets:
/// <list type="bullet">
/// <item>a long random <b>link secret</b> placed in the QR code (unguessable, 128 bits);</item>
/// <item>a 6-digit <b>manual code</b> for typing when a camera is not available (guessable in principle, so attempts are limited).</item>
/// </list>
/// Only hashes of both are kept. A session expires after a few minutes, is consumed by the first successful claim, and is destroyed after
/// too many wrong manual codes.
/// </summary>
public sealed class PairingSession(string id, string linkSecretHash, string manualCodeHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
{
    public const int MaxFailedAttempts = 5;

    public string Id { get; } = id;
    public string LinkSecretHash { get; } = linkSecretHash;
    public string ManualCodeHash { get; } = manualCodeHash;
    public DateTimeOffset CreatedAt { get; } = createdAt;
    public DateTimeOffset ExpiresAt { get; } = expiresAt;
    public bool Consumed { get; private set; }
    public int FailedAttempts { get; private set; }

    public bool IsUsable(DateTimeOffset now) => !Consumed && now < ExpiresAt && FailedAttempts < MaxFailedAttempts;

    public void Consume() => Consumed = true;

    public void RegisterFailure() => FailedAttempts++;
}

public enum PairingRequestStatus
{
    /// <summary>Waiting for the host to approve.</summary>
    Pending,
    /// <summary>Approved; the device may collect its token exactly once.</summary>
    Approved,
    Denied,
    Expired,
    /// <summary>The token was delivered. Nothing more can be collected.</summary>
    Completed,
}

/// <summary>
/// A device asking to join, created when it presents a valid pairing secret. The device polls with a private <c>pollSecret</c> (only its
/// hash is stored) so another LAN client that learns the request id cannot collect the token.
/// </summary>
public sealed class PairingRequest
{
    public static readonly TimeSpan ApprovalWindow = TimeSpan.FromMinutes(5);

    public PairingRequest(string id, string sessionId, string deviceName, string platform, string? address, string pollSecretHash, DateTimeOffset createdAt)
    {
        Id = id;
        SessionId = sessionId;
        DeviceName = Devices.Device.NormalizeName(deviceName);
        Platform = Devices.Device.NormalizePlatform(platform);
        Address = address;
        PollSecretHash = pollSecretHash;
        CreatedAt = createdAt;
        ExpiresAt = createdAt + ApprovalWindow;
    }

    public string Id { get; }
    public string SessionId { get; }
    public string DeviceName { get; }
    public string Platform { get; }
    public string? Address { get; }
    public string PollSecretHash { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset ExpiresAt { get; }
    public PairingRequestStatus Status { get; private set; } = PairingRequestStatus.Pending;
    public string? DeviceId { get; private set; }
    public bool AutoApproved { get; private set; }

    public PairingRequestStatus CurrentStatus(DateTimeOffset now) =>
        Status is PairingRequestStatus.Pending or PairingRequestStatus.Approved && now >= ExpiresAt ? PairingRequestStatus.Expired : Status;

    public void Approve(DateTimeOffset now, bool automatic = false)
    {
        if (CurrentStatus(now) != PairingRequestStatus.Pending)
            throw new DomainException("PAIRING_NOT_PENDING", "This pairing request is no longer waiting for approval.");
        Status = PairingRequestStatus.Approved;
        AutoApproved = automatic;
    }

    public void Deny(DateTimeOffset now)
    {
        if (CurrentStatus(now) != PairingRequestStatus.Pending)
            throw new DomainException("PAIRING_NOT_PENDING", "This pairing request is no longer waiting for approval.");
        Status = PairingRequestStatus.Denied;
    }

    public void Complete(string deviceId, DateTimeOffset now)
    {
        if (CurrentStatus(now) != PairingRequestStatus.Approved)
            throw new DomainException("PAIRING_NOT_APPROVED", "This pairing request is not approved.");
        Status = PairingRequestStatus.Completed;
        DeviceId = deviceId;
    }
}
