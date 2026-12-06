using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Catalog;
using LocalAiServer.Infrastructure;
using LocalAiServer.Infrastructure.Logging;
using LocalAiServer.Infrastructure.Models;
using LocalAiServer.Infrastructure.Network;
using LocalAiServer.Infrastructure.Persistence;
using LocalAiServer.Infrastructure.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace LocalAiServer.UnitTests;

/// <summary>Serves a byte array, optionally honouring Range requests, failing mid-way, or ignoring Range.</summary>
public sealed class FakeFileServer(byte[] content) : HttpMessageHandler
{
    public bool HonourRange { get; set; } = true;
    public int? DropAfterBytes { get; set; }
    public int Requests { get; private set; }
    public List<RangeHeaderValue?> Ranges { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests++;
        Ranges.Add(request.Headers.Range);
        var from = HonourRange && request.Headers.Range?.Ranges.FirstOrDefault()?.From is { } f ? (int)f : 0;
        var bytes = content[from..];
        if (DropAfterBytes is { } drop && drop < bytes.Length)
        {
            DropAfterBytes = null;
            bytes = bytes[..drop];
        }
        var res = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        return Task.FromResult(res);
    }
}

public sealed class DownloadTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lai-test-" + Guid.NewGuid().ToString("N"));
    private static readonly byte[] Content = RandomNumberGenerator.GetBytes(300_000);
    private static readonly string Sha = Convert.ToHexStringLower(SHA256.HashData(Content));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Dest => Path.Combine(_dir, "model.gguf");

    [Fact]
    public async Task Verified_download_succeeds_and_reports_progress()
    {
        var reports = new List<DownloadProgress>();
        var d = new VerifiedDownloader(new HttpClient(new FakeFileServer(Content)));
        await d.DownloadAsync("https://example.org/m.gguf", Sha, Content.Length, Dest, new SyncProgress<DownloadProgress>(reports.Add), CancellationToken.None);
        Assert.Equal(Content, await File.ReadAllBytesAsync(Dest));
        Assert.False(File.Exists(Dest + ".partial"));
        Assert.Equal(Content.Length, reports[^1].DoneBytes);
    }

    [Fact]
    public async Task Checksum_mismatch_deletes_the_file()
    {
        var d = new VerifiedDownloader(new HttpClient(new FakeFileServer(Content)));
        var e = await Assert.ThrowsAsync<AppException>(() =>
            d.DownloadAsync("https://example.org/m.gguf", new string('0', 64), Content.Length, Dest, null, CancellationToken.None));
        Assert.Equal(FriendlyErrors.ChecksumMismatch, e.Code);
        Assert.False(File.Exists(Dest));
        Assert.False(File.Exists(Dest + ".partial"));
    }

    [Fact]
    public async Task Interrupted_download_resumes_with_a_range_request()
    {
        var server = new FakeFileServer(Content) { DropAfterBytes = 100_000 };
        var d = new VerifiedDownloader(new HttpClient(server));
        var first = await Assert.ThrowsAsync<AppException>(() =>
            d.DownloadAsync("https://example.org/m.gguf", Sha, Content.Length, Dest, null, CancellationToken.None));
        Assert.Equal(FriendlyErrors.DownloadFailed, first.Code);
        Assert.Equal(100_000, new FileInfo(Dest + ".partial").Length);

        await d.DownloadAsync("https://example.org/m.gguf", Sha, Content.Length, Dest, null, CancellationToken.None);
        Assert.Equal(100_000, server.Ranges[^1]!.Ranges.First().From);
        Assert.Equal(Content, await File.ReadAllBytesAsync(Dest));
    }

    [Fact]
    public async Task A_server_that_ignores_range_restarts_cleanly()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllBytesAsync(Dest + ".partial", Content[..1000]);
        var d = new VerifiedDownloader(new HttpClient(new FakeFileServer(Content) { HonourRange = false }));
        await d.DownloadAsync("https://example.org/m.gguf", Sha, Content.Length, Dest, null, CancellationToken.None);
        Assert.Equal(Content, await File.ReadAllBytesAsync(Dest));
    }

    [Fact]
    public async Task A_file_larger_than_pinned_is_refused()
    {
        var d = new VerifiedDownloader(new HttpClient(new FakeFileServer(Content)));
        var e = await Assert.ThrowsAsync<AppException>(() => d.DownloadAsync("https://example.org/m.gguf", Sha, 1000, Dest, null, CancellationToken.None));
        Assert.Equal(FriendlyErrors.ChecksumMismatch, e.Code);
        Assert.False(File.Exists(Dest + ".partial"));
    }

    [Fact]
    public async Task Model_store_detects_corruption_and_repairs_by_verification()
    {
        var paths = new DataPaths(_dir);
        paths.EnsureCreated();
        var db = new SqliteDatabase(paths.Database);
        await db.MigrateAsync();
        var store = new FileModelStore(paths, new VerifiedDownloader(new HttpClient(new FakeFileServer(Content))), db);
        var model = new ModelDefinition("t", ModelTier.Fast, "T", "d", "t.gguf", "https://example.org/t.gguf", Sha, Content.Length, 1L << 30, 1L << 30,
            4096, "f", "1B", "Q4", "MIT");

        Assert.Equal(ModelFileState.NotInstalled, store.GetState(model));
        await store.DownloadAsync(model, new SyncProgress<DownloadProgress>(_ => { }), CancellationToken.None);
        Assert.Equal(ModelFileState.Installed, store.GetState(model));
        Assert.True(await store.VerifyAsync(model, CancellationToken.None));

        // flip one byte: same size, wrong content → verification fails and the model is no longer "installed"
        var bytes = await File.ReadAllBytesAsync(store.PathFor(model));
        bytes[12345] ^= 0xFF;
        await File.WriteAllBytesAsync(store.PathFor(model), bytes);
        Assert.False(await store.VerifyAsync(model, CancellationToken.None));
        Assert.Equal(ModelFileState.Corrupt, store.GetState(model));

        // truncated file without marker → corrupt too
        store.Delete(model);
        await File.WriteAllBytesAsync(store.PathFor(model), Content[..10]);
        Assert.Equal(ModelFileState.Corrupt, store.GetState(model));
        store.Delete(model);
        Assert.Equal(ModelFileState.NotInstalled, store.GetState(model));
    }
}

