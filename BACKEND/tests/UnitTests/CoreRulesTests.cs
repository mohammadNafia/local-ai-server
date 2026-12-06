using LocalAiServer.Application;
using LocalAiServer.Application.Services;
using LocalAiServer.Domain;
using LocalAiServer.Domain.Catalog;
using LocalAiServer.Domain.Chat;
using LocalAiServer.Domain.Hardware;
using LocalAiServer.Infrastructure.Catalog;

namespace LocalAiServer.UnitTests;

public class QueueTests
{
    [Fact]
    public async Task One_runs_at_a_time_and_waiters_are_served_in_order()
    {
        var q = new InferenceQueue(1);
        var a = q.Enter("dev-a", 8, 2);
        var b = q.Enter("dev-b", 8, 2);
        var c = q.Enter("dev-c", 8, 2);
        Assert.True(a.IsRunning);
        Assert.Equal((1, 2), (q.Running, q.Waiting));
        Assert.Equal(1, b.Position);
        Assert.Equal(2, c.Position);

        a.Dispose();
        await b.WaitAsync(CancellationToken.None);
        Assert.True(b.IsRunning);
        Assert.False(c.IsRunning);
        Assert.Equal(1, c.Position);
        b.Dispose();
        await c.WaitAsync(CancellationToken.None);
        c.Dispose();
        Assert.Equal((0, 0), (q.Running, q.Waiting));
    }

    [Fact]
    public void A_full_line_is_refused()
    {
        var q = new InferenceQueue(1);
        q.Enter("a", 2, 5);
        q.Enter("b", 2, 5);
        q.Enter("c", 2, 5);
        var e = Assert.Throws<AppException>(() => q.Enter("d", 2, 5));
        Assert.Equal(FriendlyErrors.QueueFull, e.Code);
    }

    [Fact]
    public void One_device_cannot_fill_the_line()
    {
        var q = new InferenceQueue(1);
        q.Enter("greedy", 10, 2);
        q.Enter("greedy", 10, 2);
        var e = Assert.Throws<AppException>(() => q.Enter("greedy", 10, 2));
        Assert.Equal(FriendlyErrors.DeviceQueueFull, e.Code);
        Assert.False(q.Enter("polite", 10, 2).IsRunning); // another device still gets a place
    }

    [Fact]
    public async Task Leaving_the_line_promotes_the_next_and_raising_concurrency_starts_waiters()
    {
        var q = new InferenceQueue(1);
        var running = q.Enter("a", 8, 2);
        var leaver = q.Enter("b", 8, 2);
        var next = q.Enter("c", 8, 2);
        leaver.Dispose(); // cancelled while waiting
        Assert.Equal(1, next.Position);
        q.MaxConcurrent = 2;
        await next.WaitAsync(CancellationToken.None);
        Assert.Equal(2, q.Running);
        running.Dispose();
        next.Dispose();
    }

    [Fact]
    public async Task Waiting_can_be_cancelled()
    {
        var q = new InferenceQueue(1);
        q.Enter("a", 8, 2);
        using var waiter = q.Enter("b", 8, 2);
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter.WaitAsync(cts.Token));
    }
}

public class ContextWindowTests
{
    private static ChatMessage M(ChatRole r, int chars) => new(r, new string('x', chars), DateTimeOffset.UnixEpoch);

    [Fact]
    public void Everything_fits_when_short()
    {
        var sys = M(ChatRole.System, 100);
        var history = new[] { M(ChatRole.User, 50), M(ChatRole.Assistant, 50), M(ChatRole.User, 50) };
        var fit = ContextWindow.Fit(sys, history, 4096, 512);
        Assert.Equal(4, fit.Count);
        Assert.Same(sys, fit[0]);
    }

    [Fact]
    public void Oldest_messages_are_dropped_first_and_the_newest_is_always_kept()
    {
        var sys = M(ChatRole.System, 300);
        var history = new List<ChatMessage>();
        for (var i = 0; i < 50; i++) history.Add(M(i % 2 == 0 ? ChatRole.User : ChatRole.Assistant, 600));
        history.Add(M(ChatRole.User, 900));
        var fit = ContextWindow.Fit(sys, history, 2048, 512);
        Assert.True(fit.Count < history.Count + 1);
        Assert.Same(history[^1], fit[^1]);
        Assert.Same(sys, fit[0]);
        Assert.NotEqual(ChatRole.Assistant, fit[1].Role);
        var tokens = fit.Sum(m => ContextWindow.EstimateTokens(m.Content));
        Assert.True(tokens + 512 <= 2048 + ContextWindow.EstimateTokens(history[^1].Content), $"estimated {tokens}");
    }

