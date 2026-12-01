using System.Globalization;
using System.Text.Json;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Audit;
using LocalAiServer.Domain.Chat;
using LocalAiServer.Domain.Devices;
using LocalAiServer.Domain.Usage;
using Microsoft.Data.Sqlite;
using static LocalAiServer.Infrastructure.Persistence.SqliteDatabase;

namespace LocalAiServer.Infrastructure.Persistence;

public sealed class SqliteDeviceRegistry(SqliteDatabase db) : IDeviceRegistry
{
    private const string Columns = "id, display_name, platform, token_hash, status, created_at, last_seen_at, revoked_at, last_address";

    public async Task AddAsync(Device d, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"INSERT INTO devices({Columns}) VALUES ($id, $name, $platform, $hash, $status, $created, $seen, $revoked, $addr)";
        Bind(cmd, d);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task UpdateAsync(Device d, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            UPDATE devices SET display_name = $name, platform = $platform, token_hash = $hash, status = $status, created_at = $created,
                last_seen_at = $seen, revoked_at = $revoked, last_address = $addr WHERE id = $id
            """;
        Bind(cmd, d);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static void Bind(SqliteCommand cmd, Device d)
    {
        cmd.Parameters.AddWithValue("$id", d.Id);
        cmd.Parameters.AddWithValue("$name", d.DisplayName);
        cmd.Parameters.AddWithValue("$platform", d.Platform);
        cmd.Parameters.AddWithValue("$hash", d.TokenHash);
        cmd.Parameters.AddWithValue("$status", d.Status.ToString().ToLowerInvariant());
        cmd.Parameters.AddWithValue("$created", Iso(d.CreatedAt));
        cmd.Parameters.AddWithValue("$seen", IsoOrNull(d.LastSeenAt));
        cmd.Parameters.AddWithValue("$revoked", IsoOrNull(d.RevokedAt));
        cmd.Parameters.AddWithValue("$addr", (object?)d.LastAddress ?? DBNull.Value);
    }

    public Task<Device?> FindByIdAsync(string id, CancellationToken ct) => FindAsync("id = $v", id, ct);

    public Task<Device?> FindByTokenHashAsync(string tokenHash, CancellationToken ct) => FindAsync("token_hash = $v", tokenHash, ct);

    private async Task<Device?> FindAsync(string where, string value, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM devices WHERE {where}";
        cmd.Parameters.AddWithValue("$v", value);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    public async Task<IReadOnlyList<Device>> ListAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM devices ORDER BY status, COALESCE(last_seen_at, created_at) DESC";
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<Device>();
        while (await r.ReadAsync(ct)) list.Add(Read(r));
        return list;
    }

    private static Device Read(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
        r.GetString(4) == "revoked" ? DeviceStatus.Revoked : DeviceStatus.Active, ParseIso(r.GetString(5)), ParseIsoOrNull(r, 6),
        ParseIsoOrNull(r, 7), r.IsDBNull(8) ? null : r.GetString(8));
}

public sealed class SqliteConversationRepository(SqliteDatabase db) : IConversationRepository
{
    public async Task AddAsync(Conversation x, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO conversations(id, device_id, title, model_id, created_at, updated_at) VALUES ($id, $dev, $title, $model, $created, $updated)";
        cmd.Parameters.AddWithValue("$id", x.Id);
        cmd.Parameters.AddWithValue("$dev", x.DeviceId);
        cmd.Parameters.AddWithValue("$title", x.Title);
        cmd.Parameters.AddWithValue("$model", (object?)x.ModelId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created", Iso(x.CreatedAt));
        cmd.Parameters.AddWithValue("$updated", Iso(x.UpdatedAt));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task UpdateAsync(Conversation x, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE conversations SET title = $title, model_id = $model, updated_at = $updated WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", x.Id);
        cmd.Parameters.AddWithValue("$title", x.Title);
        cmd.Parameters.AddWithValue("$model", (object?)x.ModelId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$updated", Iso(x.UpdatedAt));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<Conversation?> FindAsync(string id, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, device_id, title, model_id, created_at, updated_at FROM conversations WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    public async Task<IReadOnlyList<Conversation>> ListByDeviceAsync(string deviceId, int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, device_id, title, model_id, created_at, updated_at FROM conversations WHERE device_id = $dev ORDER BY updated_at DESC LIMIT $limit";
        cmd.Parameters.AddWithValue("$dev", deviceId);
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<Conversation>();
        while (await r.ReadAsync(ct)) list.Add(Read(r));
        return list;
    }

    private static Conversation Read(SqliteDataReader r) =>
        new(r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), ParseIso(r.GetString(4)), ParseIso(r.GetString(5)));

    public async Task AddMessageAsync(string conversationId, ChatMessage m, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO messages(conversation_id, role, content, status, created_at) VALUES ($conv, $role, $content, $status, $at)";
        cmd.Parameters.AddWithValue("$conv", conversationId);
        cmd.Parameters.AddWithValue("$role", m.Role.ToString().ToLowerInvariant());
        cmd.Parameters.AddWithValue("$content", m.Content);
        cmd.Parameters.AddWithValue("$status", m.Status);
        cmd.Parameters.AddWithValue("$at", Iso(m.CreatedAt));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<ChatMessage>> GetMessagesAsync(string conversationId, int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        // newest N, returned oldest-first
        cmd.CommandText = """
            SELECT role, content, created_at, status FROM (
                SELECT id, role, content, created_at, status FROM messages WHERE conversation_id = $conv ORDER BY id DESC LIMIT $limit
            ) ORDER BY id
            """;
        cmd.Parameters.AddWithValue("$conv", conversationId);
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ChatMessage>();
        while (await r.ReadAsync(ct))
        {
            var role = r.GetString(0) switch { "assistant" => ChatRole.Assistant, "system" => ChatRole.System, _ => ChatRole.User };
            list.Add(new ChatMessage(role, r.GetString(1), ParseIso(r.GetString(2)), r.GetString(3)));
        }
        return list;
    }

    public async Task ClearMessagesAsync(string conversationId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM messages WHERE conversation_id = $conv";
        cmd.Parameters.AddWithValue("$conv", conversationId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteAsync(string conversationId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM conversations WHERE id = $conv";
        cmd.Parameters.AddWithValue("$conv", conversationId);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}

public sealed class SqliteAuditLog(SqliteDatabase db, IClock clock) : IAuditLog
{
    public async Task WriteAsync(string type, string actor, string detail, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO audit_events(at, type, actor, detail) VALUES ($at, $type, $actor, $detail)";
        cmd.Parameters.AddWithValue("$at", Iso(clock.UtcNow));
        cmd.Parameters.AddWithValue("$type", type);
        cmd.Parameters.AddWithValue("$actor", Truncate(actor, 80));
        cmd.Parameters.AddWithValue("$detail", Truncate(detail, 500));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<AuditEvent>> ListAsync(int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, at, type, actor, detail FROM audit_events ORDER BY id DESC LIMIT $limit";
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AuditEvent>();
        while (await r.ReadAsync(ct)) list.Add(new AuditEvent(r.GetInt64(0), ParseIso(r.GetString(1)), r.GetString(2), r.GetString(3), r.GetString(4)));
        return list;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}

public sealed class SqliteUsageRepository(SqliteDatabase db) : IUsageRepository
{
    public async Task AddAsync(UsageRecord u, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO usage_records(request_id, device_id, model_id, source, started_at, queued_ms, load_ms, first_token_ms, total_ms,
                prompt_tokens, completion_tokens, tokens_per_second, status)
            VALUES ($req, $dev, $model, $src, $at, $q, $load, $first, $total, $pt, $ctk, $tps, $status)
            """;
        cmd.Parameters.AddWithValue("$req", u.RequestId);
        cmd.Parameters.AddWithValue("$dev", u.DeviceId);
        cmd.Parameters.AddWithValue("$model", u.ModelId);
        cmd.Parameters.AddWithValue("$src", u.Source);
        cmd.Parameters.AddWithValue("$at", Iso(u.StartedAt));
        cmd.Parameters.AddWithValue("$q", u.QueuedMs);
        cmd.Parameters.AddWithValue("$load", (object?)u.LoadMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$first", (object?)u.FirstTokenMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$total", u.TotalMs);
        cmd.Parameters.AddWithValue("$pt", (object?)u.PromptTokens ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ctk", (object?)u.CompletionTokens ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$tps", (object?)u.TokensPerSecond ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$status", u.Status);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<UsageRecord>> RecentAsync(int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT request_id, device_id, model_id, source, started_at, queued_ms, load_ms, first_token_ms, total_ms, prompt_tokens,
                completion_tokens, tokens_per_second, status FROM usage_records ORDER BY id DESC LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<UsageRecord>();
        while (await r.ReadAsync(ct))
            list.Add(new UsageRecord(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), ParseIso(r.GetString(4)), r.GetInt64(5),
                r.IsDBNull(6) ? null : r.GetInt64(6), r.IsDBNull(7) ? null : r.GetInt64(7), r.GetInt64(8), r.IsDBNull(9) ? null : r.GetInt32(9),
                r.IsDBNull(10) ? null : r.GetInt32(10), r.IsDBNull(11) ? null : r.GetDouble(11), r.GetString(12)));
        return list;
    }

    public async Task<UsageSummary> SummarizeAsync(DateTimeOffset since, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var at = Iso(since);
        int requests, errors, cancelled;
        long pt, ctk;
        double? first, total, tps, queued;
        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                SELECT COUNT(*), SUM(status = 'error'), SUM(status = 'cancelled'), COALESCE(SUM(prompt_tokens), 0), COALESCE(SUM(completion_tokens), 0),
                    AVG(CASE WHEN status = 'ok' THEN first_token_ms END), AVG(CASE WHEN status = 'ok' THEN total_ms END),
                    AVG(CASE WHEN status = 'ok' THEN tokens_per_second END), AVG(queued_ms)
                FROM usage_records WHERE started_at >= $since
                """;
            cmd.Parameters.AddWithValue("$since", at);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            requests = r.GetInt32(0);
            errors = r.IsDBNull(1) ? 0 : r.GetInt32(1);
            cancelled = r.IsDBNull(2) ? 0 : r.GetInt32(2);
            pt = r.GetInt64(3);
            ctk = r.GetInt64(4);
            first = r.IsDBNull(5) ? null : Math.Round(r.GetDouble(5), 1);
            total = r.IsDBNull(6) ? null : Math.Round(r.GetDouble(6), 1);
            tps = r.IsDBNull(7) ? null : Math.Round(r.GetDouble(7), 1);
            queued = r.IsDBNull(8) ? null : Math.Round(r.GetDouble(8), 1);
        }

        double? p95 = null;
        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT total_ms FROM usage_records WHERE started_at >= $since AND status = 'ok' ORDER BY total_ms";
            cmd.Parameters.AddWithValue("$since", at);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var all = new List<long>();
            while (await r.ReadAsync(ct)) all.Add(r.GetInt64(0));
            if (all.Count > 0) p95 = all[Math.Min(all.Count - 1, (int)Math.Ceiling(all.Count * 0.95) - 1)];
        }

        async Task<IReadOnlyList<UsageBreakdown>> By(string column)
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = $"""
                SELECT {column}, COUNT(*), COALESCE(SUM(completion_tokens), 0), AVG(CASE WHEN status = 'ok' THEN total_ms END)
                FROM usage_records WHERE started_at >= $since GROUP BY {column} ORDER BY COUNT(*) DESC LIMIT 20
                """;
            cmd.Parameters.AddWithValue("$since", at);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var list = new List<UsageBreakdown>();
            while (await r.ReadAsync(ct))
                list.Add(new UsageBreakdown(r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.IsDBNull(3) ? null : Math.Round(r.GetDouble(3), 1)));
            return list;
        }

        var hourly = new List<UsageBucket>();
        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                SELECT substr(started_at, 1, 13), COUNT(*), COALESCE(SUM(completion_tokens), 0) FROM usage_records
                WHERE started_at >= $since GROUP BY substr(started_at, 1, 13) ORDER BY 1
                """;
            cmd.Parameters.AddWithValue("$since", at);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                hourly.Add(new UsageBucket(DateTimeOffset.ParseExact(r.GetString(0), "yyyy-MM-ddTHH", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
                    r.GetInt32(1), r.GetInt64(2)));
        }
        return new UsageSummary(requests, errors, cancelled, pt, ctk, first, total, tps, queued, p95, await By("model_id"), await By("device_id"), hourly);
    }
}

/// <summary>Settings stored as one JSON document per key (forward compatible: unknown keys are ignored, missing ones use defaults).</summary>
public sealed class SqliteSettingsStore(SqliteDatabase db) : ISettingsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ServerSettings> GetAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = 'server'";
        var value = await cmd.ExecuteScalarAsync(ct) as string;
        if (value is null) return new ServerSettings();
        try { return JsonSerializer.Deserialize<ServerSettings>(value, Json) ?? new ServerSettings(); }
        catch (JsonException) { return new ServerSettings(); }
    }

    public async Task SaveAsync(ServerSettings settings, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO settings(key, value) VALUES ('server', $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$v", JsonSerializer.Serialize(settings, Json));
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
