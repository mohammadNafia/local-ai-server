using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using LocalAiServer.Application.Abstractions;
using Microsoft.Data.Sqlite;

namespace LocalAiServer.IntegrationTests;

public sealed class PairingAndSecurityTests : IAsyncLifetime
{
    private TestHost _h = null!;
    public async Task InitializeAsync() => _h = await TestHost.StartAsync();
    public async Task DisposeAsync() => await _h.DisposeAsync();

    [Fact]
    public async Task Public_health_and_info_need_no_token_but_reveal_no_secrets()
    {
        var health = JsonNode.Parse(await _h.Client.GetStringAsync("/api/health"))!;
        Assert.Equal("healthy", health["server"]!.GetValue<string>());
        Assert.Equal("loaded", health["model"]!.GetValue<string>());
        var info = await _h.Client.GetStringAsync("/api/info");
        Assert.Contains("\"pairingRequired\":true", info);
        Assert.DoesNotContain("adm_", info);
    }

    [Fact]
    public async Task Pairing_over_http_gives_a_working_device_token()
    {
        var (id, token) = await _h.PairAsync("Ali's phone");
        var me = JsonNode.Parse(await (await _h.Client.SendAsync(_h.Device(HttpMethod.Get, "/api/me", token))).Content.ReadAsStringAsync())!;
        Assert.Equal(id, me["id"]!.GetValue<string>());
        Assert.Equal("Ali's phone", me["displayName"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("/api/me")]
    [InlineData("/api/server")]
    [InlineData("/api/conversations")]
    [InlineData("/v1/models")]
    public async Task Device_routes_reject_unpaired_clients(string path)
    {
        var none = new HttpRequestMessage(HttpMethod.Get, path);
        none.Headers.Add("X-Test-Client-IP", "192.168.1.99");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _h.Client.SendAsync(none)).StatusCode);
        var forged = _h.Device(HttpMethod.Get, path, "lai_forgedforgedforgedforgedforgedforgedforged");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _h.Client.SendAsync(forged)).StatusCode);
        var malformed = _h.Device(HttpMethod.Get, path, "garbage");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _h.Client.SendAsync(malformed)).StatusCode);
    }

    [Fact]
    public async Task Chat_is_rejected_without_authentication()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/chat/stream") { Content = JsonContent.Create(new { message = "hi" }) };
        req.Headers.Add("X-Test-Client-IP", "192.168.1.99");
        var res = await _h.Client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Empty(_h.Runtime.Requests);
    }

    [Fact]
    public async Task Revoked_device_is_rejected_and_other_devices_keep_working()
    {
        var (a, tokenA) = await _h.PairAsync("Phone A");
        var (_, tokenB) = await _h.PairAsync("Phone B", "192.168.1.51");
        await _h.AdminJsonAsync(HttpMethod.Delete, $"/api/admin/devices/{a}");
        var res = await _h.Client.SendAsync(_h.Device(HttpMethod.Get, "/api/me", tokenA));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("DEVICE_REVOKED", await res.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await _h.Client.SendAsync(_h.Device(HttpMethod.Get, "/api/me", tokenB, ip: "192.168.1.51"))).StatusCode);
        var devices = await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/devices");
        Assert.Contains(devices.AsArray(), d => d!["id"]!.GetValue<string>() == a && d["status"]!.GetValue<string>() == "revoked");
    }

    [Fact]
    public async Task Admin_api_is_host_only()
    {
        // a phone on the LAN with the right key still cannot manage the server
        var lan = _h.Admin(HttpMethod.Get, "/api/admin/overview");
        lan.Headers.Add("X-Test-Client-IP", "192.168.1.50");
        Assert.Equal(HttpStatusCode.Forbidden, (await _h.Client.SendAsync(lan)).StatusCode);
        // this computer without the key (e.g. a web page making requests to localhost)
        Assert.Equal(HttpStatusCode.Forbidden, (await _h.Client.GetAsync("/api/admin/overview")).StatusCode);
        var wrong = new HttpRequestMessage(HttpMethod.Get, "/api/admin/overview");
        wrong.Headers.Add("X-Admin-Key", "adm_wrong");
        Assert.Equal(HttpStatusCode.Forbidden, (await _h.Client.SendAsync(wrong)).StatusCode);
        // DNS rebinding: right key and loopback, but a foreign Host header
        var rebinding = _h.Admin(HttpMethod.Get, "/api/admin/overview");
        rebinding.Headers.Host = "evil.example.com";
        Assert.Equal(HttpStatusCode.Forbidden, (await _h.Client.SendAsync(rebinding)).StatusCode);
        // a paired device token is not an admin credential
        var (_, token) = await _h.PairAsync();
        var asDevice = _h.Device(HttpMethod.Get, "/api/admin/overview", token, ip: "127.0.0.1");
        Assert.Equal(HttpStatusCode.Forbidden, (await _h.Client.SendAsync(asDevice)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _h.Client.SendAsync(_h.Admin(HttpMethod.Get, "/api/admin/overview"))).StatusCode);
    }

    [Fact]
    public async Task Pairing_endpoint_is_rate_limited_per_address()
    {
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 12; i++)
        {
            var r = new HttpRequestMessage(HttpMethod.Post, "/api/pair") { Content = JsonContent.Create(new { code = "000000", deviceName = "bot" }) };
            r.Headers.Add("X-Test-Client-IP", "192.168.1.66");
            codes.Add((await _h.Client.SendAsync(r)).StatusCode);
        }
        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
        Assert.Equal(10, codes.Count(c => c != HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task Malformed_and_oversized_requests_are_rejected()
    {
        var (_, token) = await _h.PairAsync();
        var bad = _h.Device(HttpMethod.Post, "/api/chat", token);
        bad.Content = new StringContent("{not json", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await _h.Client.SendAsync(bad)).StatusCode);

        var tooLong = _h.Device(HttpMethod.Post, "/api/chat", token, new { message = new string('x', 9000) });
        var res = await _h.Client.SendAsync(tooLong);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("VALIDATION_FAILED", await res.Content.ReadAsStringAsync());

        var huge = _h.Device(HttpMethod.Post, "/api/chat", token);
        huge.Content = new StringContent("{\"message\":\"" + new string('x', 2_000_000) + "\"}", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await _h.Client.SendAsync(huge)).StatusCode);
        Assert.Empty(_h.Runtime.Requests);
    }

    [Fact]
    public async Task Tokens_and_secrets_are_never_stored_in_plain_text()
    {
        var (_, token) = await _h.PairAsync();
        SqliteConnection.ClearAllPools();
        var bytes = await File.ReadAllBytesAsync(Path.Combine(_h.DataDir, "data.db"));
        var wal = Path.Combine(_h.DataDir, "data.db-wal");
        var all = Encoding.UTF8.GetString(bytes) + (File.Exists(wal) ? Encoding.UTF8.GetString(await File.ReadAllBytesAsync(wal)) : "");
        Assert.DoesNotContain(token, all);
        Assert.DoesNotContain(token[4..20], all);
        var logs = string.Join("\n", Directory.GetFiles(Path.Combine(_h.DataDir, "logs")).Select(f =>
        {
            using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return new StreamReader(fs).ReadToEnd();
        }));
        Assert.DoesNotContain(token, logs);
        Assert.DoesNotContain(_h.AdminKey, logs);
    }

    [Fact]
    public async Task Devices_and_conversations_survive_a_server_restart()
    {
        var dir = _h.DataDir;
        var (_, token) = await _h.PairAsync();
        var chat = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", token, new { message = "remember me" }));
        var conversationId = JsonNode.Parse(await chat.Content.ReadAsStringAsync())!["conversationId"]!.GetValue<string>();
        await _h.App.StopAsync();
        await _h.App.DisposeAsync();

        await using var again = await TestHost.StartAsync(dataDir: dir);
        var res = await again.Client.SendAsync(again.Device(HttpMethod.Get, $"/api/conversations/{conversationId}", token));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("remember me", await res.Content.ReadAsStringAsync());
        _h = again; // DisposeAsync of the class disposes the live host
    }
}

