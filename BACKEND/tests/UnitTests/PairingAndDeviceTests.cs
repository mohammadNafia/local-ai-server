using LocalAiServer.Application;
using LocalAiServer.Application.Services;
using LocalAiServer.Domain;
using LocalAiServer.Domain.Audit;
using LocalAiServer.Domain.Devices;
using LocalAiServer.Domain.Pairing;
using LocalAiServer.Infrastructure.Security;

namespace LocalAiServer.UnitTests;

public class PairingAndDeviceTests
{
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
    private readonly MemoryDevices _devices = new();
    private readonly MemoryAudit _audit = new();
    private readonly MemorySettings _settingsStore = new();
    private readonly TokenService _tokens = new();
    private readonly PairingService _pairing;
    private readonly DeviceService _deviceService;

    public PairingAndDeviceTests()
    {
        var settings = new SettingsService(_settingsStore, _audit);
        _pairing = new PairingService(_devices, _tokens, _clock, _audit, settings);
        _deviceService = new DeviceService(_devices, _tokens, _clock, _audit);
    }

    private async Task<(string DeviceId, string Token)> PairAsync(string name = "Phone")
    {
        var ticket = await _pairing.StartSessionAsync("host");
        var claim = await _pairing.ClaimAsync(ticket.LinkCode, name, "android", "192.168.1.20");
        await _pairing.ApproveAsync(claim.RequestId, "host");
        var result = await _pairing.ConfirmAsync(claim.RequestId, claim.PollSecret);
        return (result.DeviceId!, result.Token!);
    }

    [Fact]
    public async Task Full_flow_issues_a_scoped_token_and_stores_only_its_hash()
    {
        var (id, token) = await PairAsync();
        Assert.StartsWith("lai_", token);
        var stored = Assert.Single(_devices.Items);
        Assert.Equal(id, stored.Id);
        Assert.NotEqual(token, stored.TokenHash);
        Assert.Equal(_tokens.Hash(token), stored.TokenHash);
        Assert.Contains(_audit.Events, e => e.Type == AuditEventTypes.DevicePaired);
        Assert.DoesNotContain(_audit.Events, e => e.Detail.Contains(token));
        Assert.Equal(id, (await _deviceService.AuthenticateAsync(token, null)).Id);
    }

    [Fact]
    public async Task Confirm_is_pending_until_the_host_approves()
    {
        var ticket = await _pairing.StartSessionAsync("host");
        var claim = await _pairing.ClaimAsync(ticket.LinkCode, "Tablet", "ios", null);
        Assert.Equal(PairingRequestStatus.Pending, claim.Status);
        var pending = await _pairing.ConfirmAsync(claim.RequestId, claim.PollSecret);
        Assert.Equal(PairingRequestStatus.Pending, pending.Status);
        Assert.Null(pending.Token);
        Assert.Single(_pairing.Pending());
    }

    [Fact]
    public async Task Token_is_delivered_exactly_once()
    {
        var ticket = await _pairing.StartSessionAsync("host");
        var claim = await _pairing.ClaimAsync(ticket.LinkCode, "Phone", "android", null);
        await _pairing.ApproveAsync(claim.RequestId, "host");
        await _pairing.ConfirmAsync(claim.RequestId, claim.PollSecret);
        var e = await Assert.ThrowsAsync<AppException>(() => _pairing.ConfirmAsync(claim.RequestId, claim.PollSecret));
        Assert.Equal(FriendlyErrors.PairingInvalid, e.Code);
        Assert.Single(_devices.Items);
    }

    [Fact]
    public async Task A_qr_code_works_once()
    {
        var ticket = await _pairing.StartSessionAsync("host");
        await _pairing.ClaimAsync(ticket.LinkCode, "First", "android", null);
        var e = await Assert.ThrowsAsync<AppException>(() => _pairing.ClaimAsync(ticket.LinkCode, "Second", "android", null));
        Assert.Equal(FriendlyErrors.PairingExpired, e.Code);
    }

