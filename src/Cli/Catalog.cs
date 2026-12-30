using Worklog.Core;

namespace Worklog.Cli;

// The parser and machine-readable schema must agree about command names and fields.
internal sealed record Command(string Summary, string Positional = "", string Options = "", bool Write = false)
{
    public string[] Parameters => Positional.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    public string[] Fields => Options.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}

internal static class Catalog
{
    private const string TaskFields = "title description project priority status progress due follow";
    private static readonly string[] TaskSorts = ["manual", "priority", "due", "status", "progress", "recent"];
    private const string TimerFields = "title task seconds at tone";
    private const string NoteFields = "title text pinned color";

    internal static readonly Dictionary<string, Command> Commands = new()
    {
        ["batch"] = new("原子执行 JSON 命令数组，任一操作失败则整体回滚", "", "input", true),
        ["app status"] = new("检查桌面进程是否正在运行"),
        ["app show"] = new("显示桌面窗口，未运行时启动"),
        ["app hide"] = new("隐藏窗口，保留后台提醒"),
        ["app quit"] = new("请求桌面进程退出，同时停止后台提醒", "", "yes"),
        ["task list"] = new("查询任务，默认按应用排序返回未完结任务，sort 只影响本次查询", "", "status project priority due query sort"),
        ["task show"] = new("查看任务", "id"),
        ["task add"] = new("新建任务，必填 title", "", TaskFields, true),
        ["task update"] = new("按字段修改任务，进度达 100 自动完结", "id", TaskFields, true),
        ["task move"] = new("移到另一任务之前或之后，before 和 after 二选一，版本使用 data status 的 revision", "id", "before after", true),
        ["task done"] = new("完结任务", "id", "", true),
        ["task reopen"] = new("恢复完结前的状态与进度", "id", "", true),
        ["task delete"] = new("删除任务", "id", "yes", true),
        ["log list"] = new("按任务、日期或关键字查询日志", "", "task date from to query"),
        ["log show"] = new("查看日志", "id"),
        ["log add"] = new("追加日志，必填 text", "", "text task at", true),
        ["log update"] = new("修改日志，completed 仅适用于关联任务的手写进展", "id", "text task at completed", true),
        ["log delete"] = new("删除日志", "id", "yes", true),
        ["log export"] = new("按本地日期区间导出日志", "", "task date from to query format out"),
        ["note list"] = new("查询便签", "", "query pinned"),
        ["note show"] = new("查看便签", "id"),
        ["note add"] = new("写便签，title 和 text 至少填写一项", "", NoteFields, true),
        ["note update"] = new("修改便签或置顶", "id", NoteFields, true),
        ["note to-task"] = new("从便签创建任务，保留便签", "id", "title", true),
        ["note delete"] = new("删除便签", "id", "yes", true),
        ["timer list"] = new("查询计时器", "", "task status"),
        ["timer show"] = new("查看计时器", "id"),
        ["timer add"] = new("启动倒计时或设置闹钟，seconds 与 at 二选一", "", TimerFields, true),
        ["timer update"] = new("修改提醒，指定 seconds 或 at 会重新计时", "id", TimerFields, true),
        ["timer pause"] = new("暂停倒计时", "id", "", true),
        ["timer resume"] = new("恢复倒计时", "id", "", true),
        ["timer snooze"] = new("将到期提醒延后五分钟", "id", "", true),
        ["timer dismiss"] = new("关闭到期提醒", "id", "", true),
        ["timer delete"] = new("删除计时器", "id", "yes", true),
        ["config get"] = new("读取全部配置或单项配置", "key?"),
        ["config set"] = new("更新配置", "key value", "", true),
        ["quota connect"] = new("连接 Sub2API，密钥只从标准输入读取", "", "server key-stdin"),
        ["quota disconnect"] = new("断开 Sub2API 连接", "", "yes"),
        ["quota status"] = new("查看连接状态"),
        ["quota discover"] = new("读取可选账号，不会自动选中"),
        ["quota list"] = new("列出已选账号，使用 --all 列出可选账号", "", "all"),
        ["quota show"] = new("读取账号的额度", "id"),
        ["quota select"] = new("按顺序选择账号，逗号分隔。--clear 清空选择", "ids?", "clear", true),
        ["quota refresh"] = new("从 Sub2API 刷新额度"),
        ["data status"] = new("查询本机存储状态与版本"),
        ["data export"] = new("导出本地 JSON 备份", "", "out"),
        ["data import"] = new("校验或导入本地 JSON 备份", "", "in yes", true)
    };
    internal static readonly HashSet<string> Switches = ["json", "help", "all", "clear", "yes", "dry-run", "key-stdin"];
    internal static readonly string[] Common = ["input", "json", "help"];
    internal static readonly string[] WriteOptions = ["dry-run", "if-version", "request-id"];
    internal static bool SupportsBatch(string name) => name != "log export" &&
        name.Split(' ', 2)[0] is "task" or "log" or "note" or "timer";