/// <summary>IProgress that reports synchronously (Progress&lt;T&gt; posts to the thread pool, which makes assertions racy).</summary>
public sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
{
    public void Report(T value) => action(value);
}

public class LlamaCppRuntimeTests
{
    private static readonly ModelDefinition Fast = TestCatalog.Real().Find("fast")!;

    [Fact]
    public void Device_list_is_parsed()
    {
        const string output = """
            load_backend: loaded Vulkan backend
            Available devices:
              Vulkan0: NVIDIA GeForce RTX 4060 Laptop GPU (8188 MiB, 7300 MiB free)
              Vulkan1: Intel(R) UHD Graphics (8000 MiB, 7900 MiB free)
            """;
        var devices = LlamaCppRuntime.ParseDevices(output);
        Assert.Equal(2, devices.Count);
        Assert.Equal(("Vulkan0", 7300L), (devices[0].Id, devices[0].FreeMiB));
    }

    [Fact]
    public void Discrete_gpu_with_room_is_chosen_integrated_never()
    {
        var devices = new[]
        {
            new LlamaCppRuntime.EngineDevice("Vulkan0", "NVIDIA GeForce RTX 4060 Laptop GPU", 8188, 7300),
            new LlamaCppRuntime.EngineDevice("Vulkan1", "Intel(R) UHD Graphics", 16000, 15000),
        };
        Assert.Equal((true, "Vulkan0"), (LlamaCppRuntime.Choose(devices, Fast).Gpu, LlamaCppRuntime.Choose(devices, Fast).Device));
        Assert.False(LlamaCppRuntime.Choose(devices[1..], Fast).Gpu);
        Assert.False(LlamaCppRuntime.Choose(new[] { new LlamaCppRuntime.EngineDevice("Vulkan0", "NVIDIA GTX 1050", 2048, 900) }, Fast).Gpu);
    }

