using System.Text.Json;
using System.Text.RegularExpressions;

namespace Worklog.Core;

public sealed partial class Store
{
    private static object Config(State s, string verb, string? key, Dictionary<string, string> a)
    {
        var c = s.Config;
        if (verb == "set")
        {
            var v = Need(a.GetValueOrDefault("value"), "value");
            switch (key)
            {
                case "taskSort": SetTaskSort(s, v); break;
                case "priority": c.Priority = Priority(v); break;
                case "autoLog": c.AutoLog = Bool(v); break;
                case "sound": c.Sound = Bool(v); break;
                case "notify": c.Notify = Bool(v); break;
                case "topmost": c.Topmost = Bool(v); break;
                case "quotaMinutes": c.QuotaMinutes = v == "0" ? 0 : Number(v, 5, 1440); break;
                default: throw Invalid("不可修改的配置项");
            }
        }
        else if (verb != "get") throw Invalid("无效配置操作");
        if (key == null) return c;
        var obj = JsonSerializer.SerializeToElement(c, Json);
        if (!obj.TryGetProperty(key, out var property)) throw Invalid("未知配置项");
        return new Dictionary<string, object> { { key, property } };
    }

    private static object Quotas(State s, string verb, string? id, Dictionary<string, string> a)
    {
        var server = s.Config.QuotaServer;
        if (verb == "status") return new
        {
            server,
            connected = QuotaClient.HasKey(server),
            s.SelectedAccounts,
            s.QuotaCheckedAt,
            s.QuotaError,
            minutes = s.Config.QuotaMinutes
        };
        QuotaAccount Get(int key) => s.Accounts.Find(x => x.Id == key) ?? throw Missing("#" + key);
        if (verb == "show") return Get(Number(Need(id, "id"), 1, int.MaxValue));
        if (verb == "select")
        {
            bool clear = a.GetValueOrDefault("clear") == "true";
            if (clear && id != null) throw Invalid("不能同时指定账号与 clear");
            var ids = clear ? new List<int>() : Need(id, "ids").Split(',').Select(x => Number(x.Trim(), 1, int.MaxValue)).ToList();
            if (ids.Distinct().Count() != ids.Count) throw Invalid("账号 ID 不能重复");
            foreach (var key in ids) Get(key);
            s.SelectedAccounts = ids;
            s.QuotaCheckedAt = 0; s.QuotaError = null;
        }
        else if (verb != "list") throw Invalid("未知额度操作");
        return a.GetValueOrDefault("all") == "true" ? s.Accounts : s.SelectedAccounts.Select(Get).ToList();
    }
    private static string Backup(State s)
    {
        string dir = Path.Combine(Home, "backups");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"before-import-{DateTime.Now:yyyyMMdd-HHmmssfff}-{s.Revision}.json");
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, s, Json);
        file.Flush(true);
        return path;
    }
    // Web JSON binds properties case-insensitively. Reject ambiguous fields before
    // deserialization can silently replace a populated task list with a second one.
    private static void ValidateFields(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in node.EnumerateObject())
            {
                if (!seen.Add(property.Name)) throw new WorklogException("INVALID_BACKUP", "备份含有重复字段");
                ValidateFields(property.Value);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
            foreach (var item in node.EnumerateArray()) ValidateFields(item);
    }
    private static State Import(string raw, State previous)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            string[] keys = ["version", "tasks", "notes", "logs", "timers", "config"];
            if (root.ValueKind != JsonValueKind.Object || keys.Any(k => !root.TryGetProperty(k, out _)))
                throw Invalid("文件缺少 Worklog 备份字段");
            ValidateFields(root);
            var s = Decode<State>(raw);
            if (s.Version != 1 || s.Config == null || s.Tasks == null || s.Notes == null || s.Logs == null || s.Timers == null ||
                s.Counters == null || s.SelectedAccounts == null)
                throw Invalid("不支持的备份格式");
            s.Revision = previous.Revision;
            Priority(s.Config.Priority);
            ValidateSort(s.Config.TaskSort);
            if (s.Config.QuotaMinutes != 0 && s.Config.QuotaMinutes is < 5 or > 1440) throw Invalid("额度轮询间隔无效");
            // Imports must not silently change the trusted origin or activate external services.
            bool same = !string.IsNullOrEmpty(previous.Config.QuotaServer) && previous.Config.QuotaServer == s.Config.QuotaServer;
            s.Config.QuotaServer = previous.Config.QuotaServer;
            s.Accounts = previous.Accounts;
            s.QuotaCheckedAt = previous.QuotaCheckedAt;
            s.QuotaError = previous.QuotaError;
            s.SelectedAccounts = same ? s.SelectedAccounts.Distinct().Where(id => s.Accounts.Any(x => x.Id == id)).ToList() : previous.SelectedAccounts;
            var ids = new HashSet<string>();
            var counters = new Dictionary<string, long>();
            foreach (string prefix in new[] { "T", "L", "N", "R" })
            {
                long n = s.Counters.GetValueOrDefault(prefix);
                if (n is < 0 or > 999999999999) throw Invalid("计数器无效");
                counters[prefix] = Math.Max(previous.Counters.GetValueOrDefault(prefix), n);
            }
            s.Timers.RemoveAll(t => t.Demo);
            bool Stamp(long n) => n is >= 0 and <= 253370764799999L;
            var tasks = s.Tasks.Select(t => t.Id).ToHashSet();
            if (s.TaskOrder == null || s.TaskOrder.Distinct().Count() != s.TaskOrder.Count ||
                s.TaskOrder.Any(id => !tasks.Contains(id)))
                throw new WorklogException("INVALID_BACKUP", "备份中的任务排序无效");
            if (s.TaskOrder.Count > 0 || s.Config.TaskSort == "manual")
                s.TaskOrder = OrderedTasks(s, "manual").Select(t => t.Id).ToList();
            foreach (var e in Entries(s))
            {
                var prefix = e switch { TaskItem => "T", Note => "N", TimerItem => "R", _ => "L" };
                if (!Regex.IsMatch(e.Id, "^" + prefix + "[0-9]{1,12}\\z") || !ids.Add(e.Id) || !Stamp(e.CreatedAt) || !Stamp(e.UpdatedAt))
                    throw Invalid("记录 ID 或时间戳无效");
                counters[prefix] = Math.Max(counters[prefix], long.Parse(e.Id[1..]));
                e.Version = previous.Revision + 1;
                switch (e)
                {
                    case TaskItem t:
                        Need(t.Title, "title"); Priority(t.Priority);
                        if (t.Description == null || t.Project == null || !StatusNames.ContainsKey(t.Status) || t.PrevStatus == "done" ||
                            !StatusNames.ContainsKey(t.PrevStatus) || t.Progress is < 0 or > 100 || t.PrevProgress is < 0 or > 99 ||
                            (t.Status == "done") != (t.Progress == 100) || !Stamp(t.CompletedAt)) throw Invalid("任务数据无效");
                        if (t.Due != "") ParseTime(t.Due);
                        break;
                    case Note n:
                        Color(n.Color);
                        if (n.Title == null || n.Text == null || string.IsNullOrWhiteSpace(n.Title + n.Text)) throw Invalid("便签无效");
                        break;
                    case LogEntry l:
                        Need(l.Text, "text"); EnumValue(l.Kind, "manual", "auto");
                        if (l.TaskId != "" && !tasks.Contains(l.TaskId)) throw Invalid("日志关联的任务不存在");
                        if (l.Completed && !l.IsTaskUpdate) throw Invalid("仅关联任务的手写进展可以标记完成");
                        break;
                    case TimerItem r:
                        Need(r.Title, "title"); EnumValue(r.Mode, "alarm", "countdown"); EnumValue(r.Status, "running", "paused", "finished");
                        EnumValue(r.Tone, [.. ToneNames.Keys]);
                        if (r.SnoozedAlarm && (r.Mode != "countdown" || r.Duration != SnoozeSeconds * 1000L))
                            throw Invalid("闹钟延后项应为 5 分钟倒计时");
                        if (r.TaskId != "" && !tasks.Contains(r.TaskId) || !Stamp(r.Duration) || !Stamp(r.Remaining) || !Stamp(r.EndAt) ||
                            !Stamp(r.FinishedAt) || r.Status == "running" && r.EndAt == 0 || r.Mode == "alarm" && r.Status == "paused")
                            throw Invalid("计时器无效");
                        break;
                }
            }
            if (counters.Values.Any(n => n >= 999999999999))
                throw new WorklogException("INVALID_BACKUP", "备份的记录编号已达上限");
            s.Counters = counters;
            return s;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NullReferenceException or InvalidOperationException or InvalidDataException)
        {
            throw new WorklogException("INVALID_BACKUP", "请使用有效的 Worklog JSON 备份");
        }
    }
}
