using System.Security.Cryptography;
using System.Text;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Application.Services;
using QRCoder;

namespace LocalAiServer.Infrastructure.Security;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    /// <summary>Read every time (not cached): if the host changes its time zone, the next request sees the new one.</summary>
    public TimeZoneInfo LocalZone
    {
        get
        {
            TimeZoneInfo.ClearCachedData();
            return TimeZoneInfo.Local;
        }
    }
}

/// <summary>
/// Secrets come from the OS cryptographic generator. Device tokens look like <c>lai_&lt;43 chars&gt;</c> (256 bits of entropy); only their
/// SHA-256 is stored. Hash comparisons are constant-time.
/// </summary>
public sealed class TokenService : ITokenService
{
    public string NewDeviceToken() => DeviceService.TokenPrefix + NewSecret(32);

    public string NewSecret(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    public string NewManualCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    public string NewId(string prefix) => prefix + "_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    public string Hash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public bool HashEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public sealed class QrCodeRenderer : IQrCodeRenderer
{
    public string Svg(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(data).GetGraphic(8);
    }

    public byte[] Png(string text, int pixelsPerModule)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(pixelsPerModule);
    }
}

/// <summary>
/// The host dashboard key: random, created once, stored in <c>admin.key</c> inside the user's own profile folder. The Local Hub app opens the
/// dashboard with it; a web page on the internet cannot read it, which is what blocks drive-by requests to the admin API.
/// </summary>
public sealed class AdminKeyStore(DataPaths paths)
{
    private string? _key;

    public string Key => _key ??= LoadOrCreate();

    private string LoadOrCreate()
    {
        try
        {
            if (File.Exists(paths.AdminKey))
            {
                var existing = File.ReadAllText(paths.AdminKey).Trim();
                if (existing.Length >= 32) return existing;
            }
        }
        catch (IOException) { }
        var key = "adm_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        Directory.CreateDirectory(paths.Root);
        File.WriteAllText(paths.AdminKey, key);
        return key;
    }

    public bool Matches(string? candidate) =>
        candidate is { Length: > 0 } && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(candidate), Encoding.UTF8.GetBytes(Key));
}