    private static object Field(string command, string name)
    {
        string[]? choices = name switch
        {
            "priority" => ["P0", "P1", "P2", "P3"],
            "sort" => TaskSorts,
            "status" when command == "timer list" => ["running", "paused", "finished"],
            "tone" => [.. Store.ToneNames.Keys],
            "status" when command == "task list" => ["active", "all", .. Store.StatusNames.Keys],
            "status" => [.. Store.StatusNames.Keys],
            "color" => ["yellow", "green", "blue", "pink", "purple"],
            "key" when command == "config get" => ["priority", "taskSort", "autoLog", "sound", "notify", "topmost", "quotaMinutes", "quotaServer"],
            "key" => ["priority", "taskSort", "autoLog", "sound", "notify", "topmost", "quotaMinutes"],
            "format" => ["md", "json"],
            _ => null
        };
        if (name == "progress") return new { type = "integer", minimum = 0, maximum = 100, completesAt = 100 };
        if (name == "seconds") return new { type = "integer", minimum = 1, maximum = 359999 };
        if (name == "request-id") return new { type = "string", minLength = 1, maxLength = 200 };
        if (name == "ids") return new { type = "comma-separated numbers", jsonType = "integer[] | string" };
        if (name == "value" && command == "config set")
            return new
            {
                type = "string | boolean | integer",
                byKey = new
                {
                    priority = "P0 | P1 | P2 | P3",
                    taskSort = string.Join(" | ", TaskSorts),
                    autoLog = "boolean",
                    sound = "boolean",
                    notify = "boolean",
                    topmost = "boolean",
                    quotaMinutes = "0 | 5..1440"
                }
            };
        string type = name switch
        {
            "if-version" => "integer",
            "pinned" or "completed" => "boolean",
            "date" or "from" or "to" => "YYYY-MM-DD",
            "at" => "YYYY-MM-DDTHH:mm",
            "due" when command == "task list" => "today | overdue | YYYY-MM-DD",
            "due" => "YYYY-MM-DDTHH:mm | empty",
            _ when Switches.Contains(name) => "flag",
            _ => "string"
        };
        return choices == null ? new { type } : new { type, choices };
    }

    internal static object Schema(string prefix)
    {
        static string[] Required(string name, Command command)
        {
            string[] extra = name switch
            {
                "batch" => ["input"],
                "task add" => ["title"],
                "log add" => ["text"],
                "quota connect" => ["server", "key-stdin"],
                "data import" => ["in"],
                "quota disconnect" or "app quit" => ["yes"],
                _ when name.EndsWith(" delete", StringComparison.Ordinal) => ["yes"],
                _ => []
            };
            return [.. command.Parameters.Where(k => !k.EndsWith('?')), .. extra];
        }

