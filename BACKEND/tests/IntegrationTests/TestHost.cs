using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using LocalAiServer.Api;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Catalog;
using LocalAiServer.Infrastructure.Catalog;
using LocalAiServer.Infrastructure.Models;
using LocalAiServer.Infrastructure.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LocalAiServer.IntegrationTests;

/// <summary>
/// A scripted <see cref="ILocalInferenceRuntime"/>: deterministic tokens, optional per-token delay, request capture and simulated crashes.
/// It is substituted at the runtime seam only — HTTP, auth, queue, SQLite, pairing, SSE are all the real code. (The real llama.cpp runtime
/// is exercised by scripts/e2e_test.py against a real model.)
/// </summary>
public sealed class ScriptedRuntime : ILocalInferenceRuntime
{
    private RuntimeState _state = RuntimeState.Stopped;
    private string? _loaded;
    private string? _error;
    public List<InferenceRequest> Requests { get; } = new();
    public string[] Tokens { get; set; } = { "Hello", ",", " world" };
    public TimeSpan TokenDelay { get; set; } = TimeSpan.Zero;
    public int LoadCount;
    public int Restarts;

    public RuntimeStatus Status => new(_state, "scripted", "test", true, _state == RuntimeState.Ready ? _loaded : null,
        _state == RuntimeState.Ready ? "CPU" : null, null, _error, Restarts, 1, null, null, null);

    public event Action<string>? Crashed;

    public Task EnsureEngineAsync(IProgress<DownloadProgress>? progress, CancellationToken ct) => Task.CompletedTask;

    public Task LoadAsync(ModelDefinition model, string modelPath, RuntimeLoadOptions options, CancellationToken ct)
    {
        if (!File.Exists(modelPath)) throw new RuntimeException(RuntimeErrors.ModelNotInstalled, "missing");
        if (_error == RuntimeErrors.Crashed) Restarts++;
        Interlocked.Increment(ref LoadCount);
        _loaded = model.Id;
        _error = null;
        _state = RuntimeState.Ready;
        return Task.CompletedTask;
    }

    public Task UnloadAsync(CancellationToken ct)
    {
        _state = RuntimeState.Stopped;
        _loaded = null;
        return Task.CompletedTask;
    }

    public void SimulateCrash()
    {
        var model = _loaded!;
        _state = RuntimeState.Error;
        _error = RuntimeErrors.Crashed;
        Crashed?.Invoke(model);
    }

    public async IAsyncEnumerable<InferenceChunk> StreamChatAsync(InferenceRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        if (_state != RuntimeState.Ready) throw new RuntimeException(RuntimeErrors.NotLoaded, "not loaded");
        lock (Requests) Requests.Add(request);
        foreach (var t in Tokens)
        {
            if (TokenDelay > TimeSpan.Zero) await Task.Delay(TokenDelay, ct);
            ct.ThrowIfCancellationRequested();
            yield return new TextChunk(t);
        }
        yield return new CompletionChunk("stop", 10, Tokens.Length, 99.5);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Lets a test choose the client address (default loopback) via the X-Test-Client-IP header, to simulate LAN devices.</summary>
internal sealed class ClientAddressStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((ctx, nxt) =>
        {
            ctx.Connection.RemoteIpAddress = ctx.Request.Headers.TryGetValue("X-Test-Client-IP", out var ip) ? IPAddress.Parse(ip!) : IPAddress.Loopback;
            return nxt(ctx);
        });
        next(app);
    };
}

internal sealed class NoDiscovery : INetworkDiscovery
{
    public bool IsRunning => false;
    public string? AdvertisedHostName => null;
    public Task StartAsync(DiscoveryAdvertisement advertisement, CancellationToken ct) => Task.CompletedTask;
    public Task StopAsync() => Task.CompletedTask;
}

public sealed class TestHost : IAsyncDisposable
{
    /// <summary>A tiny fake "model" (random bytes) the test catalog pins by size and SHA-256, served by <see cref="FakeModelServer"/>.</summary>
    public static readonly byte[] TinyModel = RandomNumberGenerator.GetBytes(64 * 1024);
    public static readonly string TinySha = Convert.ToHexStringLower(SHA256.HashData(TinyModel));

