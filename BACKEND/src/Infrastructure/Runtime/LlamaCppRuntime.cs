using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Catalog;
using LocalAiServer.Domain.Hardware;
using LocalAiServer.Infrastructure.Hardware;
using Microsoft.Extensions.Logging;

namespace LocalAiServer.Infrastructure.Runtime;

/// <summary>
/// <see cref="ILocalInferenceRuntime"/> #1: an embedded llama.cpp server (ADR-001). The application owns the process end to end:
/// <list type="bullet">
/// <item><b>Isolation:</b> <c>llama-server</c> binds <c>127.0.0.1</c> on a random free port and requires a fresh random API key each run, so
/// neither the LAN nor other local programs can use it; LAN clients only reach it through the authenticated server API.</item>
/// <item><b>Placement:</b> <c>--list-devices</c> is read per load; the discrete GPU with the most free memory is used when the whole model
/// fits, otherwise the CPU. Integrated graphics are never chosen.</item>
/// <item><b>Safety:</b> a model is not loaded when free RAM cannot hold it (LOW_MEMORY) instead of freezing the computer.</item>
/// <item><b>Lifetime:</b> the process sits in a kill-on-close job object; an unexpected exit raises <see cref="Crashed"/>.</item>
/// <item><b>Warm-up:</b> after loading, one tiny generation runs so one-time GPU shader compilation is not paid by the first user.</item>
/// </list>
/// </summary>
public sealed partial class LlamaCppRuntime : ILocalInferenceRuntime
{
    private readonly EngineInstaller _installer;
    private readonly ILogger<LlamaCppRuntime> _log;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Queue<string> _engineLog = new();
    private Process? _process;
    private string _apiKey = "";
    private int _port;
    private string? _loadedModel;
    private bool _stopping;
    private RuntimeState _state;
    private string? _lastError;
    private int _restarts;
    private long? _lastLoadMs;
    private (bool Gpu, string? Device, string? Name) _accelerator;

