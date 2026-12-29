using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Worklog.Core;

public sealed partial class Store
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    public static string Home { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
        Environment.GetEnvironmentVariable("WORKLOG_HOME") is { Length: > 0 } path ? path :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Worklog")));
    public string DirectoryPath => Home;
    private readonly string connectionString;
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    static Store() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());

    public Store()
    {
        Directory.CreateDirectory(Home);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(Home, "worklog.sqlite3"),
            Pooling = true,
            DefaultTimeout = 15,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
        using var db = Open();
        using var init = db.CreateCommand();
        init.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS meta (id INTEGER PRIMARY KEY CHECK (id=1), rev INTEGER NOT NULL, payload TEXT NOT NULL);
            INSERT OR IGNORE INTO meta VALUES(1,0,'{}');
            CREATE TABLE IF NOT EXISTS entries (id TEXT PRIMARY KEY, payload TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS requests (id TEXT PRIMARY KEY, fingerprint TEXT NOT NULL, result TEXT NOT NULL);
            """;
        init.ExecuteNonQuery();
    }
    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }
    private static SqliteCommand Sql(SqliteTransaction tx, string sql, params object[] values)
    {
        var command = tx.Connection!.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$p" + i, values[i]);
        return command;
    }
    public long ReadRevision()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT rev FROM meta WHERE id=1";
        return (long)cmd.ExecuteScalar()!;
    }
    private static T Decode<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, Json) ?? throw new InvalidDataException("无法读取数据");
    private static State Load(SqliteTransaction tx)
    {
        using var header = Sql(tx, "SELECT payload FROM meta WHERE id=1");
        var s = Decode<State>((string)header.ExecuteScalar()!);
        using var cmd = Sql(tx, "SELECT id,payload FROM entries ORDER BY rowid DESC");
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string text = reader.GetString(1);
            switch (reader.GetString(0)[0])
            {
                case 'T': s.Tasks.Add(Decode<TaskItem>(text)); break;
                case 'N': s.Notes.Add(Decode<Note>(text)); break;
                case 'L': s.Logs.Add(Decode<LogEntry>(text)); break;
                case 'R': s.Timers.Add(Decode<TimerItem>(text)); break;
                default: throw new InvalidDataException("未知数据类型");
            }
        }
        return s;
    }
    private static IEnumerable<Entry> Entries(State s) =>
        s.Tasks.Cast<Entry>().Concat(s.Notes).Concat(s.Logs).Concat(s.Timers);

    // One short writer transaction covers the mutation, its log, and the idempotency receipt.
    private static void Save(SqliteTransaction tx, State s, HashSet<string> oldIds)
    {
        s.Revision++;
        var header = new State
        {
            Revision = s.Revision,
            Counters = s.Counters,
            TaskOrder = s.TaskOrder,
            Config = s.Config,
            Accounts = s.Accounts,
            SelectedAccounts = s.SelectedAccounts,
            QuotaCheckedAt = s.QuotaCheckedAt,
            QuotaError = s.QuotaError
        };
        using var meta = Sql(tx, "UPDATE meta SET rev=$p0, payload=$p1 WHERE id=1",
            s.Revision, JsonSerializer.Serialize(header, Json));
        meta.ExecuteNonQuery();
        foreach (var record in Entries(s).Reverse())
        {
            oldIds.Remove(record.Id);
            if (record.Version != s.Revision) continue;
            using var put = Sql(tx, "INSERT OR REPLACE INTO entries VALUES($p0,$p1)",
                record.Id, JsonSerializer.Serialize(record, record.GetType(), Json));
            put.ExecuteNonQuery();
        }
        foreach (var id in oldIds)
        {
            using var remove = Sql(tx, "DELETE FROM entries WHERE id=$p0", id);
            remove.ExecuteNonQuery();
        }
    }
    public State Snapshot()
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var data = Load(tx);
        tx.Commit();
        return data;
    }
    private object UpdateQuota(Func<State, object> change)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        var data = Load(tx);
        var before = Entries(data).Select(r => r.Id).ToHashSet();
        var result = change(data);
        Save(tx, data, before);
        tx.Commit();
        return result;
    }

    // A timer can be delivered by the tray process or observed as due by a CLI invocation.
    public bool ExpireTimers()
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        var s = Load(tx);
        var changed = ExpirePending(s);
        if (changed) Save(tx, s, []);
        tx.Commit();
        return changed;
    }
    private static bool ExpirePending(State s)
    {
        var now = Now;
        var changed = false;
        foreach (var t in s.Timers.Where(t => t.Status == "running" && t.EndAt <= now))
        {
            t.Status = "finished"; t.Remaining = 0; t.FinishedAt = t.EndAt; t.Notice = true;
            Touch(s, t); changed = true;
        }
        return changed;
    }

    public object Execute(string command, string? id, Dictionary<string, string> args,
        bool dryRun = false, long? ifVersion = null, string? requestId = null)
    {
        if (command is "quota connect" or "quota disconnect" or "quota discover" or "quota refresh")
        {
            if (dryRun || requestId != null || ifVersion != null) throw Invalid("此额度操作不接受写入选项");
            return RemoteQuota(command, args);
        }
        var op = command == "batch" ? new[] { "batch", "run" } : command.Split(' ');
        if (op.Length != 2) throw Invalid("无效命令");
        bool write = op[1] is not ("list" or "show" or "get" or "status" or "export");
        if (!write && (dryRun || requestId != null || ifVersion != null)) throw Invalid("查询命令不接受写入选项");
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: !write && op[0] != "timer");
        string? fingerprint = null;
        if (requestId != null)
        {
            if (string.IsNullOrWhiteSpace(requestId) || requestId.Length > 200) throw Invalid("request-id 长度应为 1 到 200");
            var json = JsonSerializer.SerializeToUtf8Bytes(new { command, id, ifVersion, args = args.OrderBy(x => x.Key, StringComparer.Ordinal) }, Json);
            fingerprint = Convert.ToHexString(SHA256.HashData(json));
            using var cached = Sql(tx, "SELECT fingerprint,result FROM requests WHERE id=$p0", requestId);
            using var r = cached.ExecuteReader();
            if (r.Read())
            {
                if (fingerprint != r.GetString(0)) throw new WorklogException("REQUEST_ID_CONFLICT", "该请求 ID 已用于其他操作");
                return JsonSerializer.Deserialize<JsonElement>(r.GetString(1));
            }
        }
        var state = Load(tx);
        // Settle overdue timers on the transaction's own snapshot, including previews.
        bool expired = (op[0] is "timer" or "batch") && ExpirePending(state);
        var oldIds = write ? Entries(state).Select(x => x.Id).ToHashSet() : [];
        if (ifVersion != null)
        {
            long actual = command != "task move" && id != null && op[0] is ("task" or "timer" or "log" or "note") ?
                (Entries(state).FirstOrDefault(x => x.Id == id) ?? throw Missing(id)).Version : state.Revision;
            if (ifVersion != actual) throw new WorklogException("VERSION_CONFLICT", "记录已变更，请重新读取，当前版本 " + actual);
        }
        object result;
        if (command == "data import")
        {
            if (!dryRun) Confirm(args);
            var next = Import(args.GetValueOrDefault("payload", ""), state);
            var backup = dryRun ? null : Backup(state);
            state = next;
            result = new { tasks = state.Tasks.Count, logs = state.Logs.Count, notes = state.Notes.Count, timers = state.Timers.Count, backup };
            if (!dryRun) { using var clear = Sql(tx, "DELETE FROM requests"); clear.ExecuteNonQuery(); }
        }
        else if (command == "batch") result = Batch(state, args["payload"], out write);
        else result = Dispatch(state, op[0], op[1], id, args);
        if (dryRun || (!write && !expired && requestId == null)) return result;
        if (write || expired) Save(tx, state, oldIds);
        if (requestId != null)
        {
            using var receipt = Sql(tx, "INSERT INTO requests VALUES($p0,$p1,$p2)", requestId, fingerprint!, JsonSerializer.Serialize(result, Json));
            receipt.ExecuteNonQuery();
        }
        tx.Commit();
        return result;
    }
}
