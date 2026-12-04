using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LocalAiServer.Infrastructure.Network;
using Microsoft.Extensions.DependencyInjection;

namespace LocalAiServer.IntegrationTests;

/// <summary>Internet access through the relay: forwarded requests are remote clients, forged forwarding is refused, internet-only mode.</summary>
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

    private async Task EnableInternetOnlyAsync()
    {
        var current = (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/settings"))["settings"]!.AsObject();
        current["remoteAccessEnabled"] = true;
        current["relayUrl"] = "http://127.0.0.1:1"; // unreachable: the connector just keeps retrying in the background
        current["relaySecret"] = "integration-test-secret-000000";
        var res = await _h.Client.SendAsync(_h.Admin(HttpMethod.Put, "/api/admin/settings", current));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Relayed_requests_never_count_as_the_host()
    {
        var r = Relayed(HttpMethod.Get, "/api/admin/settings");
        r.Headers.Add("X-Admin-Key", _h.AdminKey);
        var res = await _h.Client.SendAsync(r);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Contains("ADMIN_ONLY", await res.Content.ReadAsStringAsync());

        // a relay reporting a loopback client is still not the host
        var spoof = Relayed(HttpMethod.Get, "/api/admin/settings", client: "127.0.0.1");
        spoof.Headers.Add("X-Admin-Key", _h.AdminKey);
        Assert.Equal(HttpStatusCode.Forbidden, (await _h.Client.SendAsync(spoof)).StatusCode);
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
    public async Task Pairing_through_the_relay_records_the_real_client_address()
    {
        var start = await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/pairing?forceNew=true");
        var pair = Relayed(HttpMethod.Post, "/api/pair");
        pair.Content = JsonContent.Create(new { code = start["manualCode"]!.GetValue<string>(), deviceName = "Remote phone", platform = "android" });
        Assert.Equal(HttpStatusCode.Accepted, (await _h.Client.SendAsync(pair)).StatusCode);
        var pending = (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/pairing-requests")).AsArray();
        Assert.Contains(pending, p => p!["address"]!.GetValue<string>() == "203.0.113.7");
    }

    [Fact]
    public async Task Internet_only_mode_refuses_direct_lan_devices_but_not_the_relay_or_host()
    {
        await EnableInternetOnlyAsync();

        var lan = new HttpRequestMessage(HttpMethod.Get, "/api/info");
        lan.Headers.Add("X-Test-Client-IP", "192.168.1.50");
        var refused = await _h.Client.SendAsync(lan);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("INTERNET_ONLY", await refused.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, (await _h.Client.SendAsync(Relayed(HttpMethod.Get, "/api/info"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _h.Client.GetAsync("/api/info")).StatusCode); // host's own browser

        // the QR code now carries the internet address
        var start = await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/pairing?forceNew=true");
        Assert.StartsWith("http://127.0.0.1:1/pair#code=", start["url"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("http://relay.example.com", "integration-test-secret-000000")] // plain http to a public host
    [InlineData("https://relay.example.com/path", "integration-test-secret-000000")]
    [InlineData("https://relay.example.com", "short")]
    [InlineData(null, "integration-test-secret-000000")]
    public async Task Invalid_relay_settings_are_rejected(string? url, string secret)
    {
        var current = (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/settings"))["settings"]!.AsObject();
        current["remoteAccessEnabled"] = true;
        current["relayUrl"] = url;
        current["relaySecret"] = secret;
        var res = await _h.Client.SendAsync(_h.Admin(HttpMethod.Put, "/api/admin/settings", current));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("SETTINGS_INVALID", await res.Content.ReadAsStringAsync());
    }
}
