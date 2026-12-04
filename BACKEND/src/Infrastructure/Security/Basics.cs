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

    /// <summary>The pairing key a person types: 8 characters without look-alikes (no 0/O, 1/I/L), ≈ 8.5 × 10¹¹ combinations.</summary>
    public string NewManualCode() => RandomNumberGenerator.GetString(PairingKeyAlphabet, 8);

    public const string PairingKeyAlphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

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

/// <summary>
/// This computer's identity in the cloud: a random secret created once (<c>host.key</c>) and the public host id derived from it. The cloud
/// recomputes the id from the secret the computer presents, so nobody can attach as another computer, and no account is needed.
/// </summary>
public sealed class HostIdentity(DataPaths paths)
{
    private string? _secret;

    public string Secret => _secret ??= LoadOrCreate();
    public string HostId => IdFor(Secret);

    /// <summary>12 characters of base32 (a–z, 2–7) of SHA-256("lai-host-id:" + secret). The relay uses the same formula.</summary>
    public static string IdFor(string secret)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("lai-host-id:" + secret));
        const string alphabet = "abcdefghijklmnopqrstuvwxyz234567";
        var sb = new StringBuilder(12);
        for (var i = 0; i < 12; i++)
        {
            var bit = i * 5;
            var v = ((hash[bit / 8] << 8) | hash[bit / 8 + 1]) >> (11 - bit % 8) & 31;
            sb.Append(alphabet[v]);
        }
        return sb.ToString();
    }

    private string LoadOrCreate()
    {
        try
        {
            if (File.Exists(paths.HostKey))
            {
                var existing = File.ReadAllText(paths.HostKey).Trim();
                if (existing.Length >= 32) return existing;
            }
        }
        catch (IOException) { }
        var key = "hst_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        Directory.CreateDirectory(paths.Root);
        File.WriteAllText(paths.HostKey, key);
        return key;
    }
}
