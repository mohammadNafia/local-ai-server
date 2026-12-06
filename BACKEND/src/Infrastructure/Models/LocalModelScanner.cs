using System.Net.Http.Json;
using System.Text.Json;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Catalog;

namespace LocalAiServer.Infrastructure.Models;

/// <summary>
/// Finds models already on this computer without scanning the whole disk:
/// <list type="bullet">
/// <item><b>Ollama</b>: its local API (<c>127.0.0.1:11434/api/tags</c>, to know whether it runs) and its model folder (<c>OLLAMA_MODELS</c> or
/// <c>%USERPROFILE%\.ollama\models</c>): each manifest names the GGUF blob, whose file name is its SHA-256.</item>
/// <item><b>LM Studio</b>: its local API (<c>127.0.0.1:1234</c>) and its model folders (<c>%USERPROFILE%\.lmstudio\models</c>,
/// <c>%USERPROFILE%\.cache\lm-studio\models</c>).</item>
/// <item>Folders the host chose in the dashboard.</item>
/// </list>
/// Folder walks are bounded (depth and entry count), skip links, and only report <c>.gguf</c> files. Nothing found is ever modified.
/// </summary>
public sealed class LocalModelScanner(HttpClient http, DataPaths paths) : ILocalModelScanner
{
    private const int MaxDepth = 5;
    private const int MaxEntries = 5000;
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(2);

    public async Task<LocalScanResult> ScanAsync(IReadOnlyList<string> extraFolders, IReadOnlyList<ModelDefinition> registered, CancellationToken ct)
    {
        var sources = new List<LocalSource>();
        var models = new List<LocalModel>();
        var byPath = registered.Where(m => m.LocalPath is not null)
            .GroupBy(m => Path.GetFullPath(m.LocalPath!), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        string? Registered(string? path) => path is not null && byPath.TryGetValue(Path.GetFullPath(path), out var id) ? id : null;

        await ScanOllamaAsync(sources, models, Registered, ct);
        await ScanLmStudioAsync(sources, models, Registered, ct);
        foreach (var folder in extraFolders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var found = new List<LocalModel>();
            var error = WalkGguf(folder, "folder", found, Registered);
            sources.Add(new LocalSource("folder:" + folder, "folder", folder, error is null, false, found.Count, error));
            models.AddRange(found.Where(f => models.All(m => !SamePath(m.Path, f.Path))));
        }
        return new LocalScanResult(DateTimeOffset.UtcNow, sources, models);
    }

    // ---- Ollama -----------------------------------------------------------------------------------------------------------------
    private async Task ScanOllamaAsync(List<LocalSource> sources, List<LocalModel> models, Func<string?, string?> registered, CancellationToken ct)
    {
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var apiDetails = new Dictionary<string, (string? Family, string? Params, string? Quant)>(StringComparer.OrdinalIgnoreCase);
        var isRunning = false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ApiTimeout);
            var tags = await http.GetFromJsonAsync<JsonElement>("http://127.0.0.1:11434/api/tags", cts.Token);
            isRunning = true;
            foreach (var m in tags.GetProperty("models").EnumerateArray())
            {
                var name = m.GetProperty("name").GetString() ?? "";
                running.Add(name);
                if (m.TryGetProperty("details", out var d))
                    apiDetails[name] = (Str(d, "family"), Str(d, "parameter_size"), Str(d, "quantization_level"));
            }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (ct.IsCancellationRequested) throw;
        }