    [Fact]
    public void Titles_come_from_the_first_line()
    {
        Assert.Equal("New chat", Conversation.TitleFrom("   "));
        Assert.Equal("What is a GGUF file?", Conversation.TitleFrom("What is a GGUF file?\nmore"));
        Assert.Equal(Conversation.MaxTitleLength, Conversation.TitleFrom(new string('a', 200)).Length);
    }
}

public class RuntimeContextTests
{
    [Fact]
    public void Context_carries_the_hosts_real_date_time_and_zone()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Arabic Standard Time"); // Baghdad, UTC+3
        var clock = new FakeClock(new DateTimeOffset(2031, 7, 15, 21, 30, 0, TimeSpan.Zero), zone);
        var text = RuntimeContextBuilder.Build(clock, "Lab Server");
        Assert.Contains("Current date: 2031-07-16 (Wednesday)", text); // 21:30 UTC is already the 16th in Baghdad
        Assert.Contains("Current local time: 00:30", text);
        Assert.Contains("UTC+03:00", text);
        Assert.Contains("Asia/Baghdad", text);
        Assert.Contains("Lab Server", text);
    }

    [Fact]
    public void Context_is_computed_per_request_not_cached()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var first = RuntimeContextBuilder.Build(clock, "S");
        clock.Advance(TimeSpan.FromDays(400));
        var second = RuntimeContextBuilder.Build(clock, "S");
        Assert.Contains("2026-12-01", first);
        Assert.Contains("2028-01-05", second);
    }

    [Fact]
    public void Context_never_leaks_machine_identifiers()
    {
        var text = RuntimeContextBuilder.SystemMessage(new FakeClock(DateTimeOffset.UtcNow), new ServerSettings { ServerName = "Classroom" });
        Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Classroom", text);
    }
}

public class RecommendationTests
{
    private static readonly IReadOnlyList<ModelDefinition> Catalog = TestCatalog.Real().Models;

    private static HardwareProfile Machine(double ramGb, bool avx2 = true, params GpuInfo[] gpus) =>
        new("Windows", "X64", "Test CPU", 8, (long)(ramGb * (1L << 30)), (long)(ramGb * 0.6 * (1L << 30)), 100L << 30, true, avx2, false, gpus);

    [Fact]
    public void Low_end_laptop_gets_the_fast_model()
    {
        var r = ModelRecommender.Recommend(Machine(8), Catalog);
        Assert.Equal("fast", r.RecommendedModelId);
        Assert.Equal(HardwareClass.Low, r.Class);
        Assert.Equal(Suitability.TooLarge, r.Models.Single(m => m.ModelId == "best").Suitability);
    }

    [Fact]
    public void Sixteen_gigabytes_without_gpu_gets_balanced()
    {
        var r = ModelRecommender.Recommend(Machine(16), Catalog);
        Assert.Equal("balanced", r.RecommendedModelId);
        Assert.Equal(HardwareClass.Medium, r.Class);
    }

    [Fact]
    public void Eight_gigabyte_gpu_gets_best_quality()
    {
        var r = ModelRecommender.Recommend(Machine(16, true, new GpuInfo("NVIDIA GeForce RTX 4060", GpuVendor.Nvidia, 8L << 30, false)), Catalog);
        Assert.Equal("best", r.RecommendedModelId);
        Assert.Equal(HardwareClass.High, r.Class);
        Assert.All(r.Models, m => Assert.True(m.RunsOnGpu));
    }

    [Fact]
    public void Integrated_graphics_are_ignored()
    {
        var r = ModelRecommender.Recommend(Machine(8, true, new GpuInfo("Intel(R) UHD Graphics", GpuVendor.Intel, 2L << 30, true)), Catalog);
        Assert.All(r.Models, m => Assert.False(m.RunsOnGpu));
        Assert.Equal("fast", r.RecommendedModelId);
    }

