namespace LocalAiServer.Application;

/// <summary>An expected failure with a stable code (see <see cref="FriendlyErrors"/>). The API maps codes to HTTP statuses.</summary>
public sealed class AppException(string code, string? message = null) : Exception(message ?? FriendlyErrors.For(code))
{
    public string Code { get; } = code;
}