    public LlamaCppRuntime(EngineInstaller installer, ILogger<LlamaCppRuntime> log)
    {
        _installer = installer;
        _log = log;
        // the engine is always on 127.0.0.1: never route these calls through a system or environment proxy (found by the offline E2E run)
        _http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };
        _state = installer.IsInstalled ? RuntimeState.Stopped : RuntimeState.NotInstalled;
    }

    public event Action<string>? Crashed;

    /// <summary>Free physical RAM now; replaceable in tests.</summary>
    public Func<long> AvailableRam { get; set; } = () => NativeMemory.Read().Available;

    public RuntimeStatus Status
    {
        get
        {
            var p = _process;
            long? mem = null;
            int? pid = null;
            try
            {
                if (p is { HasExited: false })
                {
                    p.Refresh();
                    mem = p.WorkingSet64;
                    pid = p.Id;
                }
            }
            catch (InvalidOperationException) { }
            var state = _state is RuntimeState.NotInstalled && _installer.IsInstalled ? RuntimeState.Stopped : _state;
            return new RuntimeStatus(state, "llama.cpp", _installer.Engine?.Version, _installer.IsInstalled, state == RuntimeState.Ready ? _loadedModel : null,
                state == RuntimeState.Ready ? (_accelerator.Gpu ? "GPU" : "CPU") : null, state == RuntimeState.Ready ? _accelerator.Name : null, _lastError,
                _restarts, _lastLoadMs, pid, mem, pid is null ? null : _port);
        }
    }

    public async Task EnsureEngineAsync(IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (_installer.IsInstalled) return;
        var before = _state;
        _state = RuntimeState.Starting;
        try
        {
            await _installer.EnsureAsync(progress, ct);
            _state = before == RuntimeState.Ready ? RuntimeState.Ready : RuntimeState.Stopped;
            _lastError = null;
        }
        catch (RuntimeException e)
        {
            _state = RuntimeState.Error;
            _lastError = e.Code;
            throw;
        }
    }

    public async Task LoadAsync(ModelDefinition model, string modelPath, RuntimeLoadOptions options, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!File.Exists(modelPath)) throw Fail(RuntimeErrors.ModelNotInstalled);
            if (!_installer.IsInstalled) await EnsureEngineAsync(null, ct);
            var wasCrash = _state == RuntimeState.Error && _lastError == RuntimeErrors.Crashed;
            await StopProcessAsync();
            _state = RuntimeState.Starting;
            _lastError = null;

            _accelerator = options.ForceCpu ? (false, null, null) : await ChooseAcceleratorAsync(model, ct);
            var need = _accelerator.Gpu ? GpuHostRamBytes : model.CpuRamNeededBytes;
            if (AvailableRam() < need)
            {
                _log.LogWarning("Not loading {Model}: {Free} bytes free, {Need} needed", model.Id, AvailableRam(), need);
                throw Fail(RuntimeErrors.LowMemory);
            }

            _port = FreeLoopbackPort();
            _apiKey = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
            var sw = Stopwatch.StartNew();
            var exe = _installer.Executable(_installer.Engine!);
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
            };
            foreach (var a in Arguments(model, modelPath, options)) psi.ArgumentList.Add(a);
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (_, e) => Keep(e.Data);
            p.ErrorDataReceived += (_, e) => Keep(e.Data);
            try
            {
                if (!p.Start()) throw Fail(RuntimeErrors.StartFailed);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                p.Dispose();
                await _installer.ForgetIfDamagedAsync(ct);
                throw Fail(RuntimeErrors.StartFailed);
            }
            KillOnCloseJob.Assign(p);
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _process = p;
            _loadedModel = model.Id;
            _stopping = false;
            p.Exited += (_, _) => OnExited(p, model.Id);
            _log.LogInformation("Engine started (pid {Pid}) for {Model} on {Device}, loopback port {Port}", p.Id, model.Id,
                _accelerator.Gpu ? _accelerator.Name : "CPU", _port);

            if (!await WaitHealthyAsync(p, TimeSpan.FromMinutes(3), ct))
            {
                DumpLog();
                await StopProcessAsync();
                await _installer.ForgetIfDamagedAsync(ct);
                throw Fail(RuntimeErrors.StartFailed);
            }
            await WarmUpAsync(model.Id, ct);
            _lastLoadMs = sw.ElapsedMilliseconds;
            if (wasCrash) _restarts++;
            _state = RuntimeState.Ready;
        }
        catch (OperationCanceledException)
        {
            await StopProcessAsync();
            _state = RuntimeState.Stopped;
            throw;
        }
        finally { _gate.Release(); }
    }

    public async Task UnloadAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await StopProcessAsync();
            _state = _installer.IsInstalled ? RuntimeState.Stopped : RuntimeState.NotInstalled;
            _lastError = null;
        }
        finally { _gate.Release(); }
    }

    public async IAsyncEnumerable<InferenceChunk> StreamChatAsync(InferenceRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        if (_state != RuntimeState.Ready || _process is not { HasExited: false })
            throw new RuntimeException(RuntimeErrors.NotLoaded, FriendlyErrors.For(RuntimeErrors.NotLoaded));
        var body = new JsonObject
        {
            ["model"] = _loadedModel,
            ["messages"] = new JsonArray(request.Messages.Select(m => (JsonNode)new JsonObject { ["role"] = m.Role, ["content"] = m.Content }).ToArray()),
            ["stream"] = true,
            ["max_tokens"] = request.MaxTokens,
            ["stream_options"] = new JsonObject { ["include_usage"] = true },
        };
        if (request.Temperature is { } t) body["temperature"] = t;
        if (request.TopP is { } tp) body["top_p"] = tp;
        if (request.Stop is { Count: > 0 } stop) body["stop"] = new JsonArray(stop.Select(s => (JsonNode)s).ToArray());

        using var msg = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_port}/v1/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        HttpResponseMessage res;
        try { res = await _http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException e)
        {
            _log.LogError("Engine request failed: {Message}", e.Message);
            throw new RuntimeException(_process is { HasExited: true } ? RuntimeErrors.Crashed : RuntimeErrors.InferenceFailed, FriendlyErrors.For(RuntimeErrors.InferenceFailed));
        }
        using (res)
        {
            if (!res.IsSuccessStatusCode)
            {
                var text = await res.Content.ReadAsStringAsync(ct);
                _log.LogError("Engine answered HTTP {Status}: {Body}", (int)res.StatusCode, text.Length > 300 ? text[..300] : text);
                throw new RuntimeException(RuntimeErrors.InferenceFailed, FriendlyErrors.For(RuntimeErrors.InferenceFailed));
            }
            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string finish = "stop";
            int? prompt = null, completion = null;
            double? tps = null;
            while (true)
            {
                string? line;
                try { line = await reader.ReadLineAsync(ct); }
                catch (IOException) when (!ct.IsCancellationRequested)
                {
                    throw new RuntimeException(_process is { HasExited: true } ? RuntimeErrors.Crashed : RuntimeErrors.InferenceFailed,
                        FriendlyErrors.For(RuntimeErrors.InferenceFailed));
                }
                if (line is null) break;
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var data = line[5..].Trim();
                if (data == "[DONE]") break;
                var parsed = SseChunk.Parse(data);
                if (parsed.Error is not null)
                {
                    _log.LogError("Engine stream error: {Error}", parsed.Error);
                    throw new RuntimeException(RuntimeErrors.InferenceFailed, FriendlyErrors.For(RuntimeErrors.InferenceFailed));
                }
                if (parsed.Content is { Length: > 0 } content) yield return new TextChunk(content);
                if (parsed.FinishReason is { } f) finish = f;
                prompt = parsed.PromptTokens ?? prompt;
                completion = parsed.CompletionTokens ?? completion;
                tps = parsed.TokensPerSecond ?? tps;
            }
            yield return new CompletionChunk(finish, prompt, completion, tps is { } v ? Math.Round(v, 2) : null);
        }
    }

    // ---- process management ------------------------------------------------------------------------------------------------

    /// <summary>Host RAM the engine needs when the weights live on the GPU.</summary>
    public const long GpuHostRamBytes = 768L << 20;

    public IReadOnlyList<string> Arguments(ModelDefinition model, string modelPath, RuntimeLoadOptions options)
    {
        var parallel = Math.Max(1, options.Parallel);
        var ctx = Math.Min(options.ContextTokensPerSlot, model.ContextLength) * parallel;
        var inv = CultureInfo.InvariantCulture;
        var a = new List<string>
        {
            "-m", modelPath, "--alias", model.Id,
            "--host", "127.0.0.1", "--port", _port.ToString(inv),
            "--api-key", _apiKey,
            "-c", ctx.ToString(inv), "--parallel", parallel.ToString(inv),
            "--no-webui", "--jinja", "--reasoning", "off",
        };
        if (_accelerator is { Gpu: true, Device: { } dev }) a.AddRange(new[] { "--device", dev, "-ngl", "999" });
        else a.AddRange(new[] { "--device", "none", "-ngl", "0" });
        return a;
    }

    public sealed record EngineDevice(string Id, string Name, long TotalMiB, long FreeMiB);

    [GeneratedRegex(@"^\s*(Vulkan\d+):\s*(.+?)\s*\((\d+) MiB,\s*(\d+) MiB free\)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex DeviceLine();

    /// <summary>Parses <c>llama-server --list-devices</c> lines such as <c>Vulkan0: NVIDIA GeForce RTX 4060 Laptop GPU (8188 MiB, 7300 MiB free)</c>.</summary>
    public static IReadOnlyList<EngineDevice> ParseDevices(string output) =>
        output.Split('\n').Select(l => DeviceLine().Match(l.TrimEnd('\r'))).Where(m => m.Success)
            .Select(m => new EngineDevice(m.Groups[1].Value, m.Groups[2].Value, long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
                long.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture))).ToList();

    /// <summary>The discrete device with the most free memory, if the whole model fits in it; otherwise the CPU.</summary>
    public static (bool Gpu, string? Device, string? Name) Choose(IReadOnlyList<EngineDevice> devices, ModelDefinition model)
    {
        var best = devices.Where(d => !HardwareProfile.IsIntegratedName(d.Name)).OrderByDescending(d => d.FreeMiB).FirstOrDefault();
        return best is not null && best.FreeMiB * (1L << 20) >= model.VramNeededBytes ? (true, best.Id, best.Name) : (false, null, null);
    }

    private async Task<(bool, string?, string?)> ChooseAcceleratorAsync(ModelDefinition model, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(_installer.Executable(_installer.Engine!))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            psi.ArgumentList.Add("--list-devices");
            using var p = Process.Start(psi);
            if (p is null) return (false, null, null);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            var outTask = p.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = p.StandardError.ReadToEndAsync(cts.Token);
            await p.WaitForExitAsync(cts.Token);
            var devices = ParseDevices(await outTask + "\n" + await errTask);
            _log.LogInformation("Engine devices: {Devices}", string.Join("; ", devices.Select(d => $"{d.Id} {d.Name} {d.FreeMiB}/{d.TotalMiB} MiB")));
            return Choose(devices, model);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException
                                   || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return (false, null, null);
        }
    }

    private async Task<bool> WaitHealthyAsync(Process p, TimeSpan limit, CancellationToken ct)
    {
        var until = DateTimeOffset.UtcNow + limit;
        while (DateTimeOffset.UtcNow < until)
        {
            ct.ThrowIfCancellationRequested();
            if (p.HasExited) return false;
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(2));
                using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_port}/health");
                using var res = await _http.SendAsync(req, cts.Token);
                if (res.IsSuccessStatusCode) return true;
            }
            catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { }
            await Task.Delay(250, ct);
        }
        return false;
    }

    /// <summary>One tiny generation so the first real question does not pay one-time GPU shader compilation.</summary>
    private async Task WarmUpAsync(string modelId, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = modelId, ["max_tokens"] = 1,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "Hello" }),
        };
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(3));
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_port}/v1/chat/completions")
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            using var res = await _http.SendAsync(req, cts.Token);
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { }
    }

    private void OnExited(Process p, string modelId)
    {
        if (_stopping || !ReferenceEquals(p, _process)) return;
        int? code = null;
        try { code = p.ExitCode; } catch (InvalidOperationException) { }
        _log.LogError("Engine process exited unexpectedly (code {Code}) while serving {Model}", code, modelId);
        DumpLog();
        _state = RuntimeState.Error;
        _lastError = RuntimeErrors.Crashed;
        Crashed?.Invoke(modelId);
    }

    private async Task StopProcessAsync()
    {
        var p = _process;
        _process = null;
        _loadedModel = null;
        if (p is null) return;
        _stopping = true;
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await p.WaitForExitAsync(cts.Token);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException) { }
        finally
        {
            p.Dispose();
            _log.LogInformation("Engine stopped");
        }
    }

    private RuntimeException Fail(string code)
    {
        _state = code == RuntimeErrors.NoModel ? RuntimeState.Stopped : RuntimeState.Error;
        _lastError = code;
        return new RuntimeException(code, FriendlyErrors.For(code));
    }

    private void Keep(string? line)
    {
        if (line is null) return;
        lock (_engineLog)
        {
            _engineLog.Enqueue(line.Length > 300 ? line[..300] : line);
            while (_engineLog.Count > 200) _engineLog.Dequeue();
        }
    }

    /// <summary>The engine's last lines go to <c>logs\engine.log</c> after a failure (API key redacted).</summary>
    private void DumpLog()
    {
        try
        {
            string[] lines;
            lock (_engineLog) lines = _engineLog.ToArray();
            var dir = Path.Combine(Path.GetDirectoryName(_installer.EngineDir(_installer.Engine!))!, "..", "logs");
            Directory.CreateDirectory(dir);
            File.WriteAllLines(Path.Combine(dir, "engine.log"), lines.Select(l => _apiKey.Length > 0 ? l.Replace(_apiKey, "***", StringComparison.Ordinal) : l));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static int FreeLoopbackPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; }
        finally { l.Stop(); }
    }

    public async ValueTask DisposeAsync()
    {
        await StopProcessAsync();
        _http.Dispose();
    }
}