        var commands = Commands.Where(x => prefix == "" || x.Key == prefix || x.Key.StartsWith(prefix + " ", StringComparison.Ordinal))
            .ToDictionary(x => x.Key, x => new
            {
                summary = x.Value.Summary,
                write = x.Value.Write || x.Key is "app show" or "app hide" or "app quit" or
                    "quota connect" or "quota disconnect" or "quota discover" or "quota refresh",
                supportsWriteOptions = x.Value.Write,
                ifVersionSource = !x.Value.Write ? null :
                    x.Key != "task move" && x.Value.Parameters.Contains("id") ? "version" : "revision",
                supportsInput = x.Key != "quota connect",
                supportsBatch = SupportsBatch(x.Key),
                inputShape = x.Key is "batch" ? "array" : x.Key is "quota connect" ? "key-stdin" : "object",
                positional = x.Value.Parameters,
                required = Required(x.Key, x.Value),
                requiresYesUnlessDryRun = x.Key == "data import",
                mutuallyExclusive = x.Key == "timer update" ? new[] { "seconds", "at" } : Array.Empty<string>(),
                exactlyOneOf = x.Key switch
                {
                    "task move" => new[] { "before", "after" },
                    "timer add" => new[] { "seconds", "at" },
                    "quota select" => new[] { "ids", "clear" },
                    _ => Array.Empty<string>()
                },
                atLeastOneOf = x.Key == "note add" ? new[] { "title", "text" } :
                    x.Key.EndsWith(" update", StringComparison.Ordinal) ? x.Value.Fields : [],
                fields = x.Value.Parameters.Select(k => k.TrimEnd('?')).Concat(x.Value.Fields).ToDictionary(k => k, k => Field(x.Key, k))
            });
        if (commands.Count == 0) throw new CliError("未知命令，请运行 worklog --help");
        return new
        {
            version = 1,
            encoding = "UTF-8",
            response = new { success = "{ok:true,data}", failure = "{ok:false,error:{code,message},data?}" },
            timestamps = new { input = "local time", output = "Unix milliseconds", taskDue = "local YYYY-MM-DDTHH:mm" },
            exitCodes = new Dictionary<int, string>
            {
                [0] = "OK",
                [1] = "IO_OR_INTERNAL",
                [2] = "INVALID_INPUT_OR_CONFIRMATION",
                [3] = "NOT_FOUND",
                [4] = "CONFLICT",
                [5] = "ACCESS",
                [6] = "QUOTA_SERVICE"
            },
            syntax = "worklog GROUP ACTION [ID] [--field value] [--json]",
            stdin = "worklog task add --input -  ←  {\"title\":\"整理周报\",\"priority\":\"P1\"}",
            batch = new
            {
                minItems = 1,
                maxItems = 500,
                atomic = true,
                example = "worklog batch --input -  ←  [{\"command\":\"task add\",\"title\":\"整理周报\"}]"
            },
            common = Common.ToDictionary(k => k, k => Field("", k)),
            writeOptions = WriteOptions.ToDictionary(k => k, k => Field("", k)),
            commands
        };
    }

    internal static string Help(string prefix)
    {
        var lines = Commands.Where(x => prefix == "" || x.Key == prefix || x.Key.StartsWith(prefix + " ", StringComparison.Ordinal))
            .Select(x =>
            {
                var positionals = string.Concat(x.Value.Parameters.Select(k => k.EndsWith('?') ? $" [{k[..^1]}]" : $" <{k}>"));
                var options = string.Join(' ', x.Value.Fields.Select(k => "--" + k));
                return $"  {x.Key}{positionals}  {x.Value.Summary}" + (options.Length > 0 ? $"  {options}" : "");
            }).ToArray();
        if (lines.Length == 0) throw new CliError("未知命令，请运行 worklog --help");
        return "Worklog   本地任务、日志与提醒\n" +
            "worklog <对象> <操作> [ID] [--选项 值] [--json]\n" +
            "worklog schema [对象] [操作]    查询字段和枚举值\n\n" +
            string.Join('\n', lines) +
            "\n\n--input - 读取 UTF-8 JSON。单条命令传对象，batch 传数组。也可将 - 换成文件路径。" +
            "\n写操作支持 --dry-run、--if-version 和 --request-id。";
    }
}
