using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;

namespace LocalAiServer.Infrastructure.Models;

/// <summary>
/// Downloads one pinned file: streamed into <c>dest.partial</c> while hashing, resumed with an HTTP Range request after an interruption,
/// accepted only when the byte size and SHA-256 both match. A mismatching file is deleted, never kept "almost right".
/// Stateless and safe to share between concurrent downloads.
/// <para>(Concept adapted from the reference project's verified-download routine; rewritten for this project.)</para>
/// </summary>
public sealed class VerifiedDownloader(HttpClient http)
{
    public const long DiskHeadroomBytes = 512L << 20;

    public async Task DownloadAsync(string url, string sha256, long size, string dest, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var part = dest + ".partial";
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > size)
        {
            File.Delete(part);
            have = 0;
        }
        if (FreeBytes(dest) is { } free && free < size - have + DiskHeadroomBytes) throw new AppException(FriendlyErrors.NotEnoughDisk);

        var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            if (have > 0) await HashExistingAsync(part, hash, ct);
            if (have < size)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
                HttpResponseMessage res;
                try { res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); }
                catch (HttpRequestException) { throw new AppException(FriendlyErrors.DownloadFailed); }
                using (res)
                {
                    if (!res.IsSuccessStatusCode) throw new AppException(FriendlyErrors.DownloadFailed, $"The download server answered HTTP {(int)res.StatusCode}.");
                    if (have > 0 && res.StatusCode != HttpStatusCode.PartialContent)
                    {
                        // the server ignored the range: start over instead of appending a second copy
                        hash.Dispose();
                        hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        File.Delete(part);
                        have = 0;
                    }
                    await CopyAsync(res, part, have, size, hash, progress, ct);
                }
            }
            var length = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (length != size)
                throw new AppException(FriendlyErrors.DownloadFailed, $"The download ended early ({length} of {size} bytes). Try again to resume.");
            var actual = Convert.ToHexStringLower(hash.GetHashAndReset());
            if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(part);
                throw new AppException(FriendlyErrors.ChecksumMismatch);
            }
            File.Move(part, dest, overwrite: true);
        }
        finally { hash.Dispose(); }
    }

    private static async Task HashExistingAsync(string part, IncrementalHash hash, CancellationToken ct)
    {
        await using var existing = File.OpenRead(part);
        var buf = new byte[1 << 20];
        int n;
        while ((n = await existing.ReadAsync(buf, ct)) > 0) hash.AppendData(buf, 0, n);
    }

    private static async Task CopyAsync(HttpResponseMessage res, string part, long have, long size, IncrementalHash hash,
        IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        await using var body = await res.Content.ReadAsStreamAsync(ct);
        await using var file = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20, useAsync: true);
        var buf = new byte[1 << 20];
        var done = have;
        progress?.Report(new DownloadProgress(done, size));
        try
        {
            int n;
            while ((n = await body.ReadAsync(buf, ct)) > 0)
            {
                if (done + n > size)
                {
                    file.Close();
                    File.Delete(part);
                    throw new AppException(FriendlyErrors.ChecksumMismatch, "The download is larger than the pinned file.");
                }
                await file.WriteAsync(buf.AsMemory(0, n), ct);
                hash.AppendData(buf, 0, n);
                done += n;
                progress?.Report(new DownloadProgress(done, size));
            }
        }
        catch (Exception e) when ((e is IOException or HttpRequestException) && !ct.IsCancellationRequested)
        {
            throw new AppException(FriendlyErrors.DownloadFailed, "The connection dropped during the download. Try again to resume.");
        }
    }

    public static long? FreeBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return root is null ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    public static async Task<string> HashFileAsync(string path, CancellationToken ct)
    {
        await using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct));
    }
}