public sealed class ChatTests : IAsyncLifetime
{
    private TestHost _h = null!;
    public async Task InitializeAsync() => _h = await TestHost.StartAsync();
    public async Task DisposeAsync() => await _h.DisposeAsync();

    [Fact]
    public async Task Streaming_chat_emits_events_in_order_and_persists_the_conversation()
    {
        var (_, token) = await _h.PairAsync();
        var res = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat/stream", token, new { message = "Say hello" }), HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal("text/event-stream", res.Content.Headers.ContentType!.MediaType);
        var events = await TestHost.ReadSseAsync(res);
        Assert.Equal(new[] { "accepted", "started", "token", "token", "token", "done" }, events.Select(e => e.Event));
        Assert.Equal("Hello, world", string.Concat(events.Where(e => e.Event == "token").Select(e => e.Data!["text"]!.GetValue<string>())));
        var usage = events[^1].Data!["usage"]!;
        Assert.Equal(3, usage["completionTokens"]!.GetValue<int>());
        Assert.NotNull(usage["firstTokenMs"]);

        var conversationId = events[0].Data!["conversationId"]!.GetValue<string>();
        var convo = JsonNode.Parse(await (await _h.Client.SendAsync(_h.Device(HttpMethod.Get, $"/api/conversations/{conversationId}", token))).Content.ReadAsStringAsync())!;
        var messages = convo["messages"]!.AsArray();
        Assert.Equal(new[] { "user", "assistant" }, messages.Select(m => m!["role"]!.GetValue<string>()));
        Assert.Equal("Hello, world", messages[1]!["content"]!.GetValue<string>());
        Assert.Equal("Say hello", convo["conversation"]!["title"]!.GetValue<string>());

        var usageReport = await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/usage");
        Assert.Equal(1, usageReport["summary"]!["requests"]!.GetValue<int>());
    }

