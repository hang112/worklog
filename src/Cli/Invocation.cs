using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Worklog.Cli;

internal sealed class CliError(string message, string code = "INVALID_ARGUMENT") : Exception(message)
{
    public string Code { get; } = code;
}

internal sealed class Invocation
{
    public string Name { get; private set; } = "";
    public string? Id { get; private set; }
    public Dictionary<string, string> Options { get; } = new();
    public bool DryRun { get; private set; }
    public string? RequestId { get; private set; }
    public long? IfVersion { get; private set; }
    public bool AsJson { get; private set; }
    public bool IsHelp { get; private set; }
    public bool IsSchema { get; private set; }
    public bool BatchStartsTimers { get; private set; }
    public string? OutputFile { get; private set; }

    private bool stdinConsumed;
    private string ReadFile(string path)
    {
        if (path.Length == 0) throw new CliError("请填写文件路径或使用 - 读取标准输入");
        if (path != "-") return File.ReadAllText(path, new UTF8Encoding(false, true));
        if (stdinConsumed) throw new CliError("同一条命令只能读取一次标准输入");
        if (!Console.IsInputRedirected) throw new CliError("请通过管道传入 UTF-8 JSON");
        stdinConsumed = true;
        return Console.In.ReadToEnd().TrimStart('\uFEFF');
    }

    private void Put(string key, string value)
    {
        if (key.Length == 0 || !Options.TryAdd(key, value))
            throw new CliError("选项名称为空或重复。请检查命令行和输入 JSON");
    }

    private void ReadInput(string path, List<string> words)
    {
        using var json = JsonDocument.Parse(ReadFile(path));
        if (json.RootElement.ValueKind != JsonValueKind.Object)
            throw new CliError("--input 需要一个 JSON 对象");
        var keys = new HashSet<string>();
        foreach (var property in json.RootElement.EnumerateObject())
        {
            var key = property.Name switch
            {
                "dryRun" => "dry-run",
                "ifVersion" => "if-version",
                "requestId" => "request-id",
                _ => property.Name
            };
            if (!keys.Add(key) || key is "input" or "help")
                throw new CliError("输入 JSON 包含重复或保留字段");
            var node = property.Value;
            if (key == "command")
            {
                if (words.Count != 0 || node.ValueKind != JsonValueKind.String)
                    throw new CliError("command 应为字符串，且不能与命令行指定的操作并用");
                words.AddRange(node.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            }
            else if (Catalog.Switches.Contains(key))
            {
                if (node.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || Options.ContainsKey(key))
                    throw new CliError($"字段 {key} 需要布尔值，且不能重复指定");
                Put(key, node.GetRawText());
            }
            else
            {
                Put(key, node.ValueKind switch
                {
                    JsonValueKind.String => node.GetString()!,
                    JsonValueKind.Number when key is "progress" or "seconds" or "if-version" or "id" or "value"
                        => node.GetRawText(),
                    JsonValueKind.True or JsonValueKind.False when key is "pinned" or "completed" or "value"
                        => node.GetRawText(),
                    JsonValueKind.Array when key == "ids" && node.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number)
                        => string.Join(',', node.EnumerateArray().Select(v => v.GetRawText())),
                    _ => throw new CliError("字段类型不正确，请用 worklog schema 查询可用类型")
                });
            }
        }
    }

    private static void CheckMoveTarget(string? id, string? before, string? after, string prefix = "")
    {
        var target = before ?? after;
        if ((before != null && after != null) || string.IsNullOrWhiteSpace(target))
            throw new CliError(prefix + "请用 before 或 after 指定一个目标任务 ID");
        if (target == id)
            throw new CliError(prefix + "移动目标不能是任务自身");
    }