    [Fact]
    public void Coding_models_are_never_the_general_recommendation()
    {
        // 32 GB and a 12 GB card fit every model; the general pick must still be a chat model
        var r = ModelRecommender.Recommend(Machine(32, true, new GpuInfo("NVIDIA GeForce RTX 4070", GpuVendor.Nvidia, 12L << 30, false)), Catalog);
        Assert.Equal("best", r.RecommendedModelId);
    }

    [Fact]
    public void Use_cases_pick_installed_and_downloadable_models()
    {
        var hw = Machine(16);
        var fits = ModelRecommender.Recommend(hw, Catalog).Models;
        var all = Catalog.Select(m => m.Id).ToHashSet();
        var recs = UseCaseRecommender.Recommend(Catalog, fits, new HashSet<string> { "fast" }, all);
        var chat = recs.Single(r => r.UseCase == ModelUses.Chat);
        Assert.Equal("fast", chat.Installed!.ModelId);
        Assert.Equal("balanced", chat.Download!.ModelId); // the largest Good chat model on 16 GB without a GPU
        Assert.True(chat.DownloadIsUpgrade);
        var coding = recs.Single(r => r.UseCase == ModelUses.Coding);
        Assert.Null(coding.Installed);
        Assert.True(Catalog.Single(m => m.Id == coding.Download!.ModelId).Serves(ModelUses.Coding));
        var fast = recs.Single(r => r.UseCase == ModelUses.Fast);
        Assert.Equal("fast", fast.Installed!.ModelId);
        Assert.Null(fast.Download); // the installed one is already the quickest good fit
    }

    [Fact]
    public void Use_cases_never_offer_models_that_are_too_large()
    {
        var fits = ModelRecommender.Recommend(Machine(8), Catalog).Models;
        var recs = UseCaseRecommender.Recommend(Catalog, fits, new HashSet<string>(), Catalog.Select(m => m.Id).ToHashSet());
        Assert.All(recs.Where(r => r.Download is not null), r => Assert.NotEqual(Suitability.TooLarge, r.Download!.Suitability));
        Assert.DoesNotContain(recs, r => r.Download?.ModelId is "best" or "coder");
    }

    [Fact]
    public void Fits_carry_numbers_for_localized_explanations()
    {
        var r = ModelRecommender.Recommend(Machine(16, true, new GpuInfo("NVIDIA GeForce RTX 4060", GpuVendor.Nvidia, 8L << 30, false)), Catalog);
        var best = r.Models.Single(m => m.ModelId == "best");
        Assert.Equal("gpu", best.Basis);
        Assert.Equal(8L << 30, best.AvailableBytes);
        Assert.True(best.NeededBytes > 0 && best.NeededBytes < best.AvailableBytes);
    }

    [Fact]
    public void Tiny_machine_is_unsupported()
    {
        var r = ModelRecommender.Recommend(Machine(2), Catalog);
        Assert.Null(r.RecommendedModelId);
        Assert.Equal(HardwareClass.Unsupported, r.Class);
    }

    [Fact]
    public void Cpu_without_avx2_is_only_possible()
    {
        var r = ModelRecommender.Recommend(Machine(32, avx2: false), Catalog);
        Assert.DoesNotContain(r.Models, m => m.Suitability == Suitability.Good);
        Assert.Equal(HardwareClass.Low, r.Class);
    }

    [Theory]
    [InlineData("Intel(R) UHD Graphics 770", true)]
    [InlineData("Intel(R) Iris(R) Xe Graphics", true)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", false)]
    [InlineData("AMD Radeon(TM) Graphics", true)]
    [InlineData("AMD Radeon RX 7800 XT", false)]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU", false)]
    [InlineData("Microsoft Basic Display Adapter", true)]
    public void Integrated_adapter_names(string name, bool integrated) => Assert.Equal(integrated, HardwareProfile.IsIntegratedName(name));
}

public static class TestCatalog
{
    public static string RepoCatalogPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BACKEND", "catalog", "models.json"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "BACKEND", "catalog", "models.json");
    }

    public static JsonModelCatalog Real() => new(RepoCatalogPath());
}