    [Fact]
    public async Task Every_request_receives_the_hosts_current_date_in_one_leading_system_message()
    {
        var (_, token) = await _h.PairAsync();
        await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", token, new { message = "What day is it?" }));
        var sent = Assert.Single(_h.Runtime.Requests);
        Assert.Equal("system", sent.Messages[0].Role);
        Assert.Single(sent.Messages, m => m.Role == "system");
        Assert.Contains("Current date: " + DateTimeOffset.Now.ToString("yyyy-MM-dd"), sent.Messages[0].Content);
        Assert.Contains("never guess the date", sent.Messages[0].Content);
        Assert.Equal("What day is it?", sent.Messages[^1].Content);
    }

    [Fact]
    public async Task Continuing_a_conversation_sends_its_history()
    {
        var (_, token) = await _h.PairAsync();
        var first = JsonNode.Parse(await (await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", token, new { message = "My name is Sara." }))).Content.ReadAsStringAsync())!;
        var id = first["conversationId"]!.GetValue<string>();
        await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", token, new { message = "What is my name?", conversationId = id }));
        var second = _h.Runtime.Requests[^1];
        Assert.Equal(new[] { "system", "user", "assistant", "user" }, second.Messages.Select(m => m.Role));
        Assert.Equal("My name is Sara.", second.Messages[1].Content);

        Assert.Equal(HttpStatusCode.NoContent, (await _h.Client.SendAsync(_h.Device(HttpMethod.Post, $"/api/conversations/{id}/clear", token))).StatusCode);
        await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", token, new { message = "Fresh start", conversationId = id }));
        Assert.Equal(new[] { "system", "user" }, _h.Runtime.Requests[^1].Messages.Select(m => m.Role));
    }

    [Fact]
    public async Task A_device_cannot_see_or_touch_another_devices_conversations_or_requests()
    {
        var (_, tokenA) = await _h.PairAsync("A");
        var (_, tokenB) = await _h.PairAsync("B", "192.168.1.51");
        var a = JsonNode.Parse(await (await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", tokenA, new { message = "secret plans" }))).Content.ReadAsStringAsync())!;
        var id = a["conversationId"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.NotFound, (await _h.Client.SendAsync(_h.Device(HttpMethod.Get, $"/api/conversations/{id}", tokenB, ip: "192.168.1.51"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _h.Client.SendAsync(_h.Device(HttpMethod.Delete, $"/api/conversations/{id}", tokenB, ip: "192.168.1.51"))).StatusCode);
        var continueOther = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", tokenB, new { message = "x", conversationId = id }, "192.168.1.51"));
        Assert.Equal(HttpStatusCode.NotFound, continueOther.StatusCode);
        var listB = await (await _h.Client.SendAsync(_h.Device(HttpMethod.Get, "/api/conversations", tokenB, ip: "192.168.1.51"))).Content.ReadAsStringAsync();
        Assert.DoesNotContain(id, listB);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _h.Client.SendAsync(_h.Device(HttpMethod.Post, $"/api/chat/{a["requestId"]}/cancel", tokenB, ip: "192.168.1.51"))).StatusCode);
    }

    [Fact]
    public async Task Cancel_stops_the_generation_and_keeps_the_partial_answer()
    {
        _h.Runtime.Tokens = Enumerable.Range(0, 40).Select(i => $" w{i}").ToArray();
        _h.Runtime.TokenDelay = TimeSpan.FromMilliseconds(50);
        var (_, token) = await _h.PairAsync();
        var res = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat/stream", token, new { message = "long answer" }), HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync());
        string? requestId = null, conversationId = null;
        var events = new List<string>();
        var tokens = 0;
        string? ev = null;
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.StartsWith("event: ")) { ev = line[7..]; events.Add(ev); continue; }
            if (!line.StartsWith("data: ")) continue;
            var data = JsonNode.Parse(line[6..])!;
            if (ev == "accepted") { requestId = data["requestId"]!.GetValue<string>(); conversationId = data["conversationId"]!.GetValue<string>(); }
            if (ev == "token" && ++tokens == 3)
            {
                var cancel = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, $"/api/chat/{requestId}/cancel", token));
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }
            if (ev == "error") Assert.Equal("CANCELLED", data["code"]!.GetValue<string>());
        }
        Assert.Equal("error", events[^1]);
        Assert.True(tokens < 40);
        await Task.Delay(100);
        var convo = await (await _h.Client.SendAsync(_h.Device(HttpMethod.Get, $"/api/conversations/{conversationId}", token))).Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"partial\"", convo);
        var usage = await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/usage");
        Assert.Equal(1, usage["summary"]!["cancelled"]!.GetValue<int>());
    }

    [Fact]
    public async Task Concurrent_requests_queue_and_report_their_position()
    {
        _h.Runtime.Tokens = Enumerable.Range(0, 10).Select(i => $" t{i}").ToArray();
        _h.Runtime.TokenDelay = TimeSpan.FromMilliseconds(40);
        var (_, tokenA) = await _h.PairAsync("A");
        var (_, tokenB) = await _h.PairAsync("B", "192.168.1.51");
        var first = _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat/stream", tokenA, new { message = "one" }), HttpCompletionOption.ResponseHeadersRead);
        await _h.WaitAsync(() => _h.Runtime.Requests.Count == 1);
        var second = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat/stream", tokenB, new { message = "two" }, "192.168.1.51"),
            HttpCompletionOption.ResponseHeadersRead);
        var secondEvents = await TestHost.ReadSseAsync(second);
        var firstEvents = await TestHost.ReadSseAsync(await first);
        Assert.Contains(secondEvents, e => e.Event == "queued" && e.Data!["position"]!.GetValue<int>() == 1);
        Assert.Equal("done", firstEvents[^1].Event);
        Assert.Equal("done", secondEvents[^1].Event);
        Assert.True(secondEvents.Last().Data!["usage"]!["queuedMs"]!.GetValue<long>() > 0);
    }

    [Fact]
    public async Task Per_device_queue_limit_is_enforced()
    {
        _h.Runtime.TokenDelay = TimeSpan.FromMilliseconds(200);
        var (_, token) = await _h.PairAsync();
        var running = Enumerable.Range(0, 2).Select(_ => _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat/stream", token, new { message = "x" }),
            HttpCompletionOption.ResponseHeadersRead)).ToList();
        await _h.WaitAsync(() => _h.Runtime.Requests.Count == 1);
        await Task.Delay(100);
        var third = await TestHost.ReadSseAsync(await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat/stream", token, new { message = "x" }),
            HttpCompletionOption.ResponseHeadersRead));
        Assert.Equal("DEVICE_QUEUE_FULL", third[^1].Data!["code"]!.GetValue<string>());
        foreach (var r in running) await TestHost.ReadSseAsync(await r);
    }

    [Fact]
    public async Task Host_test_chat_works_through_the_admin_api()
    {
        var res = await _h.Client.SendAsync(_h.Admin(HttpMethod.Post, "/api/admin/chat/stream", new { message = "hello from the host" }), HttpCompletionOption.ResponseHeadersRead);
        var events = await TestHost.ReadSseAsync(res);
        Assert.Equal("done", events[^1].Event);
        var list = await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/chat/conversations");
        Assert.Single(list.AsArray());
    }
}

