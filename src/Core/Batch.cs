using System.Text.Json;

namespace Worklog.Core;

public sealed partial class Store
{
    // All items run against the same uncommitted state. Freeze each response
    // before the next item has a chance to change its records.
    private static List<JsonElement> Batch(State s, string payload, out bool writes)
    {
        writes = false;
        using var doc = JsonDocument.Parse(payload);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() is < 1 or > 500)
            throw Invalid("批量请求必须包含 1 至 500 项");
        var results = new List<JsonElement>();
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            try
            {
                if (row.ValueKind != JsonValueKind.Object) throw Invalid("每个操作必须是 JSON 对象");
                Dictionary<string, string> values = new(StringComparer.Ordinal);
                foreach (var p in row.EnumerateObject())
                {
                    string value = p.Value.ValueKind switch
                    {
                        JsonValueKind.String => p.Value.GetString()!,
                        JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number => p.Value.GetRawText(),
                        _ => throw Invalid("参数应是字符串、整数或布尔值")
                    };
                    if (!values.TryAdd(p.Name, value)) throw Invalid("参数重复");
                }
                values.Remove("command", out var name);
                values.Remove("id", out var id);
                var parts = Need(name, "command").Split(' ');
                if (parts.Length != 2 || parts[0] is not ("task" or "note" or "log" or "timer") || parts[1] == "export")
                    throw Invalid("批量命令仅支持任务、便签、日志和定时器操作");
                if (parts[1] is "add" or "list" && id != null) throw Invalid("该操作不接受 ID");
                if (parts[1] is not ("list" or "show")) writes = true;
                var item = Dispatch(s, parts[0], parts[1], id, values);
                results.Add(JsonSerializer.SerializeToElement(item, Json));
            }
            catch (WorklogException e)
            {
                throw new WorklogException(e.Code, $"批量操作第 {results.Count + 1} 项失败，整批已取消。{e.Message}");
            }
        }
        return results;
    }
}