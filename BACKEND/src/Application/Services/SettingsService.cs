using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Audit;

namespace LocalAiServer.Application.Services;

/// <summary>Settings with an in-memory copy (read on every request) and change notification for components that react (queue, discovery).</summary>
public sealed class SettingsService(ISettingsStore store, IAuditLog audit)
{
    private ServerSettings? _current;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public event Action<ServerSettings, ServerSettings>? Changed;

    public async Task<ServerSettings> GetAsync(CancellationToken ct = default)
    {
        if (_current is { } c) return c;
        await _gate.WaitAsync(ct);
        try { return _current ??= (await store.GetAsync(ct)).Validated(); }
        finally { _gate.Release(); }
    }

    public async Task<ServerSettings> UpdateAsync(Func<ServerSettings, ServerSettings> change, string actor, CancellationToken ct = default)
    {
        var before = await GetAsync(ct);
        var after = change(before).Validated();
        await _gate.WaitAsync(ct);
        try
        {
            await store.SaveAsync(after, ct);
            _current = after;
        }
        finally { _gate.Release(); }
        var changed = Describe(before, after);
        if (changed.Length > 0) await audit.WriteAsync(AuditEventTypes.SettingsChanged, actor, changed, ct);
        Changed?.Invoke(before, after);
        return after;
    }

    private static string Describe(ServerSettings a, ServerSettings b)
    {
        var names = new List<string>();
        foreach (var p in typeof(ServerSettings).GetProperties())
        {
            var (x, y) = (p.GetValue(a), p.GetValue(b));
            var same = x is System.Collections.IEnumerable ex && y is System.Collections.IEnumerable ey && x is not string
                ? ex.Cast<object>().SequenceEqual(ey.Cast<object>())
                : Equals(x, y);
            if (!same) names.Add(p.Name);
        }
        return string.Join(", ", names);
    }
}