public sealed class OpenAiCompatTests : IAsyncLifetime
{
    private TestHost _h = null!;
    private string _token = null!;
    public async Task InitializeAsync()
    {
        _h = await TestHost.StartAsync();
        (_, _token) = await _h.PairAsync("SDK app");
    }
    public async Task DisposeAsync() => await _h.DisposeAsync();

    [Fact]
    public async Task Models_list_has_openai_shape()
    {
        var json = JsonNode.Parse(await (await _h.Client.SendAsync(_h.Device(HttpMethod.Get, "/v1/models", _token))).Content.ReadAsStringAsync())!;
        Assert.Equal("list", json["object"]!.GetValue<string>());
        Assert.Equal("tiny", json["data"]![0]!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task Non_streaming_completion_and_single_system_message()
    {
        var res = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/v1/chat/completions", _token, new
        {
            model = "tiny",
            messages = new object[]
            {
                new { role = "system", content = "You are terse." },
                new { role = "user", content = "Hi" },
                new { role = "system", content = "Late system message." },
            },
        }));
        // a late system message is merged into the single leading system message (chat templates reject a second one)
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("Late system message.", _h.Runtime.Requests[^1].Messages[0].Content);
        Assert.Equal(new[] { "system", "user" }, _h.Runtime.Requests[^1].Messages.Select(m => m.Role));

        res = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/v1/chat/completions", _token, new
        {
            messages = new object[] { new { role = "user", content = "Hi" }, new { role = "assistant", content = "Hello" } },
        }));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode); // the last message must be the user's

        res = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/v1/chat/completions", _token, new
        {
            model = "tiny",
            messages = new object[] { new { role = "system", content = "You are terse." }, new { role = "user", content = new[] { new { type = "text", text = "Hi" } } } },
            max_tokens = 50,
        }));
        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
        Assert.Equal("chat.completion", json["object"]!.GetValue<string>());
        Assert.Equal("Hello, world", json["choices"]![0]!["message"]!["content"]!.GetValue<string>());
        Assert.Equal(3, json["usage"]!["completion_tokens"]!.GetValue<int>());
        var sent = _h.Runtime.Requests[^1];
        Assert.Single(sent.Messages, m => m.Role == "system");
        Assert.Contains("Current date:", sent.Messages[0].Content);
        Assert.Contains("You are terse.", sent.Messages[0].Content);
        Assert.Equal(50, sent.MaxTokens);
    }

    [Fact]
    public async Task Streaming_completion_follows_the_openai_chunk_format()
    {
        var res = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/v1/chat/completions", _token, new
        {
            messages = new[] { new { role = "user", content = "Hi" } }, stream = true, stream_options = new { include_usage = true },
        }), HttpCompletionOption.ResponseHeadersRead);
        var events = await TestHost.ReadSseAsync(res);
        Assert.Null(events[^1].Data); // [DONE]
        var chunks = events.Where(e => e.Data is not null).Select(e => e.Data!).ToList();
        Assert.All(chunks, c => Assert.Equal("chat.completion.chunk", c["object"]!.GetValue<string>()));
        Assert.Equal("assistant", chunks[0]["choices"]![0]!["delta"]!["role"]!.GetValue<string>());
        var text = string.Concat(chunks.Where(c => c["choices"]!.AsArray().Count > 0).Select(c => c["choices"]![0]!["delta"]!["content"]?.GetValue<string>() ?? ""));
        Assert.Equal("Hello, world", text);
        Assert.Contains(chunks, c => c["choices"]!.AsArray().Count > 0 && c["choices"]![0]!["finish_reason"]?.GetValue<string>() == "stop");
        Assert.Contains(chunks, c => c["usage"]?["completion_tokens"]?.GetValue<int>() == 3);
    }

    [Fact]
    public async Task Unknown_model_unsupported_roles_and_disabled_api_are_refused()
    {
        var res = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/v1/chat/completions", _token, new { model = "gpt-4", messages = new[] { new { role = "user", content = "Hi" } } }));
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        res = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/v1/chat/completions", _token, new { messages = new[] { new { role = "tool", content = "x" } } }));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        res = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/v1/chat/completions", _token, new { messages = new[] { new { role = "user", content = "x" } }, temperature = 5 }));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        var settings = (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/settings"))["settings"]!.AsObject();
        settings["openAiApiEnabled"] = false;
        await _h.AdminJsonAsync(HttpMethod.Put, "/api/admin/settings", settings);
        res = await _h.Client.SendAsync(_h.Device(HttpMethod.Get, "/v1/models", _token));
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}

