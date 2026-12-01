using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace LocalAiServer.Infrastructure.Logging;

/// <summary>
/// Structured logs as JSON lines in <c>logs\server-YYYYMMDD.log</c> (one object per line: time, level, category, message, properties).
/// A redaction pass removes anything shaped like a device token, admin key, pairing secret or bearer header, as a safety net: the code
/// never logs secrets on purpose.
/// </summary>
public sealed partial class JsonFileLoggerProvider : ILoggerProvider
{
    private readonly string _dir;
    private readonly BlockingCollection<string> _queue = new(10_000);
    private readonly Thread _writer;

    public JsonFileLoggerProvider(string directory)
    {
        _dir = directory;
        Directory.CreateDirectory(_dir);
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "log-writer" };
        _writer.Start();
    }

    public string CurrentFile => Path.Combine(_dir, $"server-{DateTime.Now:yyyyMMdd}.log");

    public ILogger CreateLogger(string categoryName) => new JsonFileLogger(categoryName, this);

    internal void Enqueue(string line) => _queue.TryAdd(line);

    private void WriteLoop()
    {
        foreach (var line in _queue.GetConsumingEnumerable())
        {
            try { File.AppendAllText(CurrentFile, line + Environment.NewLine); }
            catch (IOException) { }
        }
    }

    [GeneratedRegex(@"lai_[A-Za-z0-9_\-]{16,}|adm_[a-f0-9]{16,}|p1\.ps_[a-f0-9]+\.[A-Za-z0-9_\-]+|Bearer\s+\S+", RegexOptions.CultureInvariant)]
    private static partial Regex Secrets();

    public static string Redact(string s) => Secrets().Replace(s, "***");

    public void Dispose()
    {
        _queue.CompleteAdding();
        _writer.Join(TimeSpan.FromSeconds(2));
    }

    private sealed class JsonFileLogger(string category, JsonFileLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information
                                                    || (logLevel >= LogLevel.Warning && category.StartsWith("Microsoft", StringComparison.Ordinal));

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            if (category.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) && logLevel < LogLevel.Warning) return;
            var entry = new Dictionary<string, object?>
            {
                ["time"] = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
                ["level"] = logLevel.ToString(),
                ["category"] = category,
                ["message"] = Redact(formatter(state, exception)),
            };
            if (state is IReadOnlyList<KeyValuePair<string, object?>> props)
                foreach (var (k, v) in props)
                    if (k != "{OriginalFormat}") entry[k] = v is null ? null : Redact(Convert.ToString(v, CultureInfo.InvariantCulture) ?? "");
            if (exception is not null) entry["exception"] = Redact(exception.GetType().Name + ": " + exception.Message);
            owner.Enqueue(JsonSerializer.Serialize(entry));
        }
    }
}
