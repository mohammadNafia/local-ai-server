using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Catalog;
using LocalAiServer.Infrastructure.Models;

namespace LocalAiServer.Infrastructure.Catalog;

/// <summary>
/// Live data from the public Hugging Face API (no account, no token): GGUF repository search, the files of one repository with their exact
/// sizes and SHA-256 (from the LFS metadata), and source checks for catalog models (is the pinned file still served, has the repository
/// published a different file under the same name since). Gated repositories are refused: downloading them needs a signed-in account.
/// </summary>
public sealed partial class HuggingFaceHub(HttpClient http) : IModelHub
{
    private const string Api = "https://huggingface.co/api/models";

    public async Task<IReadOnlyList<HubRepo>> SearchAsync(string query, int limit, CancellationToken ct)
    {
        var q = (query ?? "").Trim();
        var url = $"{Api}?filter=gguf&sort=downloads&direction=-1&limit={Math.Clamp(limit, 1, 50)}&full=false"
                  + (q.Length > 0 ? "&search=" + Uri.EscapeDataString(q[..Math.Min(q.Length, 80)]) : "");
        using var doc = await GetJsonAsync(url, ct);
        var list = new List<HubRepo>();
        foreach (var m in doc.RootElement.EnumerateArray())
        {
            var id = Str(m, "id") ?? Str(m, "modelId");
            if (id is null || (m.TryGetProperty("gated", out var g) && g.ValueKind != JsonValueKind.False)) continue;
            list.Add(new HubRepo(id, id.Split('/')[0], Long(m, "downloads"), Long(m, "likes"), Date(m, "lastModified") ?? Date(m, "createdAt"),
                License(m), Str(m, "pipeline_tag")));
        }
        return list;
    }

    public async Task<HubRepoFiles> FilesAsync(string repoId, CancellationToken ct)
    {
        if (!RepoId().IsMatch(repoId ?? "")) throw new AppException(FriendlyErrors.ValidationFailed, "Not a Hugging Face repository name.");
        using var doc = await GetJsonAsync($"{Api}/{repoId}?blobs=true", ct);
        var root = doc.RootElement;
        if (root.TryGetProperty("gated", out var gated) && gated.ValueKind != JsonValueKind.False) throw new AppException(FriendlyErrors.HubGated);
        var files = new List<HubFile>();
        foreach (var s in root.GetProperty("siblings").EnumerateArray())
        {
            var name = Str(s, "rfilename") ?? "";
            // single-file GGUF models only: no folders, no split parts, no vision projectors
            if (!name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || name.Contains('/') || SplitPart().IsMatch(name)
                || name.Contains("mmproj", StringComparison.OrdinalIgnoreCase)) continue;
            if (!s.TryGetProperty("lfs", out var lfs) || Str(lfs, "sha256") is not { Length: 64 } sha) continue;
            files.Add(new HubFile(name, Long(lfs, "size") is > 0 and var size ? size : Long(s, "size"), sha, LocalModelScanner.QuantFromName(name) ?? ""));
        }
        return new HubRepoFiles(repoId, Str(root, "sha") ?? "main", License(root), files.OrderBy(f => f.SizeBytes).ToList());
    }

    public async Task<SourceCheck> CheckAsync(ModelDefinition model, CancellationToken ct)
    {
        var m = PinnedUrl().Match(model.DownloadUrl);
        if (!m.Success) return new SourceCheck(model.Id, null, false, "NOT_HUGGINGFACE", null, null, null, false);
        var repo = m.Groups["repo"].Value;
        try
        {
            bool available;
            using (var head = new HttpRequestMessage(HttpMethod.Head, model.DownloadUrl))
            using (var res = await http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, ct))
                available = res.IsSuccessStatusCode;
            using var doc = await GetJsonAsync($"{Api}/{repo}?blobs=true", ct);
            var root = doc.RootElement;
            var latest = root.GetProperty("siblings").EnumerateArray().FirstOrDefault(s => Str(s, "rfilename") == model.FileName);
            var latestSha = latest.ValueKind == JsonValueKind.Object && latest.TryGetProperty("lfs", out var lfs) ? Str(lfs, "sha256") : null;
            var newer = latestSha is not null && !string.Equals(latestSha, model.Sha256, StringComparison.OrdinalIgnoreCase);
            return new SourceCheck(model.Id, repo, available, available ? null : "NOT_SERVED", Long(root, "downloads"), Long(root, "likes"),
                Date(root, "lastModified"), newer);
        }
        catch (AppException e) { return new SourceCheck(model.Id, repo, false, e.Code, null, null, null, false); }
        catch (HttpRequestException) { return new SourceCheck(model.Id, repo, false, FriendlyErrors.HubUnavailable, null, null, null, false); }
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        HttpResponseMessage res;
        try { res = await http.GetAsync(url, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new AppException(FriendlyErrors.HubUnavailable);
        }
        using (res)
        {
            if (res.StatusCode is HttpStatusCode.NotFound) throw new AppException(FriendlyErrors.NotFound);
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new AppException(FriendlyErrors.HubGated);
            if (!res.IsSuccessStatusCode) throw new AppException(FriendlyErrors.HubUnavailable);
            return await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        }
    }

    private static string? License(JsonElement m) =>
        m.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array
            ? tags.EnumerateArray().Select(t => t.GetString()).FirstOrDefault(t => t?.StartsWith("license:") == true)?[8..]
            : null;

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Long(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    private static DateTimeOffset? Date(JsonElement e, string name) =>
        Str(e, name) is { } s && DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,95}/[A-Za-z0-9][A-Za-z0-9._-]{0,95}$")]
    private static partial Regex RepoId();

    [GeneratedRegex(@"-\d{5}-of-\d{5}\.gguf$", RegexOptions.IgnoreCase)]
    private static partial Regex SplitPart();

    [GeneratedRegex(@"^https://huggingface\.co/(?<repo>[^/]+/[^/]+)/resolve/(?<rev>[^/]+)/")]
    private static partial Regex PinnedUrl();
}
