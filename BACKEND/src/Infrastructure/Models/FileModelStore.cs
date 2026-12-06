using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Catalog;
using LocalAiServer.Infrastructure.Persistence;

namespace LocalAiServer.Infrastructure.Models;

/// <summary>
/// Model files in <c>models\</c>. A model counts as installed only when the file has the exact pinned size AND a <c>.verified</c> marker
/// written after its SHA-256 matched. A file without the marker, or with the wrong size, is reported as corrupt (it needs a repair), so a
/// damaged or tampered model is never loaded. Install metadata is also recorded in the database (<c>model_installs</c>), never the file.
/// </summary>
public sealed class FileModelStore(DataPaths paths, VerifiedDownloader downloader, SqliteDatabase db) : IModelStore
{
    public string ModelsDirectory => paths.Models;

    public string PathFor(ModelDefinition model) => model.LocalPath ?? Path.Combine(paths.Models, model.FileName);

    private string Marker(ModelDefinition model) => PathFor(model) + ".verified";

    private string Partial(ModelDefinition model) => PathFor(model) + ".partial";

    public ModelFileState GetState(ModelDefinition model)
    {
        var file = PathFor(model);
        if (model.IsExternal)
        {
            if (!File.Exists(file)) return ModelFileState.NotInstalled;
            return new FileInfo(file).Length == model.SizeBytes ? ModelFileState.Installed : ModelFileState.Corrupt;
        }
        if (File.Exists(file))
        {
            var sizeOk = new FileInfo(file).Length == model.SizeBytes;
            var marked = File.Exists(Marker(model)) && string.Equals(SafeRead(Marker(model)), model.Sha256, StringComparison.OrdinalIgnoreCase);
            return sizeOk && marked ? ModelFileState.Installed : ModelFileState.Corrupt;
        }
        return File.Exists(Partial(model)) ? ModelFileState.Partial : ModelFileState.NotInstalled;
    }

    public long PartialBytes(ModelDefinition model) => !model.IsExternal && File.Exists(Partial(model)) ? new FileInfo(Partial(model)).Length : 0;

    public async Task DownloadAsync(ModelDefinition model, IProgress<DownloadProgress> progress, CancellationToken ct)
    {
        if (model.IsExternal) throw new Application.AppException(Application.FriendlyErrors.LocalFileOnly);
        Directory.CreateDirectory(paths.Models);
        await downloader.DownloadAsync(model.DownloadUrl, model.Sha256, model.SizeBytes, PathFor(model), progress, ct);
        await File.WriteAllTextAsync(Marker(model), model.Sha256, CancellationToken.None);
        await RecordAsync(model, verified: true);
    }

    public async Task<bool> VerifyAsync(ModelDefinition model, CancellationToken ct)
    {
        var file = PathFor(model);
        if (!File.Exists(file)) return false;
        if (model.IsExternal)
            return new FileInfo(file).Length == model.SizeBytes
                   && (model.Sha256.Length == 0 || string.Equals(await VerifiedDownloader.HashFileAsync(file, ct), model.Sha256, StringComparison.OrdinalIgnoreCase));
        var ok = new FileInfo(file).Length == model.SizeBytes
                 && string.Equals(await VerifiedDownloader.HashFileAsync(file, ct), model.Sha256, StringComparison.OrdinalIgnoreCase);
        if (ok)
        {
            await File.WriteAllTextAsync(Marker(model), model.Sha256, CancellationToken.None);
            await RecordAsync(model, verified: true);
        }
        else if (File.Exists(Marker(model))) File.Delete(Marker(model));
        return ok;
    }

    public void Delete(ModelDefinition model)
    {
        if (model.IsExternal)
        {
            // the host's own file: forget it, never delete it
            _ = ForgetAsync(model);
            return;
        }
        foreach (var f in new[] { Marker(model), PathFor(model), Partial(model) })
            if (File.Exists(f)) File.Delete(f);
        _ = ForgetAsync(model);
    }

    public void DiscardPartial(ModelDefinition model)
    {
        if (model.IsExternal) return;
        try { if (File.Exists(Partial(model))) File.Delete(Partial(model)); }
        catch (IOException) { }
    }

    public long? FreeDiskBytes() => VerifiedDownloader.FreeBytes(paths.Models);

    private static string? SafeRead(string path)
    {
        try { return File.ReadAllText(path).Trim(); }
        catch (IOException) { return null; }
    }

    private async Task RecordAsync(ModelDefinition model, bool verified)
    {
        await using var c = await db.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO model_installs(model_id, file_name, sha256, size_bytes, installed_at, verified_at) VALUES ($id, $file, $sha, $size, $now, $ver)
            ON CONFLICT(model_id) DO UPDATE SET file_name = excluded.file_name, sha256 = excluded.sha256, size_bytes = excluded.size_bytes,
                verified_at = excluded.verified_at
            """;
        var now = SqliteDatabase.Iso(DateTimeOffset.UtcNow);
        cmd.Parameters.AddWithValue("$id", model.Id);
        cmd.Parameters.AddWithValue("$file", model.FileName);
        cmd.Parameters.AddWithValue("$sha", model.Sha256);
        cmd.Parameters.AddWithValue("$size", model.SizeBytes);
        cmd.Parameters.AddWithValue("$now", now);
        cmd.Parameters.AddWithValue("$ver", verified ? now : DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task ForgetAsync(ModelDefinition model)
    {
        await using var c = await db.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM model_installs WHERE model_id = $id";
        cmd.Parameters.AddWithValue("$id", model.Id);
        await cmd.ExecuteNonQueryAsync();
    }
}