    [Fact]
    public void Engine_is_bound_to_loopback_with_an_api_key_and_no_web_ui()
    {
        var installer = new EngineInstaller(TestCatalog.Real(), new DataPaths(Path.GetTempPath()), new VerifiedDownloader(new HttpClient()),
            NullLogger<EngineInstaller>.Instance);
        var rt = new LlamaCppRuntime(installer, NullLogger<LlamaCppRuntime>.Instance);
        var args = rt.Arguments(Fast, "C:/m/fast.gguf", new RuntimeLoadOptions(8192, 2, false));
        Assert.Equal("127.0.0.1", args[args.ToList().IndexOf("--host") + 1]);
        Assert.Contains("--api-key", args);
        Assert.Contains("--no-webui", args);
        Assert.Equal("16384", args[args.ToList().IndexOf("-c") + 1]); // context per slot × parallel slots
        Assert.Equal("2", args[args.ToList().IndexOf("--parallel") + 1]);
        Assert.DoesNotContain("0.0.0.0", args);
    }

    [Fact]
    public void Stream_chunks_are_parsed()
    {
        var token = SseChunk.Parse("""{"choices":[{"delta":{"content":"Hel"},"finish_reason":null}]}""");
        Assert.Equal("Hel", token.Content);
        var last = SseChunk.Parse("""{"choices":[{"delta":{},"finish_reason":"stop"}],"usage":{"prompt_tokens":12,"completion_tokens":34},"timings":{"predicted_per_second":56.7}}""");
        Assert.Equal(("stop", 12, 34, 56.7), (last.FinishReason, last.PromptTokens, last.CompletionTokens, last.TokensPerSecond));
        Assert.NotNull(SseChunk.Parse("""{"error":{"message":"boom"}}""").Error);
        Assert.Null(SseChunk.Parse("not json").Content);
    }
}

public class MdnsTests
{
    private sealed class FixedNetwork(params string[] ips) : INetworkInfo
    {
        public IReadOnlyList<string> LanAddresses() => ips;
    }

