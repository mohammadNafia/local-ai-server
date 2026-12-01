namespace LocalAiServer.Domain;

/// <summary>A rule of the domain was broken. <see cref="Code"/> is a stable UPPER_SNAKE identifier clients can switch on.</summary>
public class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