public sealed class ModelAndRuntimeTests : IAsyncLifetime
{
    private TestHost _h = null!;
    public async Task InitializeAsync() => _h = await TestHost.StartAsync(preinstallModel: false);
    public async Task DisposeAsync() => await _h.DisposeAsync();

    private async Task<string> StateAsync(string id)
    {
        var models = await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/models");
        return models["models"]!.AsArray().Single(m => m!["model"]!["id"]!.GetValue<string>() == id)!["state"]!.GetValue<string>();
    }

    [Fact]
    public async Task Install_requires_confirmation_downloads_verifies_selects_and_starts()
    {
        var noConfirm = await _h.Client.SendAsync(_h.Admin(HttpMethod.Post, "/api/admin/models/tiny/install", new { confirm = false }));
        Assert.Equal(HttpStatusCode.Conflict, noConfirm.StatusCode);
        Assert.Equal("notInstalled", await StateAsync("tiny"));

        var (_, token) = await _h.PairAsync();
        var before = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", token, new { message = "hi" }));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, before.StatusCode);
        Assert.Contains("NO_MODEL", await before.Content.ReadAsStringAsync());

        await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/models/tiny/install", new { confirm = true });
        await _h.WaitAsync(() => _h.Runtime.Status.State == RuntimeState.Ready);
        Assert.Equal("installed", await StateAsync("tiny"));
        var overview = await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/overview");
        Assert.Equal("tiny", overview["activeModelId"]!.GetValue<string>());
        var after = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", token, new { message = "hi" }));
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        var audit = (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/audit")).ToJsonString();
        Assert.Contains("model.installed", audit);
        Assert.Contains("model.selected", audit);
    }

    [Fact]
    public async Task Corruption_is_detected_and_repaired()
    {
        await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/models/tiny/install", new { confirm = true });
        await _h.WaitAsync(() => _h.Runtime.Status.State == RuntimeState.Ready);
        var file = Path.Combine(_h.DataDir, "models", "tiny.gguf");
        var bytes = await File.ReadAllBytesAsync(file);
        bytes[100] ^= 0xFF;
        await File.WriteAllBytesAsync(file, bytes);

        var verify = await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/models/tiny/verify");
        Assert.False(verify["ok"]!.GetValue<bool>());
        Assert.Equal("corrupt", await StateAsync("tiny"));
        var start = await _h.Client.SendAsync(_h.Admin(HttpMethod.Post, "/api/admin/runtime/start"));
        Assert.Contains("MODEL_CORRUPT", await start.Content.ReadAsStringAsync());

        await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/models/tiny/repair", new { confirm = true });
        await _h.WaitAsync(() => StateAsync("tiny").Result == "installed");
        Assert.Equal(TestHost.TinyModel, await File.ReadAllBytesAsync(file));
        Assert.True((await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/models/tiny/verify"))["ok"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Remove_unloads_and_deletes_the_model()
    {
        await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/models/tiny/install", new { confirm = true });
        await _h.WaitAsync(() => _h.Runtime.Status.State == RuntimeState.Ready);
        var res = await _h.Client.SendAsync(_h.Admin(HttpMethod.Delete, "/api/admin/models/tiny"));
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.False(File.Exists(Path.Combine(_h.DataDir, "models", "tiny.gguf")));
        Assert.Equal(RuntimeState.Stopped, _h.Runtime.Status.State);
        Assert.Contains("model.removed", (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/audit")).ToJsonString());
    }

    [Fact]
    public async Task Selecting_a_model_that_is_not_installed_is_refused()
    {
        var res = await _h.Client.SendAsync(_h.Admin(HttpMethod.Post, "/api/admin/models/other/select", new { start = true }));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("MODEL_NOT_INSTALLED", await res.Content.ReadAsStringAsync());
    }
}

public sealed class SupervisionTests : IAsyncLifetime
{
    private TestHost _h = null!;
    public async Task InitializeAsync() => _h = await TestHost.StartAsync();
    public async Task DisposeAsync() => await _h.DisposeAsync();

    [Fact]
    public async Task A_crashed_engine_is_restarted_automatically()
    {
        var coordinator = (LocalAiServer.Application.Services.RuntimeCoordinator)_h.App.Services.GetService(typeof(LocalAiServer.Application.Services.RuntimeCoordinator))!;
        coordinator.RestartDelay = TimeSpan.FromMilliseconds(50);
        var loads = _h.Runtime.LoadCount;
        _h.Runtime.SimulateCrash();
        await _h.WaitAsync(() => _h.Runtime.LoadCount == loads + 1 && _h.Runtime.Status.State == RuntimeState.Ready);
        await _h.WaitAsync(() => _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/audit").Result.ToJsonString().Contains("runtime.restarted"));
        var audit = (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/audit")).ToJsonString();
        Assert.Contains("runtime.crashed", audit);
        Assert.Equal(1, _h.Runtime.Status.Restarts);
    }

    [Fact]
    public async Task Stopped_ai_answers_with_a_friendly_error_and_start_brings_it_back()
    {
        var (_, token) = await _h.PairAsync();
        await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/runtime/stop");
        var res = await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", token, new { message = "hi" }));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("MODEL_NOT_LOADED", await res.Content.ReadAsStringAsync());
        await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/runtime/start");
        Assert.Equal(HttpStatusCode.OK, (await _h.Client.SendAsync(_h.Device(HttpMethod.Post, "/api/chat", token, new { message = "hi" }))).StatusCode);
    }

    [Fact]
    public async Task Invalid_settings_are_rejected_and_valid_ones_apply_to_the_queue()
    {
        var settings = (await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/settings"))["settings"]!.AsObject();
        settings["maxConcurrentRequests"] = 99;
        var bad = await _h.Client.SendAsync(_h.Admin(HttpMethod.Put, "/api/admin/settings", settings));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        settings["maxConcurrentRequests"] = 3;
        settings["serverName"] = "Classroom AI";
        await _h.AdminJsonAsync(HttpMethod.Put, "/api/admin/settings", settings);
        var overview = await _h.AdminJsonAsync(HttpMethod.Get, "/api/admin/overview");
        Assert.Equal(3, overview["queue"]!["maxConcurrent"]!.GetValue<int>());
        Assert.Contains("Classroom AI", await _h.Client.GetStringAsync("/api/info"));
    }

    [Fact]
    public async Task Pairing_qr_points_at_the_client_page_with_the_code_in_the_fragment()
    {
        var session = await _h.AdminJsonAsync(HttpMethod.Post, "/api/admin/pairing");
        var url = session["url"]!.GetValue<string>();
        Assert.Matches(@"^http://[^/]+:47899/pair#code=p1\.", url);
        Assert.StartsWith("<svg", session["qrSvg"]!.GetValue<string>().TrimStart());
        Assert.Matches("^[2-9A-HJKMNP-Z]{8}$", session["manualCode"]!.GetValue<string>());
    }
}