    [Fact]
    public void Dns_messages_round_trip()
    {
        var m = new DnsMessage { Id = 7, IsResponse = true, Authoritative = true };
        m.Questions.Add(new DnsQuestion("_localai._tcp.local", DnsType.Ptr, true));
        m.Answers.Add(new DnsRecord("_localai._tcp.local", DnsType.Ptr, 120, "Lab._localai._tcp.local"));
        m.Answers.Add(new DnsRecord("Lab._localai._tcp.local", DnsType.Srv, 120, new SrvData(0, 0, 47800, "local-ai.local"), true));
        m.Answers.Add(new DnsRecord("Lab._localai._tcp.local", DnsType.Txt, 120, new[] { "v=1.0.0", "api=/api" }));
        m.Additionals.Add(new DnsRecord("local-ai.local", DnsType.A, 120, IPAddress.Parse("192.168.1.10"), true));
        var back = DnsMessage.TryDecode(m.Encode())!;
        Assert.Equal(7, back.Id);
        Assert.True(back.Questions[0].UnicastResponse);
        Assert.Equal("Lab._localai._tcp.local", back.Answers[0].Data);
        Assert.Equal(47800, ((SrvData)back.Answers[1].Data).Port);
        Assert.Equal(new[] { "v=1.0.0", "api=/api" }, (string[])back.Answers[2].Data);
        Assert.Equal(IPAddress.Parse("192.168.1.10"), back.Additionals[0].Data);
        Assert.True(back.Additionals[0].CacheFlush);
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1, 2, 3 })]
    [InlineData(new byte[] { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0xC0, 12 })] // name pointer loop
    [InlineData(new byte[] { 0, 0, 0, 0, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0 })] // absurd counts
    public void Malformed_packets_are_ignored(byte[] packet) => Assert.Null(DnsMessage.TryDecode(packet));

    private static async Task<MdnsDiscovery> Advertised()
    {
        var d = new MdnsDiscovery(new FixedNetwork("192.168.1.10"), NullLogger<MdnsDiscovery>.Instance);
        // StartAsync binds UDP 5353; Answer() works without it, but needs the advertisement: start and stop immediately if the port is free
        await d.StartAsync(new DiscoveryAdvertisement("Lab Server", "local-ai", 47800, new Dictionary<string, string> { ["v"] = "1.0.0" }), CancellationToken.None);
        return d;
    }

    [Fact]
    public async Task Service_browse_query_gets_ptr_srv_txt_and_address()
    {
        var d = await Advertised();
        try
        {
            var q = new DnsMessage { Id = 42 };
            q.Questions.Add(new DnsQuestion("_localai._tcp.local", DnsType.Ptr, false));
            var a = d.Answer(q, legacyUnicast: true)!;
            Assert.Equal(42, a.Id);
            Assert.Single(a.Questions);
            Assert.Equal("Lab Server._localai._tcp.local", a.Answers.Single().Data);
            Assert.Contains(a.Additionals, r => r.Type == DnsType.Srv && ((SrvData)r.Data).Port == 47800);
            Assert.Contains(a.Additionals, r => r.Type == DnsType.A && r.Data.Equals(IPAddress.Parse("192.168.1.10")));
            Assert.All(a.Answers.Concat(a.Additionals), r => Assert.False(r.CacheFlush));
            Assert.True(a.Answers.Concat(a.Additionals).All(r => r.Ttl <= 10));
        }
        finally { await d.StopAsync(); }
    }

    [Fact]
    public async Task Host_name_query_resolves_and_unrelated_queries_are_ignored()
    {
        var d = await Advertised();
        try
        {
            var q = new DnsMessage();
            q.Questions.Add(new DnsQuestion("local-ai.local", DnsType.A, false));
            Assert.Equal(IPAddress.Parse("192.168.1.10"), d.Answer(q, false)!.Answers.Single().Data);
            var other = new DnsMessage();
            other.Questions.Add(new DnsQuestion("_printer._tcp.local", DnsType.Ptr, false));
            Assert.Null(d.Answer(other, false));
        }
        finally { await d.StopAsync(); }
    }
}

public class LoggingTests
{
    [Theory]
    [InlineData("token lai_abcdefghijklmnopqrstuvwxyz0123456789", "lai_")]
    [InlineData("key adm_0123456789abcdef0123456789abcdef", "adm_")]
    [InlineData("Authorization: Bearer abc.def.ghi", "abc.def")]
    [InlineData("code=p1.ps_0011aabb.SECRETSECRET", "SECRET")]
    public void Secrets_are_redacted(string input, string mustNotRemain) =>
        Assert.DoesNotContain(mustNotRemain, JsonFileLoggerProvider.Redact(input));
}

