using System.Globalization;
using LocalAiServer.Application.Abstractions;
using Microsoft.Data.Sqlite;

namespace LocalAiServer.Infrastructure.Persistence;

/// <summary>
/// SQLite access (ADR-008): one file, no server, ideal for a desktop-hosted service. WAL mode lets the dashboard read while a chat writes.
/// Schema changes are numbered migrations applied in order at start and recorded in <c>schema_version</c>.
/// </summary>
public sealed class SqliteDatabase : IDatabaseHealth
{
    private readonly string _connectionString;

    public SqliteDatabase(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = true }
            .ToString();
    }

    public async Task<SqliteConnection> OpenAsync(CancellationToken ct = default)
    {
        var c = new SqliteConnection(_connectionString);
        await c.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        await cmd.ExecuteNonQueryAsync(ct);
        return c;
    }

    private static readonly string[] Migrations =
    {
        // 1: initial schema
        """
        CREATE TABLE devices (
            id TEXT PRIMARY KEY,
            display_name TEXT NOT NULL,
            platform TEXT NOT NULL,
            token_hash TEXT NOT NULL UNIQUE,
            status TEXT NOT NULL,
            created_at TEXT NOT NULL,
            last_seen_at TEXT,
            revoked_at TEXT,
            last_address TEXT
        );
        CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE conversations (
            id TEXT PRIMARY KEY,
            device_id TEXT NOT NULL,
            title TEXT NOT NULL,
            model_id TEXT,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX ix_conversations_device ON conversations(device_id, updated_at DESC);
        CREATE TABLE messages (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            conversation_id TEXT NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
            role TEXT NOT NULL,
            content TEXT NOT NULL,
            status TEXT NOT NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX ix_messages_conversation ON messages(conversation_id, id);
        CREATE TABLE audit_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            at TEXT NOT NULL,
            type TEXT NOT NULL,
            actor TEXT NOT NULL,
            detail TEXT NOT NULL
        );
        CREATE TABLE usage_records (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            request_id TEXT NOT NULL,
            device_id TEXT NOT NULL,
            model_id TEXT NOT NULL,
            source TEXT NOT NULL,
            started_at TEXT NOT NULL,
            queued_ms INTEGER NOT NULL,
            load_ms INTEGER,
            first_token_ms INTEGER,
            total_ms INTEGER NOT NULL,
            prompt_tokens INTEGER,
            completion_tokens INTEGER,
            tokens_per_second REAL,
            status TEXT NOT NULL
        );
        CREATE INDEX ix_usage_started ON usage_records(started_at);
        CREATE TABLE model_installs (
            model_id TEXT PRIMARY KEY,
            file_name TEXT NOT NULL,
            sha256 TEXT NOT NULL,
            size_bytes INTEGER NOT NULL,
            installed_at TEXT NOT NULL,
            verified_at TEXT
        );
        CREATE TABLE server_state (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        """,
    };

    public async Task MigrateAsync(CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using (var wal = c.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode = WAL; CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL);";
            await wal.ExecuteNonQueryAsync(ct);
        }
        long current;
        await using (var v = c.CreateCommand())
        {
            v.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_version";
            current = (long)(await v.ExecuteScalarAsync(ct) ?? 0L);
        }
        for (var i = (int)current; i < Migrations.Length; i++)
        {
            await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);
            await using (var m = c.CreateCommand())
            {
                m.Transaction = tx;
                m.CommandText = Migrations[i];
                await m.ExecuteNonQueryAsync(ct);
            }
            await using (var r = c.CreateCommand())
            {
                r.Transaction = tx;
                r.CommandText = "INSERT INTO schema_version(version) VALUES ($v)";
                r.Parameters.AddWithValue("$v", i + 1);
                await r.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
    }

    public async Task<bool> PingAsync(CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) == 1;
    }

    public async Task SetStateAsync(string key, string value, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO server_state(key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static string Iso(DateTimeOffset d) => d.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    internal static object IsoOrNull(DateTimeOffset? d) => d is { } v ? Iso(v) : DBNull.Value;

    internal static DateTimeOffset ParseIso(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    internal static DateTimeOffset? ParseIsoOrNull(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : ParseIso(r.GetString(i));
}