/// <summary>One parsed server-sent-events chunk of an OpenAI-style streaming response (llama.cpp adds <c>timings</c>).</summary>
public sealed record SseChunk(string? Content, string? FinishReason, int? PromptTokens, int? CompletionTokens, double? TokensPerSecond, string? Error)
{
    public static SseChunk Parse(string json)
    {
        JsonNode? o;
        try { o = JsonNode.Parse(json); }
        catch (JsonException) { return new SseChunk(null, null, null, null, null, null); }
        if (o?["error"] is { } err) return new SseChunk(null, null, null, null, null, err.ToJsonString());
        var choice = o?["choices"] is JsonArray { Count: > 0 } arr ? arr[0] : null;
        var content = choice?["delta"]?["content"] is JsonValue cv && cv.TryGetValue<string>(out var s) ? s : null;
        var finish = choice?["finish_reason"] is JsonValue fv && fv.TryGetValue<string>(out var f) ? f : null;
        var usage = o?["usage"];
        int? pt = usage?["prompt_tokens"] is JsonValue p && p.TryGetValue<int>(out var pi) ? pi : null;
        int? ctk = usage?["completion_tokens"] is JsonValue c && c.TryGetValue<int>(out var ci) ? ci : null;
        double? tps = o?["timings"]?["predicted_per_second"] is JsonValue t && t.TryGetValue<double>(out var td) ? td : null;
        return new SseChunk(content, finish, pt, ctk, tps, null);
    }
}
