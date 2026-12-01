using System.Globalization;
using System.Runtime.InteropServices;
using LocalAiServer.Application.Abstractions;

namespace LocalAiServer.Application.Services;

/// <summary>
/// Builds the "runtime context" block every model request receives, from the host's real clock at the moment of the request.
/// <para>Why: a model has no clock. Without this it answers date questions from its training data (a past year), which is the exact bug
/// this project must not repeat. The values are computed per request, never cached, never pinned.</para>
/// <para>Privacy: only the server's display name, the platform family and the time zone are shared, never the machine's user name, IP
/// addresses or hardware identifiers.</para>
/// </summary>
public static class RuntimeContextBuilder
{
    public static string Build(IClock clock, string serverName)
    {
        var zone = clock.LocalZone;
        var local = TimeZoneInfo.ConvertTime(clock.UtcNow, zone);
        var offset = zone.GetUtcOffset(clock.UtcNow);
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var inv = CultureInfo.InvariantCulture;
        return string.Join('\n',
            "Runtime context (authoritative; never guess the date or time from training data):",
            $"- Current date: {local.ToString("yyyy-MM-dd", inv)} ({local.ToString("dddd", inv)})",
            $"- Current local time: {local.ToString("HH:mm", inv)}",
            $"- Timezone: {ZoneName(zone)} (UTC{sign}{offset.Duration():hh\\:mm})",
            $"- Host: {serverName}, a private AI server on the user's local network ({Platform()})");
    }

    /// <summary>The system message sent with a chat: the host's instructions followed by the runtime context.</summary>
    public static string SystemMessage(IClock clock, ServerSettings settings) =>
        settings.SystemPrompt.Trim() + "\n\n" + Build(clock, settings.ServerName);

    private static string ZoneName(TimeZoneInfo zone) =>
        zone.Id == TimeZoneInfo.Utc.Id ? "UTC" : (zone.HasIanaId || !TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? zone.Id : iana);

    public static string Platform() =>
        OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : RuntimeInformation.OSDescription;
}
