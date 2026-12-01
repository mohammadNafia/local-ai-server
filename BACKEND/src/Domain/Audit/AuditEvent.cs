namespace LocalAiServer.Domain.Audit;

/// <summary>The fixed vocabulary of audit events. Details never contain tokens, secrets, or chat content.</summary>
public static class AuditEventTypes
{
    public const string ServerStarted = "server.started";
    public const string ServerStopped = "server.stopped";
    public const string PairingStarted = "pairing.started";
    public const string PairingRequested = "pairing.requested";
    public const string PairingApproved = "pairing.approved";
    public const string PairingDenied = "pairing.denied";
    public const string PairingFailed = "pairing.failed";
    public const string DevicePaired = "device.paired";
    public const string DeviceRenamed = "device.renamed";
    public const string DeviceRevoked = "device.revoked";
    public const string AuthFailed = "auth.failed";
    public const string ModelInstallStarted = "model.install_started";
    public const string ModelInstalled = "model.installed";
    public const string ModelInstallFailed = "model.install_failed";
    public const string ModelRemoved = "model.removed";
    public const string ModelVerified = "model.verified";
    public const string ModelCorrupt = "model.corrupt";
    public const string ModelSelected = "model.selected";
    public const string RuntimeStarted = "runtime.started";
    public const string RuntimeStopped = "runtime.stopped";
    public const string RuntimeCrashed = "runtime.crashed";
    public const string RuntimeRestarted = "runtime.restarted";
    public const string EngineInstalled = "engine.installed";
    public const string SettingsChanged = "settings.changed";
}

public sealed record AuditEvent(long Id, DateTimeOffset At, string Type, string Actor, string Detail);