    [Fact]
    public async Task Expired_pairing_code_is_rejected()
    {
        var ticket = await _pairing.StartSessionAsync("host");
        _clock.Advance(PairingService.SessionLifetime + TimeSpan.FromSeconds(1));
        var e = await Assert.ThrowsAsync<AppException>(() => _pairing.ClaimAsync(ticket.LinkCode, "Late", "android", null));
        Assert.Equal(FriendlyErrors.PairingExpired, e.Code);
    }

    [Fact]
    public async Task Forged_link_secret_is_invalid()
    {
        var ticket = await _pairing.StartSessionAsync("host");
        var forged = ticket.LinkCode[..^4] + "AAAA";
        var e = await Assert.ThrowsAsync<AppException>(() => _pairing.ClaimAsync(forged, "Attacker", "android", null));
        Assert.Equal(FriendlyErrors.PairingInvalid, e.Code);
    }

    [Fact]
    public async Task Manual_code_works_and_five_wrong_guesses_burn_the_session()
    {
        var ticket = await _pairing.StartSessionAsync("host");
        var wrong = ticket.ManualCode == "22222222" ? "33333333" : "22222222";
        for (var i = 0; i < PairingSession.MaxFailedAttempts; i++)
            await Assert.ThrowsAsync<AppException>(() => _pairing.ClaimAsync(wrong, "Guesser", "android", null));
        // even the right code no longer works: brute force cannot outlast the on-screen code
        await Assert.ThrowsAsync<AppException>(() => _pairing.ClaimAsync(ticket.ManualCode, "Guesser", "android", null));

        var fresh = await _pairing.StartSessionAsync("host");
        var claim = await _pairing.ClaimAsync(fresh.ManualCode, "Typist", "windows", null);
        Assert.Equal(PairingRequestStatus.Pending, claim.Status);
    }

    [Fact]
    public async Task New_session_invalidates_the_previous_qr()
    {
        var first = await _pairing.StartSessionAsync("host");
        await _pairing.StartSessionAsync("host");
        await Assert.ThrowsAsync<AppException>(() => _pairing.ClaimAsync(first.LinkCode, "Old QR", "android", null));
    }

    [Fact]
    public async Task Hub_and_dashboard_share_the_open_qr_until_it_is_used()
    {
        var a = await _pairing.GetOrStartSessionAsync("hub");
        var b = await _pairing.GetOrStartSessionAsync("dashboard");
        Assert.Equal(a.LinkCode, b.LinkCode);
        await _pairing.ClaimAsync(a.LinkCode, "Phone", "android", null);
        var c = await _pairing.GetOrStartSessionAsync("hub");
        Assert.NotEqual(a.SessionId, c.SessionId);
    }

    [Fact]
    public async Task Wrong_poll_secret_cannot_collect_the_token()
    {
        var ticket = await _pairing.StartSessionAsync("host");
        var claim = await _pairing.ClaimAsync(ticket.LinkCode, "Phone", "android", null);
        await _pairing.ApproveAsync(claim.RequestId, "host");
        var e = await Assert.ThrowsAsync<AppException>(() => _pairing.ConfirmAsync(claim.RequestId, "not-the-secret"));
        Assert.Equal(FriendlyErrors.PairingInvalid, e.Code);
        Assert.Empty(_devices.Items);
    }

    [Fact]
    public async Task Denied_request_never_becomes_a_device()
    {
        var ticket = await _pairing.StartSessionAsync("host");
        var claim = await _pairing.ClaimAsync(ticket.LinkCode, "Stranger", "android", null);
        await _pairing.DenyAsync(claim.RequestId, "host");
        var e = await Assert.ThrowsAsync<AppException>(() => _pairing.ConfirmAsync(claim.RequestId, claim.PollSecret));
        Assert.Equal(FriendlyErrors.PairingDenied, e.Code);
        Assert.Empty(_devices.Items);
    }