        var root = Environment.GetEnvironmentVariable("OLLAMA_MODELS") is { Length: > 0 } env
            ? env
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama", "models");
        var manifests = Path.Combine(root, "manifests");
        var installed = Directory.Exists(manifests);
        var count = 0;
        string? error = null;
        if (installed)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(manifests, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true }).Take(500))
                {
                    var name = OllamaName(Path.GetRelativePath(manifests, file));
                    if (name is null) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(file));
                        var layer = doc.RootElement.GetProperty("layers").EnumerateArray()
                            .FirstOrDefault(l => l.GetProperty("mediaType").GetString() == "application/vnd.ollama.image.model");
                        if (layer.ValueKind != JsonValueKind.Object) continue;
                        var digest = layer.GetProperty("digest").GetString() ?? "";
                        var blob = Path.Combine(root, "blobs", digest.Replace(':', '-'));
                        var exists = File.Exists(blob);
                        apiDetails.TryGetValue(name, out var det);
                        models.Add(new LocalModel("ollama:" + name, name, "ollama", exists ? blob : null,
                            exists ? new FileInfo(blob).Length : layer.GetProperty("size").GetInt64(), det.Family, det.Params, det.Quant,
                            running.Contains(name), exists, digest.StartsWith("sha256:") ? digest[7..] : null, registered(exists ? blob : null)));
                        count++;
                    }
                    catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException or InvalidOperationException) { }
                }
            }
            catch (UnauthorizedAccessException) { error = "PERMISSION_DENIED"; }
            catch (IOException) { error = "UNREADABLE"; }
        }
        sources.Add(new LocalSource("ollama", "ollama", installed ? root : null, installed || isRunning, isRunning, count, error));
    }

    /// <summary>"registry.ollama.ai/library/qwen3/0.6b" → "qwen3:0.6b"; other namespaces keep their prefix ("user/model:tag").</summary>
    public static string? OllamaName(string relative)
    {
        var parts = relative.Replace('\\', '/').Split('/');
        if (parts.Length < 4) return null;
        var tag = parts[^1];
        var model = parts[^2];
        var ns = parts[^3];
        var host = parts[0];
        var prefix = host == "registry.ollama.ai" ? (ns == "library" ? "" : ns + "/") : $"{host}/{ns}/";
        return $"{prefix}{model}:{tag}";
    }

    // ---- LM Studio --------------------------------------------------------------------------------------------------------------
    private async Task ScanLmStudioAsync(List<LocalSource> sources, List<LocalModel> models, Func<string?, string?> registered, CancellationToken ct)
    {
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var isRunning = false;
        foreach (var url in new[] { "http://127.0.0.1:1234/api/v0/models", "http://127.0.0.1:1234/v1/models" })
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(ApiTimeout);
                var list = await http.GetFromJsonAsync<JsonElement>(url, cts.Token);
                isRunning = true;
                foreach (var m in list.GetProperty("data").EnumerateArray())
                    if (Str(m, "id") is { } id) listed.Add(id);
                break;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
                if (ct.IsCancellationRequested) throw;
            }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new[] { Path.Combine(home, ".lmstudio", "models"), Path.Combine(home, ".cache", "lm-studio", "models") }.Where(Directory.Exists).ToList();
        var found = new List<LocalModel>();
        string? error = null;
        foreach (var d in dirs) error ??= WalkGguf(d, "lmstudio", found, registered);
        // LM Studio lists models as "publisher/model" (folder names): mark them ready when it runs and lists them
        found = found.Select(f => f with { ReadyInRuntime = isRunning && listed.Any(id => f.Key.Contains(id.Split('/').Last(), StringComparison.OrdinalIgnoreCase)) }).ToList();
        models.AddRange(found);
        sources.Add(new LocalSource("lmstudio", "lmstudio", dirs.FirstOrDefault(), dirs.Count > 0 || isRunning, isRunning, found.Count, error));
    }

    // ---- folders ----------------------------------------------------------------------------------------------------------------
    /// <summary>Adds every .gguf under <paramref name="root"/> (bounded walk). Returns an error code or null.</summary>
    private string? WalkGguf(string root, string runtime, List<LocalModel> found, Func<string?, string?> registered)
    {
        if (!Directory.Exists(root)) return "NOT_FOUND";
        var own = Path.GetFullPath(paths.Models);
        var stack = new Stack<(string Dir, int Depth)>();
        stack.Push((root, 0));
        var seen = 0;
        string? error = null;
        while (stack.Count > 0 && seen < MaxEntries)
        {
            var (dir, depth) = stack.Pop();
            if (Path.GetFullPath(dir).StartsWith(own, StringComparison.OrdinalIgnoreCase)) continue; // the server's own models are listed already
            try
            {
                foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    if (++seen > MaxEntries) break;
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    if (entry is DirectoryInfo sub)
                    {
                        if (depth < MaxDepth) stack.Push((sub.FullName, depth + 1));
                    }
                    else if (entry is FileInfo f && f.Extension.Equals(".gguf", StringComparison.OrdinalIgnoreCase)
                             && !f.Name.Contains("mmproj", StringComparison.OrdinalIgnoreCase) && !IsLaterSplitPart(f.Name))
                    {
                        found.Add(new LocalModel($"{runtime}:{f.FullName}", Path.GetFileNameWithoutExtension(f.Name), runtime, f.FullName, f.Length,
                            null, null, QuantFromName(f.Name), false, true, null, registered(f.FullName)));
                    }
                }
            }
            catch (UnauthorizedAccessException) { error ??= "PERMISSION_DENIED"; }
            catch (IOException) { error ??= "UNREADABLE"; }
        }
        return error;
    }

    private static bool IsLaterSplitPart(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"-0000[2-9]-of-\d{5}\.gguf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static string? QuantFromName(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(name, @"(I?Q\d(_[A-Z0-9]+)*|F16|BF16|F32)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Value.ToUpperInvariant() : null;
    }

    private static bool SamePath(string? a, string? b) => a is not null && b is not null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