    // Validate the command envelope before Core executes the batch in one transaction.
    private void ReadBatch(string path)
    {
        string payload = ReadFile(path);
        using var document = JsonDocument.Parse(payload);
        var items = document.RootElement;
        if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() is < 1 or > 500)
            throw new CliError("batch 输入必须是包含 1 到 500 个命令对象的 JSON 数组");
        int number = 0;
        foreach (var item in items.EnumerateArray())
        {
            ++number;
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("command", out var command) || command.ValueKind != JsonValueKind.String ||
                command.GetString() is not string name || !Catalog.Commands.TryGetValue(name, out var spec) ||
                !Catalog.SupportsBatch(name))
                throw new CliError($"第 {number} 项缺少 command 或不支持此批量操作");
            var seen = new HashSet<string>();
            var fields = spec.Fields;
            var parameters = spec.Parameters;
            foreach (var field in item.EnumerateObject())
            {
                string key = field.Name;
                if (!seen.Add(key) || (key != "command" && !fields.Contains(key) && !parameters.Contains(key)))
                    throw new CliError($"第 {number} 项包含重复或不支持的字段 {key}");
                bool valid = field.Value.ValueKind switch
                {
                    JsonValueKind.String => field.Value.GetString() != null && key != "yes",
                    JsonValueKind.True or JsonValueKind.False => key is "pinned" or "completed" or "yes",
                    JsonValueKind.Number => key is "progress" or "seconds",
                    _ => false
                };
                if (!valid) throw new CliError($"第 {number} 项的 {key} 类型不正确");
            }
            if (parameters.Contains("id") && !seen.Contains("id"))
                throw new CliError($"第 {number} 项缺少 id");
            if (name == "task move")
                CheckMoveTarget(item.GetProperty("id").GetString(),
                    item.TryGetProperty("before", out var before) ? before.GetString() : null,
                    item.TryGetProperty("after", out var after) ? after.GetString() : null,
                    $"第 {number} 项，");
            if (name is "timer add" or "timer update" or "timer resume" or "timer snooze") BatchStartsTimers = true;
        }
        Options["payload"] = payload;
    }

    public static Invocation Parse(string[] argv)
    {
        var request = new Invocation();
        var words = new List<string>();
        for (int i = 0; i < argv.Length; i++)
        {
            var word = argv[i] == "-h" ? "--help" : argv[i];
            if (!word.StartsWith("--", StringComparison.Ordinal)) { words.Add(word); continue; }
            string[] option = word[2..].Split('=', 2);
            if (Catalog.Switches.Contains(option[0]))
            {
                if (option.Length > 1) throw new CliError($"--{option[0]} 无需附加值");
                request.Put(option[0], "true");
            }
            else if (option.Length > 1) request.Put(option[0], option[1]);
            else if (i + 1 == argv.Length || argv[i + 1].StartsWith("--", StringComparison.Ordinal))
                throw new CliError($"--{option[0]} 缺少值");
            else request.Put(option[0], argv[++i]);
        }
        request.Validate(words);
        return request;
    }

    private void Validate(List<string> words)
    {
        bool batch = words is ["batch"];
        if (!batch && Options.Remove("input", out var input))
        {
            if (words is ["quota", "connect", ..] || Options.ContainsKey("key-stdin"))
                throw new CliError("连接操作不能使用 --input，请使用 --key-stdin");
            try { ReadInput(input, words); }
            catch (InvalidOperationException)
            {
                // JsonDocument decodes escaped Unicode only when a property is read.
                throw new CliError("输入包含无效的 JSON 字符串", "INVALID_JSON");
            }
            if (words is ["quota", "connect", ..])
                throw new CliError("连接操作不能使用 --input，请使用 --key-stdin");
            if (words.Count < 2)
                throw new CliError("--input 需要完整命令，请指定对象和操作");
        }
        AsJson = Options.Remove("json", out var json) && json == "true";
        IsHelp = Options.Remove("help");
        if (words.Count > 0 && words[0] is "help" or "schema")
        {
            IsSchema = words[0] == "schema";
            IsHelp = !IsSchema;
            words.RemoveAt(0);
        }
        if (words.Count < 2 && !batch && !IsSchema && Options.Count == 0) IsHelp = true;
        if (IsSchema || IsHelp)
        {
            Name = string.Join(' ', words);
            return;
        }

        Name = string.Join(' ', words.Take(2));
        if (!Catalog.Commands.TryGetValue(Name, out var command))
            throw new CliError("未知命令，请运行 worklog --help");
        var parameters = command.Parameters;
        if (words.Count > parameters.Length + 2) throw new CliError($"位置参数过多，请运行 worklog {Name} --help");
        for (int i = 0; i < parameters.Length; i++)
        {
            var key = parameters[i].TrimEnd('?');
            if (words.Count > i + 2) Put(key, words[i + 2]);
            if (!Options.ContainsKey(key) && !parameters[i].EndsWith('?'))
                throw new CliError("缺少参数 " + key);
        }

        if (command.Write)
        {
            DryRun = Options.Remove("dry-run", out var dryRun) && dryRun == "true";
            if (Options.Remove("request-id", out var requestId))
            {
                if (string.IsNullOrWhiteSpace(requestId)) throw new CliError("--request-id 不能为空");
                RequestId = requestId;
            }
            if (Options.Remove("if-version", out var version))
            {
                if (!long.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                    throw new CliError("--if-version 必须是非负整数");
                IfVersion = number;
            }
        }
        foreach (var key in Options.Keys)
            if (!command.Fields.Contains(key) && !parameters.Contains(key) && !parameters.Contains(key + "?"))
                throw new CliError($"不支持选项 --{key}，请运行 worklog {Name} --help");
        foreach (var key in Catalog.Switches)
            if (Options.GetValueOrDefault(key) == "false") Options.Remove(key);

        if (batch)
        {
            if (!Options.Remove("input", out var source)) throw new CliError("batch 需要 --input 路径或 --input -");
            try { ReadBatch(source); }
            catch (InvalidOperationException) { throw new CliError("输入包含无效的 JSON 字符串", "INVALID_JSON"); }
            return;
        }
        if (parameters.Length > 0 && Options.Remove(parameters[0].TrimEnd('?'), out var id))
        {
            if (string.IsNullOrWhiteSpace(id)) throw new CliError("位置参数不能为空");
            Id = id;
        }
        if (Name == "task move")
            CheckMoveTarget(Id, Options.GetValueOrDefault("before"), Options.GetValueOrDefault("after"));
        if (Name == "quota select" && ((Id != null) == Options.ContainsKey("clear")))
            throw new CliError("请指定账号 ID 列表或 --clear，二选一");
        if (Name == "quota connect")
        {
            if (!Options.Remove("key-stdin") || !Options.ContainsKey("server") || !Console.IsInputRedirected)
                throw new CliError("连接需要 --server 和 --key-stdin，请通过标准输入传入密钥");
            var key = ReadFile("-").TrimEnd('\r', '\n');
            if (string.IsNullOrWhiteSpace(key) || key.Contains('\r') || key.Contains('\n'))
                throw new CliError("标准输入应为一行有效密钥");
            Options["key"] = key;
        }
        if (Options.Remove("out", out var path))
        {
            if (string.IsNullOrWhiteSpace(path)) throw new CliError("--out 需要文件路径");
            OutputFile = Path.GetFullPath(path);
            if (File.Exists(OutputFile)) throw new CliError("输出文件已存在，请换一个文件名", "FILE_EXISTS");
        }
        if (Name == "data import")
        {
            if (!Options.Remove("in", out var source)) throw new CliError("请用 --in 指定备份路径或 -");
            Options["payload"] = ReadFile(source);
        }
    }
}