    [Fact]
    public async Task Approval_window_expires()
    {
        var ticket = await _pairing.StartSessionAsync("host");
        var claim = await _pairing.ClaimAsync(ticket.LinkCode, "Slow", "android", null);
        _clock.Advance(PairingRequest.ApprovalWindow + TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<DomainException>(() => _pairing.ApproveAsync(claim.RequestId, "host"));
        var e = await Assert.ThrowsAsync<AppException>(() => _pairing.ConfirmAsync(claim.RequestId, claim.PollSecret));
        Assert.Equal(FriendlyErrors.PairingExpired, e.Code);
    }

    [Fact]
    public async Task Auto_approve_skips_the_host_step()
    {
        _settingsStore.Value = _settingsStore.Value with { AutoApprovePairing = true };
        var ticket = await _pairing.StartSessionAsync("host");
        var claim = await _pairing.ClaimAsync(ticket.LinkCode, "Phone", "android", null);
        Assert.Equal(PairingRequestStatus.Approved, claim.Status);
        Assert.NotNull((await _pairing.ConfirmAsync(claim.RequestId, claim.PollSecret)).Token);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bearer")]
    [InlineData("lai_short")]
    [InlineData("not-a-token-at-all-but-long-enough")]
    [InlineData("lai_0000000000000000000000000000000000000000000")]
    public async Task Malformed_or_unknown_tokens_are_rejected(string? token)
    {
        await PairAsync();
        var e = await Assert.ThrowsAsync<AppException>(() => _deviceService.AuthenticateAsync(token, "10.0.0.9"));
        Assert.Equal(FriendlyErrors.Unauthorized, e.Code);
        Assert.Contains(_audit.Events, x => x.Type == AuditEventTypes.AuthFailed);
    }

    [Fact]
    public async Task Revoking_one_device_does_not_affect_another()
    {
        var (a, tokenA) = await PairAsync("Phone A");
        var (_, tokenB) = await PairAsync("Phone B");
        await _deviceService.RevokeAsync(a, "host");
        var e = await Assert.ThrowsAsync<AppException>(() => _deviceService.AuthenticateAsync(tokenA, null));
        Assert.Equal(FriendlyErrors.DeviceRevoked, e.Code);
        Assert.Equal("Phone B", (await _deviceService.AuthenticateAsync(tokenB, null)).DisplayName);
    }

    [Fact]
    public async Task Rename_updates_the_display_name_and_is_audited()
    {
        var (id, _) = await PairAsync("Old name");
        var d = await _deviceService.RenameAsync(id, "  Living-room tablet  ", "host");
        Assert.Equal("Living-room tablet", d.DisplayName);
        Assert.Contains(_audit.Events, e => e.Type == AuditEventTypes.DeviceRenamed);
    }

    [Fact]
    public void Device_names_are_cleaned_and_limited()
    {
        Assert.Equal("Phone", Device.NormalizeName("\u0007 Phone \n"));
        Assert.Equal(Device.MaxNameLength, Device.NormalizeName(new string('x', 500)).Length);
        Assert.Throws<DomainException>(() => Device.NormalizeName("   "));
        Assert.Equal("unknown", Device.NormalizePlatform("<script>"));
    }

    [Fact]
    public void Tokens_are_random_prefixed_and_hash_consistently()
    {
        var t = new TokenService();
        var a = t.NewDeviceToken();
        var b = t.NewDeviceToken();
        Assert.NotEqual(a, b);
        Assert.StartsWith("lai_", a);
        Assert.True(a.Length >= 40);
        Assert.Equal(t.Hash(a), t.Hash(a));
        Assert.True(t.HashEquals(t.Hash(a), t.Hash(a)));
        Assert.False(t.HashEquals(t.Hash(a), t.Hash(b)));
        Assert.Matches("^[2-9A-HJKMNP-Z]{8}$", t.NewManualCode());
    }
}
