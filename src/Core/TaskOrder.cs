namespace Worklog.Core;

public sealed partial class Store
{
    static string ValidateSort(string sort) =>
        EnumValue(sort, "priority", "manual", "due", "status", "progress", "recent");

    // The UI, command line and first drag all start from the same order. Storing
    // IDs in metadata leaves task versions, timestamps and progress logs alone.
    public static List<TaskItem> OrderedTasks(State s, string? sort = null)
    {
        sort = ValidateSort(sort ?? s.Config.TaskSort);
        if (sort == "manual" && s.TaskOrder.Count > 0)
        {
            var index = s.TaskOrder.Select((id, i) => (id, i)).ToDictionary(pair => pair.id, pair => pair.i);
            return s.Tasks.OrderBy(t => index.GetValueOrDefault(t.Id, int.MaxValue))
                .ThenBy(t => t.CreatedAt).ThenBy(t => t.Id, StringComparer.Ordinal).ToList();
        }

        static string Due(TaskItem t) => t.Due.Length == 0 ? "9999" : t.Due;
        var active = s.Tasks.Where(t => t.Status != "done");
        var sorted = sort switch
        {
            "due" => active.OrderBy(Due),
            "status" => active.OrderBy(t => t.Status).ThenBy(Due),
            "progress" => active.OrderByDescending(t => t.Progress),
            "recent" => active.OrderByDescending(t => t.UpdatedAt),
            _ => active.OrderBy(t => t.Priority).ThenBy(Due).ThenByDescending(t => t.CreatedAt)
        };
        return sorted.Concat(s.Tasks.Where(t => t.Status == "done").OrderByDescending(t => t.CompletedAt)).ToList();
    }

    static void SetTaskSort(State s, string sort)
    {
        if (sort == "manual" && s.TaskOrder.Count == 0)
            s.TaskOrder = OrderedTasks(s).Select(t => t.Id).ToList();
        s.Config.TaskSort = ValidateSort(sort);
    }

    static object MoveTask(State s, TaskItem task, Dictionary<string, string> args)
    {
        bool before = args.TryGetValue("before", out var left);
        if (before == args.TryGetValue("after", out var right))
            throw Invalid("请指定 before 或 after 中的一项");
        var anchor = Need(before ? left : right, before ? "before" : "after");
        if (anchor == task.Id) throw Invalid("不能移到任务自身的前后");
        var target = s.Tasks.Find(t => t.Id == anchor) ?? throw Missing(anchor);
        bool done = task.Status == "done";
        if ((target.Status == "done") != done) throw Conflict("只能在同一任务列表内排序");

        var all = OrderedTasks(s);
        var group = all.Where(t => (t.Status == "done") == done).Select(t => t.Id).ToList();
        // Desktop filters supply the visible IDs, so hidden positions stay fixed.
        var visible = args.TryGetValue("visible", out var ids) ? ids.Split(',').ToHashSet() : group.ToHashSet();
        var moved = group.Where(visible.Contains).ToList();
        if (visible.Count != moved.Count || !visible.Contains(anchor) || !moved.Remove(task.Id))
            throw Conflict("任务列表已变化，请重新拖动");
        moved.Insert(moved.IndexOf(anchor) + (before ? 0 : 1), task.Id);
        int i = 0;
        s.TaskOrder = all.Select(t => visible.Contains(t.Id) ? moved[i++] : t.Id).ToList();
        s.Config.TaskSort = "manual";
        return new { id = task.Id, before = left, after = right, sort = s.Config.TaskSort, revision = s.Revision + 1 };
    }
}