public class LocalModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lai-local-" + Guid.NewGuid().ToString("N"));

    public LocalModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static ModelDefinition External(string path, long size) =>
        new("ollama-x", ModelTier.Fast, "x", "d", Path.GetFileName(path), "", "", size, 1L << 30, 1L << 30, 8192, "", "", "", "")
        {
            Origin = ModelOrigins.Ollama,
            LocalPath = path,
        };

    [Fact]
    public async Task External_models_are_used_in_place_and_never_deleted()
    {
        var paths = new DataPaths(Path.Combine(_dir, "data"));
        paths.EnsureCreated();
        var db = new SqliteDatabase(paths.Database);
        await db.MigrateAsync();
        var store = new FileModelStore(paths, new VerifiedDownloader(new HttpClient()), db);
        var userFile = Path.Combine(_dir, "user", "my-model.gguf");
        Directory.CreateDirectory(Path.GetDirectoryName(userFile)!);
        await File.WriteAllBytesAsync(userFile, new byte[2048]);
        var model = External(userFile, 2048);

        Assert.Equal(userFile, store.PathFor(model));
        Assert.Equal(ModelFileState.Installed, store.GetState(model));
        Assert.True(await store.VerifyAsync(model, CancellationToken.None));
        store.DiscardPartial(model);
        store.Delete(model);
        Assert.True(File.Exists(userFile));
        Assert.Equal(new[] { "my-model.gguf" }, Directory.GetFiles(Path.GetDirectoryName(userFile)!).Select(Path.GetFileName));
        var e = await Assert.ThrowsAsync<AppException>(() => store.DownloadAsync(model, new SyncProgress<DownloadProgress>(_ => { }), CancellationToken.None));
        Assert.Equal(FriendlyErrors.LocalFileOnly, e.Code);

        // a file that changed size is reported, not used
        await File.WriteAllBytesAsync(userFile, new byte[100]);
        Assert.Equal(ModelFileState.Corrupt, store.GetState(model));
        File.Delete(userFile);
        Assert.Equal(ModelFileState.NotInstalled, store.GetState(model));
    }

    [Fact]
    public async Task User_registry_round_trips_and_is_merged_after_the_catalog()
    {
        var file = Path.Combine(_dir, "user-models.json");
        var registry = new LocalAiServer.Infrastructure.Catalog.JsonUserModelRegistry(file);
        var path = Path.Combine(_dir, "a.gguf");
        await registry.AddAsync(External(path, 10), CancellationToken.None);
        var reloaded = new LocalAiServer.Infrastructure.Catalog.JsonUserModelRegistry(file);
        var m = Assert.Single(reloaded.Models);
        Assert.Equal(path, m.LocalPath);
        Assert.Equal(ModelOrigins.Ollama, m.Origin);

        var catalog = new LocalAiServer.Infrastructure.Catalog.CompositeModelCatalog(TestCatalog.Real(), reloaded);
        Assert.Equal("ollama-x", catalog.Models.Last().Id);
        Assert.NotNull(catalog.Find("OLLAMA-X"));
        Assert.True(await reloaded.RemoveAsync("ollama-x", CancellationToken.None));
        Assert.Empty(new LocalAiServer.Infrastructure.Catalog.JsonUserModelRegistry(file).Models);
    }

    [Theory]
    [InlineData("registry.ollama.ai/library/qwen3/0.6b", "qwen3:0.6b")]
    [InlineData("registry.ollama.ai/someone/tool/latest", "someone/tool:latest")]
    [InlineData("hf.co/bartowski/Llama-3.2-3B-Instruct-GGUF/Q4_K_M", "hf.co/bartowski/Llama-3.2-3B-Instruct-GGUF:Q4_K_M")]
    public void Ollama_manifest_paths_become_model_names(string relative, string name) =>
        Assert.Equal(name, LocalModelScanner.OllamaName(relative));

    [Fact]
    public async Task Scanner_reports_gguf_files_in_chosen_folders_only()
    {
        var folder = Path.Combine(_dir, "models");
        Directory.CreateDirectory(Path.Combine(folder, "publisher", "repo"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "publisher", "repo", "Model-Q4_K_M.gguf"), new byte[16]);
        await File.WriteAllBytesAsync(Path.Combine(folder, "publisher", "repo", "mmproj-f16.gguf"), new byte[16]);
        await File.WriteAllBytesAsync(Path.Combine(folder, "notes.txt"), new byte[4]);
        var paths = new DataPaths(Path.Combine(_dir, "data"));
        var scanner = new LocalModelScanner(new HttpClient(new FakeFileServer([]) { DropAfterBytes = 0 }), paths);
        var r = await scanner.ScanAsync([folder, Path.Combine(_dir, "missing")], [], CancellationToken.None);
        var m = Assert.Single(r.Models, x => x.Runtime == "folder");
        Assert.Equal("Model-Q4_K_M", m.Name);
        Assert.Equal("Q4_K_M", m.Quantization);
        Assert.True(m.UsableHere);
        Assert.Equal("NOT_FOUND", r.Sources.Single(s => s.Location == Path.Combine(_dir, "missing")).Error);
    }
}