    public WebApplication App { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;
    public ScriptedRuntime Runtime { get; private set; } = null!;
    public string DataDir { get; private set; } = null!;
    public string AdminKey { get; private set; } = null!;

    public static async Task<TestHost> StartAsync(bool preinstallModel = true, string? dataDir = null, Action<ServerSettings>? _ = null)
    {
        var h = new TestHost { DataDir = dataDir ?? Path.Combine(Path.GetTempPath(), "lai-it-" + Guid.NewGuid().ToString("N")), Runtime = new ScriptedRuntime() };
        var catalog = JsonModelCatalog.FromJson($$"""
            {"models":[
              {"id":"tiny","tier":"fast","displayName":"Tiny","description":"test model","fileName":"tiny.gguf","downloadUrl":"https://models.test/tiny.gguf",
               "sha256":"{{TinySha}}","sizeBytes":{{TinyModel.Length}},"minRamGb":1,"recommendedRamGb":1,"contextLength":4096,"family":"test","parameters":"1M","quantization":"none","license":"MIT"},
              {"id":"other","tier":"balanced","displayName":"Other","description":"never installed","fileName":"other.gguf","downloadUrl":"https://models.test/other.gguf",
               "sha256":"{{new string('a', 64)}}","sizeBytes":10,"minRamGb":1,"recommendedRamGb":1,"contextLength":4096,"family":"test","parameters":"1M","quantization":"none","license":"MIT"}
            ]}
            """);
        if (preinstallModel)
        {
            var models = Path.Combine(h.DataDir, "models");
            Directory.CreateDirectory(models);
            await File.WriteAllBytesAsync(Path.Combine(models, "tiny.gguf"), TinyModel);
            await File.WriteAllTextAsync(Path.Combine(models, "tiny.gguf.verified"), TinySha);
        }
        h.App = LocalAiServerApp.Build(Array.Empty<string>(), b =>
        {
            b.WebHost.UseTestServer();
            b.Services.AddSingleton<IStartupFilter, ClientAddressStartupFilter>();
            b.Services.AddSingleton<ILocalInferenceRuntime>(h.Runtime);
            b.Services.AddSingleton<IModelCatalog>(catalog);
            b.Services.AddSingleton<INetworkDiscovery, NoDiscovery>();
            b.Services.AddSingleton(new VerifiedDownloader(new HttpClient(new FakeModelServer())));
        }, new ServerOptions { DataDirectory = h.DataDir, ListenOnLan = false, Port = 47899, Version = "test" });
        await h.App.StartAsync();
        h.Client = h.App.GetTestClient();
        h.Client.BaseAddress = new Uri("http://127.0.0.1:47899");
        h.AdminKey = h.App.Services.GetRequiredService<AdminKeyStore>().Key;
        if (preinstallModel) await h.WaitAsync(() => h.Runtime.Status.State == RuntimeState.Ready);
        return h;
    }

    public async Task WaitAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("condition not met");
            await Task.Delay(20);
        }
    }

    public HttpRequestMessage Admin(HttpMethod method, string path, object? body = null)
    {
        var r = new HttpRequestMessage(method, path);
        r.Headers.Add("X-Admin-Key", AdminKey);
        if (body is not null) r.Content = JsonContent.Create(body);
        return r;
    }

    public async Task<JsonNode> AdminJsonAsync(HttpMethod method, string path, object? body = null)
    {
        var res = await Client.SendAsync(Admin(method, path, body));
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{(int)res.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    /// <summary>Pairs a device through the real HTTP flow (session → claim → approve → confirm) and returns its token.</summary>
    public async Task<(string DeviceId, string Token)> PairAsync(string name = "Phone", string ip = "192.168.1.50")
    {
        var session = await AdminJsonAsync(HttpMethod.Post, "/api/admin/pairing");
        var url = session["url"]!.GetValue<string>();
        var code = Uri.UnescapeDataString(url[(url.IndexOf("code=", StringComparison.Ordinal) + 5)..]);
        var claimReq = new HttpRequestMessage(HttpMethod.Post, "/api/pair") { Content = JsonContent.Create(new { code, deviceName = name, platform = "android" }) };
        claimReq.Headers.Add("X-Test-Client-IP", ip);
        var claim = JsonNode.Parse(await (await Client.SendAsync(claimReq)).Content.ReadAsStringAsync())!;
        await AdminJsonAsync(HttpMethod.Post, $"/api/admin/pairing-requests/{claim["requestId"]}/approve");
        var confirm = new HttpRequestMessage(HttpMethod.Post, "/api/pair/confirm")
        {
            Content = JsonContent.Create(new { requestId = claim["requestId"]!.GetValue<string>(), pollSecret = claim["pollSecret"]!.GetValue<string>() }),
        };
        confirm.Headers.Add("X-Test-Client-IP", ip);
        var result = JsonNode.Parse(await (await Client.SendAsync(confirm)).Content.ReadAsStringAsync())!;
        return (result["deviceId"]!.GetValue<string>(), result["token"]!.GetValue<string>());
    }

    public HttpRequestMessage Device(HttpMethod method, string path, string token, object? body = null, string ip = "192.168.1.50")
    {
        var r = new HttpRequestMessage(method, path);
        r.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        r.Headers.Add("X-Test-Client-IP", ip);
        if (body is not null) r.Content = JsonContent.Create(body);
        return r;
    }

    /// <summary>Reads a whole SSE response into (event, data) pairs.</summary>
    public static async Task<List<(string Event, JsonNode? Data)>> ReadSseAsync(HttpResponseMessage res)
    {
        var events = new List<(string, JsonNode?)>();
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync());
        string? ev = null;
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal)) ev = line[7..];
            else if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                var data = line[6..];
                events.Add((ev ?? "message", data == "[DONE]" ? null : JsonNode.Parse(data)));
                ev = null;
            }
        }
        return events;
    }

    public async ValueTask DisposeAsync()
    {
        await App.StopAsync();
        await App.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(DataDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);
}

/// <summary>Serves the tiny test model for download tests (the real VerifiedDownloader does the hashing).</summary>
internal sealed class FakeModelServer : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(request.RequestUri!.AbsolutePath == "/tiny.gguf"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(TestHost.TinyModel) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
}