public class CatalogAndSettingsTests
{
    [Fact]
    public void The_shipped_catalog_is_valid_and_has_three_tiers_and_an_engine()
    {
        var c = TestCatalog.Real();
        var core = c.Models.Take(3).ToList();
        Assert.Equal(new[] { "fast", "balanced", "best" }, core.Select(m => m.Id));
        Assert.Equal(new[] { ModelTier.Fast, ModelTier.Balanced, ModelTier.BestQuality }, core.Select(m => m.Tier));
        Assert.True(core.Zip(core.Skip(1)).All(p => p.First.SizeBytes < p.Second.SizeBytes));
        Assert.All(c.Models, m => Assert.Matches("^[0-9a-f]{64}$", m.Sha256));
        Assert.All(c.Models, m => Assert.StartsWith("https://huggingface.co/", m.DownloadUrl));
        // every model is described in English and Arabic, with at least one use case and a provider
        Assert.All(c.Models, m =>
        {
            Assert.NotEmpty(m.Details.Provider);
            Assert.NotEmpty(m.Details.Uses);
            Assert.NotEmpty(m.Details.Text["en"].Strengths);
            Assert.NotEmpty(m.Details.Text["en"].Limitations);
            Assert.False(string.IsNullOrWhiteSpace(m.Details.Text["ar"].Description));
            Assert.NotEmpty(m.Details.Text["ar"].Strengths);
        });
        Assert.Contains(c.Models, m => m.Serves(ModelUses.Coding));
        Assert.NotNull(c.UpdatedAt);
        var engine = c.EngineFor("win-x64");
        Assert.NotNull(engine);
        Assert.StartsWith("https://github.com/ggml-org/llama.cpp/releases/download/", engine.DownloadUrl);
    }

    private const string Valid = """{"models":[{"id":"x","tier":"fast","displayName":"X","description":"d","fileName":"x.gguf","downloadUrl":"https://example.org/x.gguf","sha256":"%SHA%","sizeBytes":10,"minRamGb":1,"recommendedRamGb":2,"contextLength":4096,"family":"f","parameters":"1B","quantization":"Q4","license":"MIT"}]}""";

    [Theory]
    [InlineData("\"sha256\":\"%SHA%\"", "\"sha256\":\"abc\"")]
    [InlineData("https://example.org/x.gguf", "http://example.org/x.gguf")]
    [InlineData("\"fileName\":\"x.gguf\"", "\"fileName\":\"..\\\\evil.gguf\"")]
    [InlineData("\"fileName\":\"x.gguf\"", "\"fileName\":\"x.exe\"")]
    [InlineData("\"recommendedRamGb\":2", "\"recommendedRamGb\":0")]
    public void Invalid_catalog_entries_are_refused(string find, string replace)
    {
        var json = Valid.Replace(find, replace).Replace("%SHA%", new string('a', 64));
        Assert.Throws<DomainException>(() => JsonModelCatalog.FromJson(json));
    }

    [Fact]
    public void A_valid_minimal_catalog_loads()
    {
        var c = JsonModelCatalog.FromJson(Valid.Replace("%SHA%", new string('A', 64)));
        Assert.Equal(new string('a', 64), c.Find("X")!.Sha256);
    }

    [Theory]
    [InlineData(0, 8, 8192, 1024)]
    [InlineData(9, 8, 8192, 1024)]
    [InlineData(1, 0, 8192, 1024)]
    [InlineData(1, 8, 512, 128)]
    [InlineData(1, 8, 8192, 8000)]
    public void Invalid_settings_are_rejected(int concurrency, int queue, int context, int reply)
    {
        var s = new ServerSettings { MaxConcurrentRequests = concurrency, MaxQueuedRequests = queue, ContextTokens = context, MaxReplyTokens = reply };
        Assert.Throws<DomainException>(() => s.Validated());
    }

    [Fact]
    public void Default_settings_are_valid_and_names_are_trimmed()
    {
        var s = (new ServerSettings { ServerName = "  Lab PC  ", SystemPrompt = "  " }).Validated();
        Assert.Equal("Lab PC", s.ServerName);
        Assert.Equal(ServerSettings.DefaultSystemPrompt, s.SystemPrompt);
        Assert.Throws<DomainException>(() => (new ServerSettings { ServerName = "" }).Validated());
    }
}
