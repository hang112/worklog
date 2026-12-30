using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Worklog.Core;

public sealed partial class Store
{
    public static readonly IReadOnlyDictionary<string, string> StatusNames = new Dictionary<string, string>
    {
        ["todo"] = "待办",
        ["doing"] = "进行中",
        ["done"] = "已完结"
    };
    public static readonly IReadOnlyDictionary<string, string> ToneNames = new Dictionary<string, string>
    {
        ["dawn"] = "晨光",
        ["brook"] = "溪石",
        ["sky"] = "晴空",
        ["none"] = "无"
    };
    static WorklogException Invalid(string msg) => new("INVALID_ARGUMENT", msg);
    static WorklogException Missing(string? id) => new("NOT_FOUND", "未找到记录 " + id);
    static WorklogException Conflict(string msg) => new("INVALID_STATE", msg);
    static void Confirm(Dictionary<string, string> args)
    {
        if (args.GetValueOrDefault("yes") != "true") throw new WorklogException("CONFIRM_REQUIRED", "请使用 --yes 确认");
    }
    static string Need(string? text, string field) =>
        !string.IsNullOrWhiteSpace(text) ? text.Trim() : throw Invalid(field + " 不能为空");
    static string EnumValue(string value, params string[] allowed) =>
        allowed.Contains(value) ? value : throw Invalid("可选值为 " + string.Join(", ", allowed));
    static bool Bool(string? value) => bool.TryParse(value, out var b) ? b : throw Invalid("请使用 true 或 false");
    static int Number(string value, int min, int max) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= min && n <= max ?
            n : throw Invalid($"请输入 {min} 到 {max} 的整数");
    static string Priority(string value) => EnumValue(value, "P0", "P1", "P2", "P3");
    static string Color(string value) => EnumValue(value, "yellow", "green", "blue", "pink", "purple");
    static string Day(string value) => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
        DateTimeStyles.None, out _) ? value : throw Invalid("日期格式应为 YYYY-MM-DD");
    public static long ParseTime(string value)
    {
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) || date.Year < 1970 || date.Year > 9998 || TimeZoneInfo.Local.IsInvalidTime(date))
            throw Invalid("请使用本地日期时间 YYYY-MM-DDTHH:mm");
        long result = new DateTimeOffset(date).ToUnixTimeMilliseconds();
        if (result < 0 || result > 253370764799999L) throw Invalid("时间超出范围");
        return result;
    }
    static DateTime Local(long time) => DateTimeOffset.FromUnixTimeMilliseconds(time).LocalDateTime;
    static void Touch(State s, Entry item)
    {
        item.UpdatedAt = Now; item.Version = s.Revision + 1;
    }
    static T New<T>(State s, string prefix, List<T> list) where T : Entry, new()
    {
        long n = s.Counters.GetValueOrDefault(prefix) + 1;
        if (n > 999999999999) throw Conflict("已超出可用 ID 范围");
        s.Counters[prefix] = n;
        T item = new() { Id = prefix + n.ToString("D3"), CreatedAt = Now };
        Touch(s, item);
        list.Insert(0, item);
        return item;
    }
    static string Link(State s, string id) => id == "" || s.Tasks.Any(t => t.Id == id) ? id : throw Missing(id);
    static LogEntry Record(State s, string text, string task, string kind = "manual")
    {
        var log = New(s, "L", s.Logs);
        log.TaskId = Link(s, task); log.Text = Need(text, "text"); log.Kind = kind;
        return log;
    }
    static object TaskAction(State s, string verb, TaskItem? current, Dictionary<string, string> a)
    {
        if (verb is not ("add" or "update" or "done" or "reopen")) throw Invalid("不支持的任务操作");
        bool add = current == null;
        var t = current ?? New(s, "T", s.Tasks);
        if (add && (s.Config.TaskSort == "manual" || s.TaskOrder.Count != 0)) s.TaskOrder.Add(t.Id);
        var details = (t.Title, t.Project, t.Description, t.Priority, t.Due);
        var oldStatus = t.Status;
        int oldProgress = t.Progress;
        if (verb == "done" && oldStatus == "done" || verb == "reopen" && oldStatus != "done") return t;
        if (verb == "update" && a.Count == 0) throw Invalid("请提供需要修改的字段");
        t.Title = Need(a.GetValueOrDefault("title", t.Title), "title");
        t.Description = a.GetValueOrDefault("description", t.Description);
        t.Project = a.GetValueOrDefault("project", t.Project).Trim();
        t.Priority = Priority(a.GetValueOrDefault("priority", add ? s.Config.Priority : t.Priority));
        t.Due = a.GetValueOrDefault("due", t.Due);
        if (t.Due != "") ParseTime(t.Due);
        string status = verb switch
        {
            "done" => "done",
            "reopen" => t.PrevStatus,
            _ => a.GetValueOrDefault("status", oldStatus)
        };
        if (!StatusNames.ContainsKey(status)) throw Invalid("无效的任务状态");
        int progress = a.TryGetValue("progress", out var percent) ? Number(percent, 0, 100) :
            oldStatus == "done" && status != "done" ? t.PrevProgress : oldProgress;
        if (oldStatus == "done" && status == "done" && progress != 100)
            throw Conflict("请先重开任务或同时指定新的未完结状态");
        if (progress == 100 || status == "done")
        {
            if (oldStatus != "done")
            {
                t.PrevStatus = add && status != "done" ? status : oldStatus;
                t.PrevProgress = add && progress < 100 ? progress : oldProgress;
                t.CompletedAt = Now;
            }
            t.Status = "done"; t.Progress = 100;
        }
        else { t.Status = status; t.Progress = progress; t.CompletedAt = 0; }
        Touch(s, t);
        if (s.Config.AutoLog)
        {
            var items = new List<string>();
            if (add) items.Add("新建任务");
            if (t.Status == "done" && oldStatus != "done") items.Add("任务已完结");
            else if (oldStatus != t.Status) items.Add(StatusNames[oldStatus] + " → " + StatusNames[t.Status]);
            if (oldProgress != t.Progress && t.Status != "done") items.Add($"进度 {oldProgress}% → {t.Progress}%");
            if (items.Count == 0 && details != (t.Title, t.Project, t.Description, t.Priority, t.Due))
                items.Add("更新任务详情");
            if (items.Count > 0) Record(s, string.Join(" · ", items), t.Id, "auto");
        }
        if (a.TryGetValue("follow", out var follow) && !string.IsNullOrWhiteSpace(follow)) Record(s, follow, t.Id);
        return t;
    }

    const int SnoozeSeconds = 300;
    static TimerItem TimerAction(State s, string verb, TimerItem? current, Dictionary<string, string> a)
    {
        var now = Now;
        var t = current ?? New(s, "R", s.Timers);
        if (verb is "pause" or "resume")
        {
            if (t.Mode != "countdown" || t.Status == "finished") throw Conflict("仅运行或暂停中的倒计时支持此操作");
            if (verb == "pause" && t.Status == "running")
            {
                t.Remaining = Math.Max(0, t.EndAt - now);
                t.EndAt = 0; t.Status = "paused";
            }
            if (verb == "resume" && t.Status == "paused") { t.EndAt = now + t.Remaining; t.Status = "running"; }
        }
        else if (verb is "dismiss" or "snooze")
        {
            if (t.Status != "finished") throw Conflict("定时器尚未到期");
            if (verb == "snooze" && !t.Notice) throw Conflict("此提醒已处理");
            t.Notice = false;
            if (verb == "snooze")
            {
                Touch(s, t);
                var snoozed = TimerAction(s, "add", null, new()
                {
                    ["title"] = t.Title, ["task"] = t.TaskId, ["tone"] = t.Tone,
                    ["seconds"] = SnoozeSeconds.ToString(CultureInfo.InvariantCulture)
                });
                snoozed.SnoozedAlarm = t.Loops;
                return snoozed;
            }
        }
        else if (verb is "add" or "update")
        {
            if (a.Count == 0) throw Invalid("请设置计时器参数");
            t.TaskId = Link(s, a.GetValueOrDefault("task", t.TaskId));
            if (a.TryGetValue("tone", out var tone)) t.Tone = EnumValue(tone, [.. ToneNames.Keys]);
            var alarm = a.TryGetValue("at", out var at);
            if (alarm && a.ContainsKey("seconds")) throw Invalid("at 与 seconds 只能设置一个");
            if (verb == "add" || alarm || a.ContainsKey("seconds"))
            {
                t.SnoozedAlarm = false;
                t.Mode = alarm ? "alarm" : "countdown";
                t.EndAt = alarm ? ParseTime(at!) : now + Number(a.GetValueOrDefault("seconds", ""), 1, 359999) * 1000L;
                if (t.EndAt <= now) throw Invalid("请选择未来的提醒时间");
                t.Remaining = t.Duration = t.EndAt - now;
                t.FinishedAt = 0; t.Status = "running"; t.Notice = false;
            }
            t.Title = a.GetValueOrDefault("title", t.Title).Trim();
            if (t.Title == "") t.Title = s.Tasks.Find(x => x.Id == t.TaskId)?.Title ?? (t.Mode == "alarm" ? "闹钟" : "倒计时");
        }
        else throw Invalid("未知定时器操作");
        Touch(s, t);
        return t;
    }

    static object ListItems(State s, string kind, string verb, Dictionary<string, string> a)
    {
        var query = a.GetValueOrDefault("query", "");
        bool Match(params string[] texts) => texts.Any(v => v.Contains(query, StringComparison.OrdinalIgnoreCase));
        var task = a.GetValueOrDefault("task");
        var status = a.GetValueOrDefault("status");
        switch (kind)
        {
            case "task":
                status ??= "active";
                if (!StatusNames.ContainsKey(status) && status is not ("active" or "all")) throw Invalid("无效的状态筛选");
                var due = a.GetValueOrDefault("due");
                if (due == "today") due = DateTime.Today.ToString("yyyy-MM-dd");
                if (due != null && due != "overdue") Day(due);
                if (a.TryGetValue("priority", out var p)) Priority(p);
                return OrderedTasks(s, a.GetValueOrDefault("sort")).Where(t => (status == "active" ? t.Status != "done" : status == "all" || t.Status == status)
                    && (due == "overdue" ? t.Status != "done" && t.Due != "" && ParseTime(t.Due) < Now : due == null || t.Due.StartsWith(due))
                    && (p == null || p == t.Priority) && (!a.ContainsKey("project") || a["project"] == t.Project)
                    && Match(t.Title, t.Description, t.Id, t.Project)).ToList();
            case "note":
                var pinned = a.TryGetValue("pinned", out var flag) ? Bool(flag) : (bool?)null;
                return s.Notes.Where(n => (!pinned.HasValue || n.Pinned == pinned) && Match(n.Title, n.Text, n.Id))
                    .OrderByDescending(n => n.Pinned).ThenByDescending(n => n.UpdatedAt).ToList();
            case "log":
                var from = Day(a.GetValueOrDefault("from", a.GetValueOrDefault("date", "0001-01-01")));
                var until = Day(a.GetValueOrDefault("to", a.GetValueOrDefault("date", "9999-12-31")));
                if (string.CompareOrdinal(from, until) > 0) throw Invalid("开始日期不能晚于结束日期");
                var logs = s.Logs.Where(l =>
                {
                    var d = Local(l.CreatedAt).ToString("yyyy-MM-dd");
                    return (task == null || task == l.TaskId) && Match(l.Text, l.Id)
                        && string.CompareOrdinal(d, from) >= 0 && string.CompareOrdinal(d, until) <= 0;
                }).OrderByDescending(l => l.CreatedAt).ToList();
                if (verb != "export" || EnumValue(a.GetValueOrDefault("format", "md"), "md", "json") == "json") return logs;
                var output = new StringBuilder("# 工作日志\n");
                foreach (var group in logs.GroupBy(l => Local(l.CreatedAt).Date))
                {
                    output.Append($"\n## {group.Key:yyyy-MM-dd}\n\n");
                    foreach (var l in group)
                    {
                        var title = s.Tasks.Find(x => x.Id == l.TaskId)?.Title;
                        output.Append(l.Completed ? "- [x] " : "- ").Append($"{Local(l.CreatedAt):HH:mm} ");
                        if (title != null) output.Append($"【{title}】 ");
                        output.AppendLine(l.Text.Replace("\n", "\n  "));
                    }
                }
                return output.ToString();
            case "timer":
                if (status != null) EnumValue(status, "running", "paused", "finished");
                var timers = s.Timers.Where(t => (status == null || status == t.Status) && (task == null || task == t.TaskId)).ToList();
                foreach (var t in timers.Where(t => t.Status == "running")) t.Remaining = Math.Max(0, t.EndAt - Now);
                return timers;
            default: throw Invalid("未知记录类型");
        }
    }

    private static object Dispatch(State s, string kind, string verb, string? id, Dictionary<string, string> a)
    {
        if (kind == "config") return Config(s, verb, id, a);
        if (kind == "quota") return Quotas(s, verb, id, a);
        if (kind == "data")
        {
            if (verb == "export") return s;
            if (verb == "status") return new
            {
                home = Home,
                database = Path.Combine(Home, "worklog.sqlite3"),
                s.Revision,
                tasks = s.Tasks.Count,
                active = s.Tasks.Count(t => t.Status != "done"),
                logs = s.Logs.Count,
                notes = s.Notes.Count,
                timers = s.Timers.Count
            };
            throw Invalid("未知数据命令");
        }
        if (verb == "list" || kind == "log" && verb == "export") return ListItems(s, kind, verb, a);
        Entry? current = kind switch
        {
            "task" => s.Tasks.Find(t => t.Id == id),
            "note" => s.Notes.Find(n => n.Id == id),
            "timer" => s.Timers.Find(t => t.Id == id),
            "log" => s.Logs.Find(l => l.Id == id),
            _ => throw Invalid("未知记录类型")
        };
        if (verb != "add" && current == null) throw Missing(id);
        if (verb == "show")
        {
            if (current is TimerItem { Status: "running" } running) running.Remaining = Math.Max(0, running.EndAt - Now);
            return current!;
        }
        if (verb == "delete")
        {
            Confirm(a);
            switch (current)
            {
                case TaskItem t:
                    s.Tasks.Remove(t);
                    s.TaskOrder.Remove(t.Id);
                    foreach (var log in s.Logs.Where(l => l.TaskId == id))
                    {
                        log.TaskId = "";
                        log.Completed = false;
                        Touch(s, log);
                    }
                    foreach (var timer in s.Timers.Where(r => r.TaskId == id)) { timer.TaskId = ""; Touch(s, timer); }
                    break;
                case Note n: s.Notes.Remove(n); break;
                case LogEntry l: s.Logs.Remove(l); break;
                case TimerItem r: s.Timers.Remove(r); break;
            }
            return new { deleted = id };
        }
        if (verb == "update" && a.Count == 0) throw Invalid("请提供修改内容");
        if (kind == "task" && verb == "move") return MoveTask(s, (TaskItem)current!, a);
        if (kind == "task") return TaskAction(s, verb, (TaskItem?)current, a);
        if (kind == "timer") return TimerAction(s, verb, (TimerItem?)current, a);
        if (current is Note source && verb == "to-task")
        {
            var title = source.Title != "" ? source.Title : source.Text.Trim().Split('\n')[0];
            return TaskAction(s, "add", null, new() { ["title"] = a.GetValueOrDefault("title", title), ["description"] = source.Text });
        }
        if (verb is not ("add" or "update")) throw Invalid("无效操作");
        if (kind == "note")
        {
            var n = (Note?)current ?? New(s, "N", s.Notes);
            n.Title = a.GetValueOrDefault("title", n.Title).Trim(); n.Text = a.GetValueOrDefault("text", n.Text);
            if (n.Title == "" && string.IsNullOrWhiteSpace(n.Text)) throw Invalid("便签不能为空");
            n.Color = Color(a.GetValueOrDefault("color", n.Color));
            if (a.TryGetValue("pinned", out var pinned)) n.Pinned = Bool(pinned);
            Touch(s, n); return n;
        }
        var entry = (LogEntry?)current ?? New(s, "L", s.Logs);
        if (current == null || a.ContainsKey("text")) entry.Text = Need(a.GetValueOrDefault("text"), "text");
        entry.TaskId = Link(s, a.GetValueOrDefault("task", entry.TaskId));
        if (a.TryGetValue("completed", out var completed))
        {
            if (!entry.IsTaskUpdate) throw Conflict("仅关联任务的手写进展可以标记完成");
            entry.Completed = Bool(completed);
        }
        else if (!entry.IsTaskUpdate) entry.Completed = false;
        if (a.TryGetValue("at", out var at)) entry.CreatedAt = ParseTime(at);
        Touch(s, entry); return entry;
    }
}
