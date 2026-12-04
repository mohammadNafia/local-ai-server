using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Infrastructure.Network;
using LocalAiServer.Infrastructure.Security;
using Microsoft.Extensions.DependencyInjection;

namespace LocalAiServer.IntegrationTests;

/// <summary>Internet access through the cloud: forwarded requests are remote clients, the online dashboard needs the admin key and the
/// owner's permission, forged forwarding is refused, internet-only mode refuses direct LAN devices.</summary>
public sealed class RemoteAccessTests : IAsyncLifetime
{
    private TestHost _h = null!;
    public async Task InitializeAsync() => _h = await TestHost.StartAsync();
    public async Task DisposeAsync() => await _h.DisposeAsync();

    private string RelayKey => _h.App.Services.GetRequiredService<RelayForwardingKey>().Value;

    private HttpRequestMessage Relayed(HttpMethod method, string path, string? key = null, string client = "203.0.113.7")
    {
        var r = new HttpRequestMessage(method, path);
        r.Headers.Add(RelayForwardingKey.KeyHeader, key ?? RelayKey);
        r.Headers.Add(RelayForwardingKey.ClientHeader, client);
        return r;
    }

    private async Task<HttpStatusCode> SaveSettingsAsync(Action<JsonObject> change)
    {
        var current = (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/settings"))["settings"]!.AsObject();
        change(current);
        return (await _h.Client.SendAsync(_h.Admin(HttpMethod.Put, "/api/admin/settings", current))).StatusCode;
    }

    private async Task EnableInternetOnlyAsync()
    {
        // unreachable cloud: the connector just keeps retrying in the background
        Assert.Equal(HttpStatusCode.OK, await SaveSettingsAsync(s => { s["remoteAccessEnabled"] = true; s["relayUrl"] = "http://127.0.0.1:1"; }));
        await _h.WaitAsync(() => _h.App.Services.GetRequiredService<IRemoteAccess>().PublicUrl is not null);
    }

    [Fact]
    public async Task Online_dashboard_needs_the_admin_key_and_the_owners_permission()
    {
        // without the key: refused, even when the relay reports a loopback client
        var noKey = await _h.Client.SendAsync(Relayed(HttpMethod.Get, "/api/admin/settings", client: "127.0.0.1"));
        Assert.Equal(HttpStatusCode.Forbidden, noKey.StatusCode);
        Assert.Contains("ADMIN_ONLY", await noKey.Content.ReadAsStringAsync());

        // with the key: allowed (remote management is on by default)
        var withKey = Relayed(HttpMethod.Get, "/api/admin/settings");
        withKey.Headers.Add("X-Admin-Key", _h.AdminKey);
        Assert.Equal(HttpStatusCode.OK, (await _h.Client.SendAsync(withKey)).StatusCode);

        // the owner switches remote management off: refused even with the key
        Assert.Equal(HttpStatusCode.OK, await SaveSettingsAsync(s => s["remoteAdminEnabled"] = false));
        var again = Relayed(HttpMethod.Get, "/api/admin/settings");
        again.Headers.Add("X-Admin-Key", _h.AdminKey);
        Assert.Equal(HttpStatusCode.Forbidden, (await _h.Client.SendAsync(again)).StatusCode);
    }

    [Fact]
    public async Task Forged_forwarding_headers_are_refused()
    {
        var res = await _h.Client.SendAsync(Relayed(HttpMethod.Get, "/api/info", key: "not-the-key"));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);

        // the right key from another machine is refused too: only the connector on this computer may forward
        var lan = Relayed(HttpMethod.Get, "/api/info");
        lan.Headers.Add("X-Test-Client-IP", "192.168.1.50");
        Assert.Equal(HttpStatusCode.Forbidden, (await _h.Client.SendAsync(lan)).StatusCode);
    }

    [Fact]
    public async Task Pairing_through_the_cloud_with_the_typed_key_records_the_real_client_address()
    {
        var start = await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/pairing?forceNew=true");
        var key = start["manualCode"]!.GetValue<string>();
        var pair = Relayed(HttpMethod.Post, "/api/pair");
        // people type it in lower case with a dash
        pair.Content = JsonContent.Create(new { code = (key[..4] + "-" + key[4..]).ToLowerInvariant(), deviceName = "Remote phone", platform = "android" });
        Assert.Equal(HttpStatusCode.Accepted, (await _h.Client.SendAsync(pair)).StatusCode);
        var pending = (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/pairing-requests")).AsArray();
        Assert.Contains(pending, p => p!["address"]!.GetValue<string>() == "203.0.113.7");
    }

    [Fact]
    public async Task Internet_only_mode_refuses_direct_lan_devices_but_not_the_cloud_or_host()
    {
        await EnableInternetOnlyAsync();

        var lan = new HttpRequestMessage(HttpMethod.Get, "/api/info");
        lan.Headers.Add("X-Test-Client-IP", "192.168.1.50");
        var refused = await _h.Client.SendAsync(lan);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("INTERNET_ONLY", await refused.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, (await _h.Client.SendAsync(Relayed(HttpMethod.Get, "/api/info"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _h.Client.GetAsync("/api/info")).StatusCode); // host's own browser

        // the QR code carries the cloud address and this computer's host id; the typed key has 8 characters
        var start = await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/pairing?forceNew=true");
        var hostId = _h.App.Services.GetRequiredService<HostIdentity>().HostId;
        Assert.StartsWith($"http://127.0.0.1:1/pair#host={hostId}&code=", start["url"]!.GetValue<string>());
        Assert.Matches("^[2-9A-HJKMNP-Z]{8}$", start["manualCode"]!.GetValue<string>());
        var remote = await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/remote");
        Assert.Equal(hostId, remote["hostId"]!.GetValue<string>());
    }

    [Fact]
    public void Host_id_is_stable_and_matches_the_cloud_formula()
    {
        // same vector as RELAY/test (the cloud recomputes the id from the secret)
        Assert.Equal(HostIdentity.IdFor("hst_test"), HostIdentity.IdFor("hst_test"));
        Assert.Matches("^[a-z2-7]{12}$", HostIdentity.IdFor("hst_test"));
        Assert.Equal("66rdou36lpps", HostIdentity.IdFor("hst_test"));
    }

    [Theory]
    [InlineData("http://relay.example.com", null)] // plain http to a public host
    [InlineData("https://relay.example.com/path", null)]
    [InlineData("https://relay.example.com", "short")]
    public async Task Invalid_cloud_settings_are_rejected(string? url, string? token)
    {
        var current = (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/settings"))["settings"]!.AsObject();
        current["relayUrl"] = url;
        current["relaySecret"] = token;
        var res = await _h.Client.SendAsync(_h.Admin(HttpMethod.Put, "/api/admin/settings", current));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("SETTINGS_INVALID", await res.Content.ReadAsStringAsync());
    }
}
