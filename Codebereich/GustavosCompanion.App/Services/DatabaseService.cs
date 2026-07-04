using Microsoft.Data.Sqlite;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace GustavosCompanion.App.Services;

/// SQLite-backed service that logs all chat sessions and messages per user (identified by HWID).
/// DB lives at %AppData%\GustavosCompanion\chatlog.db — zero config, no server required.
public sealed class DatabaseService : IDisposable
{
    private static readonly string DbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "chatlog.db");

    private readonly SqliteConnection _conn;
    private int  _sessionId;
    private int  _userId;
    private bool _disposed;

    // ─── Public state ───────────────────────────────────────────────────────────

    public string Hwid  { get; }
    public bool   Ready { get; private set; }

    // ─── Construction ───────────────────────────────────────────────────────────

    public DatabaseService()
    {
        Hwid = GetHwid();
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        _conn = new SqliteConnection($"Data Source={DbPath};Foreign Keys=True;");
    }

    public void Initialize(string modelName = "")
    {
        try
        {
            _conn.Open();
            // WAL mode: concurrent readers don't block writers, prevents lock contention
            Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;");
            CreateSchema();
            _userId    = UpsertUser(Hwid);
            _sessionId = StartSession(_userId, modelName);
            Ready      = true;
        }
        catch
        {
            // DB errors must never crash the main app
            Ready = false;
        }
    }

    // ─── Logging API ────────────────────────────────────────────────────────────

    public void LogMessage(string role, string content)
    {
        if (!Ready || string.IsNullOrWhiteSpace(content)) return;
        try
        {
            int est = TokenBudget.Count(content);
            using var cmd = _conn.CreateCommand();
            cmd.CommandText =
                "INSERT INTO messages (session_id, role, content, timestamp, tokens_est) " +
                "VALUES ($sid, $role, $content, $ts, $tok)";
            cmd.Parameters.AddWithValue("$sid",     _sessionId);
            cmd.Parameters.AddWithValue("$role",    role);
            cmd.Parameters.AddWithValue("$content", content);
            cmd.Parameters.AddWithValue("$ts",      DateTime.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$tok",     est);
            cmd.ExecuteNonQuery();

            UpdateUserLastSeen();
        }
        catch { /* silent — never disrupt chat */ }
    }

    public void EndSession()
    {
        if (!Ready) return;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText =
                "UPDATE sessions SET ended_at = $ts WHERE id = $id";
            cmd.Parameters.AddWithValue("$ts", DateTime.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$id", _sessionId);
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    // ─── Admin read API ─────────────────────────────────────────────────────────

    public record UserRecord(int Id, string Hwid, string FirstSeen, string LastSeen, int SessionCount, int MessageCount);
    public record MessageRecord(int Id, string Role, string Content, string Timestamp, int TokensEst);
    public record SessionRecord(int Id, string StartedAt, string? EndedAt, int MessageCount, string? ModelName = null);

    public List<UserRecord> GetAllUsers()
    {
        var result = new List<UserRecord>();
        if (!Ready) return result;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText =
                "SELECT u.id, u.hwid, u.first_seen, u.last_seen, " +
                "  (SELECT COUNT(*) FROM sessions   WHERE user_id   = u.id) AS sc, " +
                "  (SELECT COUNT(*) FROM messages m JOIN sessions s ON m.session_id = s.id WHERE s.user_id = u.id) AS mc " +
                "FROM users u ORDER BY u.last_seen DESC";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result.Add(new UserRecord(
                    reader.GetInt32(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3),
                    reader.GetInt32(4), reader.GetInt32(5)));
        }
        catch { }
        return result;
    }

    public List<MessageRecord> GetMessagesForUser(int userId, int limit = 200)
    {
        var result = new List<MessageRecord>();
        if (!Ready) return result;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText =
                "SELECT m.id, m.role, m.content, m.timestamp, m.tokens_est " +
                "FROM messages m " +
                "JOIN sessions s ON m.session_id = s.id " +
                "WHERE s.user_id = $uid " +
                "ORDER BY m.id DESC LIMIT $lim";
            cmd.Parameters.AddWithValue("$uid", userId);
            cmd.Parameters.AddWithValue("$lim", limit);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result.Add(new MessageRecord(
                    reader.GetInt32(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3),
                    reader.IsDBNull(4) ? 0 : reader.GetInt32(4)));
        }
        catch { }
        return result;
    }

    public List<SessionRecord> GetSessionsForUser(int userId)
    {
        var result = new List<SessionRecord>();
        if (!Ready) return result;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText =
                "SELECT s.id, s.started_at, s.ended_at, " +
                "  (SELECT COUNT(*) FROM messages WHERE session_id = s.id) AS mc, " +
                "  s.model_name " +
                "FROM sessions s WHERE s.user_id = $uid ORDER BY s.id DESC";
            cmd.Parameters.AddWithValue("$uid", userId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result.Add(new SessionRecord(
                    reader.GetInt32(0), reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetInt32(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4)));
        }
        catch { }
        return result;
    }

    public List<MessageRecord> GetMessagesForSession(int sessionId)
    {
        var result = new List<MessageRecord>();
        if (!Ready) return result;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText =
                "SELECT id, role, content, timestamp, tokens_est " +
                "FROM messages WHERE session_id = $sid ORDER BY id ASC";
            cmd.Parameters.AddWithValue("$sid", sessionId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result.Add(new MessageRecord(
                    reader.GetInt32(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3),
                    reader.IsDBNull(4) ? 0 : reader.GetInt32(4)));
        }
        catch { }
        return result;
    }

    public int GetTotalMessageCount()
    {
        if (!Ready) return 0;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM messages";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
        catch { return 0; }
    }

    public void DeleteUser(int userId)
    {
        if (!Ready) return;
        try
        {
            ExecParam("DELETE FROM messages WHERE session_id IN (SELECT id FROM sessions WHERE user_id = $id)", userId);
            ExecParam("DELETE FROM sessions WHERE user_id = $id", userId);
            ExecParam("DELETE FROM users WHERE id = $id", userId);
        }
        catch { }
    }

    private void ExecParam(string sql, int id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    // Returns sessions for the currently logged-in user (self-service, no admin needed)
    public List<SessionRecord> GetCurrentUserSessions() =>
        _userId > 0 ? GetSessionsForUser(_userId) : [];

    // Returns messages for the currently logged-in user's specific session (self-service)
    public List<MessageRecord> GetCurrentUserSession(int sessionId) =>
        GetMessagesForSession(sessionId);

    public string GetDbPath() => DbPath;

    // ─── Persistent memory (cross-session facts about the user) ─────────────────

    public record MemoryRecord(string Category, string Key, string Value, string UpdatedAt);

    public void UpsertMemory(string key, string value, string category = "fact")
    {
        if (!Ready || string.IsNullOrWhiteSpace(key)) return;
        try
        {
            var now = DateTime.UtcNow.ToString("O");
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO memories (user_id, category, key, value, created_at, updated_at)
                VALUES ($uid, $cat, $key, $val, $now, $now)
                ON CONFLICT(user_id, key) DO UPDATE SET value=$val, category=$cat, updated_at=$now";
            cmd.Parameters.AddWithValue("$uid", _userId);
            cmd.Parameters.AddWithValue("$cat", category);
            cmd.Parameters.AddWithValue("$key", key.Trim());
            cmd.Parameters.AddWithValue("$val", value.Trim());
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    public List<MemoryRecord> GetMemories()
    {
        var result = new List<MemoryRecord>();
        if (!Ready || _userId <= 0) return result;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText =
                "SELECT category, key, value, updated_at FROM memories WHERE user_id=$uid ORDER BY category, key";
            cmd.Parameters.AddWithValue("$uid", _userId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                result.Add(new MemoryRecord(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        }
        catch { }
        return result;
    }

    public void DeleteMemory(string key)
    {
        if (!Ready) return;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM memories WHERE user_id=$uid AND key=$key";
            cmd.Parameters.AddWithValue("$uid", _userId);
            cmd.Parameters.AddWithValue("$key", key);
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    // ─── Schema ─────────────────────────────────────────────────────────────────

    private void CreateSchema()
    {
        Exec(@"
            CREATE TABLE IF NOT EXISTS users (
                id          INTEGER PRIMARY KEY,
                hwid        TEXT UNIQUE NOT NULL,
                first_seen  TEXT NOT NULL,
                last_seen   TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS sessions (
                id          INTEGER PRIMARY KEY,
                user_id     INTEGER NOT NULL REFERENCES users(id),
                model_name  TEXT,
                started_at  TEXT NOT NULL,
                ended_at    TEXT
            );
            CREATE TABLE IF NOT EXISTS messages (
                id          INTEGER PRIMARY KEY,
                session_id  INTEGER NOT NULL REFERENCES sessions(id),
                role        TEXT NOT NULL,
                content     TEXT NOT NULL,
                timestamp   TEXT NOT NULL,
                tokens_est  INTEGER
            );
            CREATE INDEX IF NOT EXISTS idx_messages_session ON messages(session_id);
            CREATE INDEX IF NOT EXISTS idx_sessions_user    ON sessions(user_id);
            CREATE TABLE IF NOT EXISTS memories (
                id         INTEGER PRIMARY KEY,
                user_id    INTEGER NOT NULL REFERENCES users(id),
                category   TEXT NOT NULL DEFAULT 'fact',
                key        TEXT NOT NULL,
                value      TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                UNIQUE(user_id, key)
            );
            CREATE INDEX IF NOT EXISTS idx_memories_user ON memories(user_id);
        ");
    }

    private int UpsertUser(string hwid)
    {
        var now = DateTime.UtcNow.ToString("O");

        using var sel = _conn.CreateCommand();
        sel.CommandText = "SELECT id FROM users WHERE hwid = $h";
        sel.Parameters.AddWithValue("$h", hwid);
        var existing = sel.ExecuteScalar();
        if (existing is long id)
        {
            using var upd = _conn.CreateCommand();
            upd.CommandText = "UPDATE users SET last_seen = $ts WHERE id = $id";
            upd.Parameters.AddWithValue("$ts", now);
            upd.Parameters.AddWithValue("$id", (int)id);
            upd.ExecuteNonQuery();
            return (int)id;
        }

        using var ins = _conn.CreateCommand();
        ins.CommandText = "INSERT INTO users (hwid, first_seen, last_seen) VALUES ($h, $now, $now); SELECT last_insert_rowid()";
        ins.Parameters.AddWithValue("$h",   hwid);
        ins.Parameters.AddWithValue("$now", now);
        return Convert.ToInt32(ins.ExecuteScalar());
    }

    private int StartSession(int userId, string modelName = "")
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText =
            "INSERT INTO sessions (user_id, model_name, started_at) VALUES ($uid, $model, $ts); " +
            "SELECT last_insert_rowid()";
        cmd.Parameters.AddWithValue("$uid",   userId);
        cmd.Parameters.AddWithValue("$model", string.IsNullOrWhiteSpace(modelName) ? (object)DBNull.Value : modelName);
        cmd.Parameters.AddWithValue("$ts",    DateTime.UtcNow.ToString("O"));
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private void UpdateUserLastSeen()
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "UPDATE users SET last_seen = $ts WHERE id = $id";
        cmd.Parameters.AddWithValue("$ts", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", _userId);
        cmd.ExecuteNonQuery();
    }

    private void Exec(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    // ─── HWID ───────────────────────────────────────────────────────────────────

    private static string GetHwid()
    {
        // Primary: Windows MachineGuid — stable, no admin required
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Cryptography");
            if (key?.GetValue("MachineGuid") is string guid && !string.IsNullOrWhiteSpace(guid))
                return guid.Trim().ToLowerInvariant();
        }
        catch { }

        // Fallback: SHA256 of username + machine name
        var raw = $"{Environment.MachineName}|{Environment.UserName}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }

    // ─── Dispose ─────────────────────────────────────────────────────────────────

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        EndSession();
        _conn.Dispose();
    }
}
