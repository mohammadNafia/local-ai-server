using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain;
using LocalAiServer.Domain.Audit;
using LocalAiServer.Domain.Devices;
using LocalAiServer.Domain.Pairing;

namespace LocalAiServer.Application.Services;

/// <summary>What the host shows: the QR payload pieces and the manual code. The secrets exist only here and in the QR; the server keeps hashes.</summary>
public sealed record PairingTicket(string SessionId, string LinkCode, string ManualCode, DateTimeOffset ExpiresAt);

public sealed record PairClaimResult(string RequestId, string PollSecret, PairingRequestStatus Status, DateTimeOffset ExpiresAt);

public sealed record PairConfirmResult(PairingRequestStatus Status, string? DeviceId, string? Token, string? DeviceName);

public sealed record PendingPairing(string RequestId, string DeviceName, string Platform, string? Address, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

/// <summary>
/// Device pairing (ADR-003). Flow: host starts a session (QR + 8-character pairing key) → device claims it with its name → host approves (or the
/// server auto-approves when the host enabled that) → device confirms with its private poll secret and receives its own token, once.
/// <para>Security properties: secrets are random and hashed at rest; a session is single-use and expires after
/// <see cref="SessionLifetime"/>; wrong manual codes burn the session after <see cref="PairingSession.MaxFailedAttempts"/> tries; the
/// token is generated at confirmation and never stored in plain text.</para>
/// Sessions and requests live in memory on purpose: they are minutes long, and a server restart should invalidate them.
/// </summary>
public sealed class PairingService(IDeviceRegistry devices, ITokenService tokens, IClock clock, IAuditLog audit, SettingsService settings)
{
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(5);
    private const string LinkPrefix = "p1.";

    private readonly Lock _lock = new();
    private readonly Dictionary<string, PairingSession> _sessions = new();
    private readonly Dictionary<string, PairingRequest> _requests = new();
    /// <summary>The open session's ticket, kept in memory only while it is usable, so the Hub window and the dashboard show the same QR.</summary>
    private PairingTicket? _current;

    /// <summary>The pairing key on screen changed (new key) or stopped working (null). The cloud connector publishes it so a device that
    /// types only the key is routed to this computer.</summary>
    public event Action<PairingTicket?>? CurrentChanged;

    /// <summary>The ticket on screen while it is usable.</summary>
    public PairingTicket? Current
    {
        get
        {
            lock (_lock) return _current is { } t && _sessions.TryGetValue(t.SessionId, out var s) && s.IsUsable(clock.UtcNow) ? t : null;
        }
    }

    /// <summary>Upper-case, without spaces and dashes: "k7q4-mx2p" → "K7Q4MX2P".</summary>
    public static string NormalizeKey(string code) =>
        new string(code.Where(c => c != '-' && !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();

    /// <summary>Returns the QR that is currently open, or starts a new one when it was used or expired.</summary>
    public async Task<PairingTicket> GetOrStartSessionAsync(string actor, CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (_current is { } t && _sessions.TryGetValue(t.SessionId, out var s) && s.IsUsable(clock.UtcNow)) return t;
        }
        return await StartSessionAsync(actor, ct);
    }

    /// <summary>Creates a new pairing session. Earlier unused sessions are closed, so only the QR on screen works.</summary>
    public async Task<PairingTicket> StartSessionAsync(string actor, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var id = tokens.NewId("ps");
        var secret = tokens.NewSecret(16);
        var manual = tokens.NewManualCode();
        var session = new PairingSession(id, tokens.Hash(secret), tokens.Hash(manual), now, now + SessionLifetime);
        lock (_lock)
        {
            Prune(now);
            foreach (var s in _sessions.Values) s.Consume();
            _sessions[id] = session;
            _current = new PairingTicket(id, LinkPrefix + id + "." + secret, manual, session.ExpiresAt);
        }
        var ticket = _current;
        await audit.WriteAsync(AuditEventTypes.PairingStarted, actor, $"session {id}", ct);
        CurrentChanged?.Invoke(ticket);
        return ticket;
    }

    /// <summary>A device presents a code (QR link code or the typed 8-character pairing key).</summary>
    public async Task<PairClaimResult> ClaimAsync(string code, string deviceName, string platform, string? address, CancellationToken ct = default)
    {
        code = (code ?? string.Empty).Trim();
        if (code.Length is 0 or > 200) throw new AppException(FriendlyErrors.PairingInvalid);
        var name = Device.NormalizeName(deviceName);
        var now = clock.UtcNow;
        PairingRequest request;
        var pollSecret = tokens.NewSecret(24);
        string? failure = null;
        var closed = false;
        lock (_lock)
        {
            Prune(now);
            var session = FindSession(code, now, out var expired);
            if (session is null)
            {
                failure = expired ? FriendlyErrors.PairingExpired : FriendlyErrors.PairingInvalid;
                request = null!;
            }
            else
            {
                session.Consume();
                if (_current?.SessionId == session.Id) { _current = null; closed = true; }
                request = new PairingRequest(tokens.NewId("pr"), session.Id, name, platform, address, tokens.Hash(pollSecret), now);
                _requests[request.Id] = request;
            }
        }
        if (closed) CurrentChanged?.Invoke(null);
        if (failure is not null)
        {
            await audit.WriteAsync(AuditEventTypes.PairingFailed, address ?? "unknown", failure == FriendlyErrors.PairingExpired ? "expired code" : "invalid code", ct);
            throw new AppException(failure);
        }

        var s = await settings.GetAsync(ct);
        await audit.WriteAsync(AuditEventTypes.PairingRequested, address ?? "unknown", $"\"{name}\" ({request.Platform}) request {request.Id}", ct);
        if (s.AutoApprovePairing)
        {
            lock (_lock) request.Approve(now, automatic: true);
            await audit.WriteAsync(AuditEventTypes.PairingApproved, "auto-approve", $"request {request.Id}", ct);
        }
        return new PairClaimResult(request.Id, pollSecret, request.CurrentStatus(now), request.ExpiresAt);
    }

    private PairingSession? FindSession(string code, DateTimeOffset now, out bool expired)
    {
        expired = false;
        if (code.StartsWith(LinkPrefix, StringComparison.Ordinal))
        {
            var rest = code[LinkPrefix.Length..];
            var dot = rest.IndexOf('.');
            if (dot <= 0 || !_sessions.TryGetValue(rest[..dot], out var s)) return null;
            if (!tokens.HashEquals(s.LinkSecretHash, tokens.Hash(rest[(dot + 1)..]))) return null;
            if (!s.IsUsable(now)) { expired = true; return null; }
            return s;
        }
        var key = NormalizeKey(code);
        if (key.Length == 8 && key.All(char.IsAsciiLetterOrDigit))
        {
            var hash = tokens.Hash(key);
            var usable = _sessions.Values.Where(s => s.IsUsable(now)).ToList();
            var match = usable.FirstOrDefault(s => tokens.HashEquals(s.ManualCodeHash, hash));
            if (match is not null) return match;
            // a wrong guess counts against every open session: 5 wrong codes and the on-screen code stops working
            foreach (var s in usable) s.RegisterFailure();
            return null;
        }
        return null;
    }

    public IReadOnlyList<PendingPairing> Pending()
    {
        var now = clock.UtcNow;
        lock (_lock)
        {
            Prune(now);
            return _requests.Values.Where(r => r.CurrentStatus(now) == PairingRequestStatus.Pending)
                .OrderBy(r => r.CreatedAt)
                .Select(r => new PendingPairing(r.Id, r.DeviceName, r.Platform, r.Address, r.CreatedAt, r.ExpiresAt)).ToList();
        }
    }

    /// <summary>Whether the newest session is still waiting to be scanned (the dashboard refreshes the QR when not).</summary>
    public bool IsSessionOpen(string sessionId)
    {
        lock (_lock) return _sessions.TryGetValue(sessionId, out var s) && s.IsUsable(clock.UtcNow);
    }

    public async Task ApproveAsync(string requestId, string actor, CancellationToken ct = default)
    {
        lock (_lock) Get(requestId).Approve(clock.UtcNow);
        await audit.WriteAsync(AuditEventTypes.PairingApproved, actor, $"request {requestId}", ct);
    }

    public async Task DenyAsync(string requestId, string actor, CancellationToken ct = default)
    {
        lock (_lock) Get(requestId).Deny(clock.UtcNow);
        await audit.WriteAsync(AuditEventTypes.PairingDenied, actor, $"request {requestId}", ct);
    }

    /// <summary>
    /// The device asks for its result. Pending → keep polling. Approved → the device is registered and its token returned exactly once.
    /// A wrong poll secret is indistinguishable from an unknown request.
    /// </summary>
    public async Task<PairConfirmResult> ConfirmAsync(string requestId, string pollSecret, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        PairingRequest r;
        lock (_lock)
        {
            if (!_requests.TryGetValue(requestId ?? string.Empty, out r!) || string.IsNullOrEmpty(pollSecret)
                || !tokens.HashEquals(r.PollSecretHash, tokens.Hash(pollSecret)))
                throw new AppException(FriendlyErrors.PairingInvalid);
            var status = r.CurrentStatus(now);
            switch (status)
            {
                case PairingRequestStatus.Pending: return new PairConfirmResult(status, null, null, r.DeviceName);
                case PairingRequestStatus.Denied: throw new AppException(FriendlyErrors.PairingDenied);
                case PairingRequestStatus.Expired: throw new AppException(FriendlyErrors.PairingExpired);
                case PairingRequestStatus.Completed: throw new AppException(FriendlyErrors.PairingInvalid);
            }
            // claim the completion inside the lock so two concurrent confirms cannot both receive a token
            r.Complete("pending-" + r.Id, now);
        }

        var token = tokens.NewDeviceToken();
        var device = new Device(tokens.NewId("dev"), r.DeviceName, r.Platform, tokens.Hash(token), now);
        device.Touch(now, r.Address);
        await devices.AddAsync(device, ct);
        await audit.WriteAsync(AuditEventTypes.DevicePaired, r.AutoApproved ? "auto-approve" : "host",
            $"\"{device.DisplayName}\" ({device.Platform}) as {device.Id}", ct);
        return new PairConfirmResult(PairingRequestStatus.Completed, device.Id, token, device.DisplayName);
    }

    private PairingRequest Get(string requestId) =>
        _requests.TryGetValue(requestId, out var r) ? r : throw new AppException(FriendlyErrors.NotFound);

    private void Prune(DateTimeOffset now)
    {
        foreach (var id in _sessions.Where(kv => now - kv.Value.ExpiresAt > TimeSpan.FromMinutes(10)).Select(kv => kv.Key).ToList()) _sessions.Remove(id);
        foreach (var id in _requests.Where(kv => now - kv.Value.ExpiresAt > TimeSpan.FromMinutes(10)).Select(kv => kv.Key).ToList()) _requests.Remove(id);
    }
}
