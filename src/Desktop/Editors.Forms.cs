using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Worklog.Core;

namespace Worklog.Desktop;

internal static partial class Editors
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static string DateArgument(Field field, bool optional = false)
    {
        var raw = field.Value.Replace('T', ' ').Replace('/', '-');
        if (raw.Length == 0 && optional) return "";
        if (DateTime.TryParseExact(raw, ["yyyy-M-d", "M-d"], Invariant, DateTimeStyles.None, out var day))
            raw = day.ToString("yyyy-MM-dd", Invariant) + " 18:00";
        if (!DateTime.TryParseExact(raw, ["yyyy-M-d H:mm", "M-d H:mm", "H:mm"], Invariant,
            DateTimeStyles.AllowWhiteSpaces, out var date))
        {
            field.Box.Focus();
            throw new ArgumentException("请填写日期和时间，例如 " + DateTime.Now.AddDays(1).ToString("yyyy-MM-dd HH:mm", Invariant));
        }
        return date.ToString("yyyy-MM-ddTHH:mm", Invariant);
    }

    private static void Remove(Dialog form, Store store, string kind, string id, long version, string prompt)
        => form.Remove(() => store.Execute(kind + " delete", id, new() { ["yes"] = "true" }, ifVersion: version), prompt);

    public static void TaskForm(Window owner, Store store, string? id = null, string? noteId = null, string? initialTitle = null)
    {
        var state = store.Snapshot();
        var task = state.Tasks.FirstOrDefault(t => t.Id == id);
        if (id != null && task == null) throw new ArgumentException("任务已不存在。");
        var note = state.Notes.FirstOrDefault(n => n.Id == noteId);
        string? fromNote = note?.Title;
        if (note != null && string.IsNullOrWhiteSpace(fromNote))
            fromNote = note.Text.Trim().Split('\n')[0].Trim();

        var form = new Dialog(owner, task == null ? "新建任务" : "任务详情 · " + task.Id, 348);
        var title = new Field("任务名称", task?.Title ?? initialTitle ?? fromNote);
        var desc = new Field("简要说明", task?.Description ?? note?.Text, 58);
        var status = new Segments(task?.Status ?? "todo", ("todo", "待办"), ("doing", "进行中"),
            ("waiting", "等反馈"), ("tracking", "持续跟踪"), ("done", "已完结"));
        var priority = new Segments(task?.Priority ?? state.Config.Priority, ("P0", "P0"), ("P1", "P1"), ("P2", "P2"), ("P3", "P3"));
        var project = new Field("项目", task?.Project, hint: "项目名称（选填）");
        var due = new Field("截止时间", task?.Due.Replace('T', ' '), hint: "年-月-日 时:分");
        var progress = new Field("进度", (task?.Progress ?? 0).ToString(Invariant)) { Width = 49 };
        progress.Box.MaxLength = 3;
        progress.Box.TextAlignment = TextAlignment.Center;
        int previous = task?.PrevProgress ?? 0;
        status.Changed = () =>
        {
            if (status.Value == "done")
            {
                if (int.TryParse(progress.Value, out int p) && p is >= 0 and < 100) previous = p;
                progress.Value = "100";
            }
            else if (progress.Value == "100") progress.Value = previous.ToString(Invariant);
        };
        progress.Box.TextChanged += (_, _) =>
        {
            if (!int.TryParse(progress.Value, out int p)) return;
            if (p == 100) status.Choose("done");
            else if (p is >= 0 and < 100 && status.Value == "done") status.Choose("doing");
        };
        progress.Box.GotKeyboardFocus += (_, _) => progress.Box.SelectAll();
        void Day(int delta)
        {
            var clock = DateTime.TryParse(due.Value, Invariant, DateTimeStyles.None, out var old)
                ? old.ToString("HH:mm", Invariant) : "18:00";
            due.Value = DateTime.Today.AddDays(delta).ToString("yyyy-MM-dd ", Invariant) + clock;
        }
        var quick = new UniformGrid { Rows = 1, Columns = 4 };
        foreach (var p in new[] { 0, 25, 50, 75 })
        {
            var b = Btn(p + "%", () => progress.Value = p.ToString(Invariant));
            b.Margin = new Thickness(0, 0, 4, 0);
            b.Tag = p;
            quick.Children.Add(b);
        }
        void SelectProgress()
        {
            bool valid = int.TryParse(progress.Value, out int current);
            foreach (Button b in quick.Children) SetSelected(b, valid && (int)b.Tag == current);
        }
        progress.Box.TextChanged += (_, _) => SelectProgress();
        SelectProgress();
        form.Add(title);
        form.Add(desc);
        form.Add(status, "状态");
        form.Add(priority, "优先级");
        form.Add(Row(quick, progress, Label("%", Muted)), "完成进度");
        form.Add(project);
        form.Add(Row(due, Btn("今天", () => Day(0)), Btn("明天", () => Day(1)), Btn("清除", () => due.Value = "")), "截止时间");

        var follow = new Field("跟进记录", height: 51, hint: "补充进展，保存时写入工作日志");
        void Save()
        {
            if (title.Value.Length == 0) { title.Box.Focus(); throw new ArgumentException("请填写任务名称。"); }
            if (!int.TryParse(progress.Value, out int p) || p < 0 || p > 100)
            {
                progress.Box.Focus();
                throw new ArgumentException("进度应为 0 到 100 之间的整数。");
            }
            var args = new Dictionary<string, string>
            {
                ["title"] = title.Value,
                ["description"] = desc.Value,
                ["project"] = project.Value,
                ["status"] = status.Value,
                ["progress"] = p.ToString(Invariant),
                ["priority"] = priority.Value,
                ["due"] = DateArgument(due, true)
            };
            if (follow.Value.Length > 0) args["follow"] = follow.Value;
            store.Execute(task == null ? "task add" : "task update", id, args, ifVersion: task?.Version);
        }

        bool remind = false;
        if (task != null)
        {
            form.Add(follow, "跟进记录");
            var items = new StackPanel();
            foreach (var log in state.Logs.Where(l => l.TaskId == task.Id).OrderByDescending(l => l.CreatedAt))
            {
                var time = DateTimeOffset.FromUnixTimeMilliseconds(log.CreatedAt).ToLocalTime().ToString("MM-dd HH:mm", Invariant);
                var text = Label(time + "  " + log.Text, Muted, 11.5);
                text.TextWrapping = TextWrapping.Wrap;
                text.Margin = new Thickness(0, 0, 0, 4);
                items.Children.Add(text);
            }
            if (items.Children.Count > 0)
                form.Add(new ScrollViewer { MaxHeight = 81, Content = items, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
            Remove(form, store, "task", task.Id, task.Version, "移除这条任务？已关联的日志和提醒会保留。");
            form.Extra("保存并提醒", () => { Save(); remind = true; form.Close(); });
        }
        form.ShowEditor(title.Box, task == null ? "创建" : "保存", Save);
        if (remind) TimerForm(owner, store, id);
    }

    private sealed class TaskLink
    {
        public string Id { get; private set; }
        public Button Control { get; }

        public TaskLink(Window owner, State state, string? taskId)
        {
            Id = state.Tasks.Any(t => t.Id == taskId) ? taskId! : "";
            Control = Btn("", null);
            Control.Click += (_, _) => Pick();
            Control.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Control.Height = 31;
            void Set(string id)
            {
                Id = id;
                var name = state.Tasks.FirstOrDefault(t => t.Id == id)?.Title ?? "不关联任务";
                Control.Content = Row(Label(name, id == "" ? Muted : Ink), Label("⌄", Muted));
                AutomationProperties.SetName(Control, "关联任务 " + name);
            }
            Set(Id);

            void Pick()
            {
                var picker = new Dialog(owner, "关联任务", 300);
                var search = new Field("搜索任务");
                var items = new StackPanel();
                picker.Add(search);
                var unlinked = Btn("不关联任务", () => { Set(""); picker.Close(); });
                SetSelected(unlinked, Id == "");
                picker.Add(unlinked);
                picker.Add(items);
                void Refresh()
                {
                    items.Children.Clear();
                    foreach (var t in state.Tasks.Where(t => (t.Id + " " + t.Title).Contains(search.Value, StringComparison.OrdinalIgnoreCase))
                                 .OrderBy(t => t.Status == "done"))
                    {
                        var b = Btn("", () => { Set(t.Id); picker.Close(); });
                        SetSelected(b, Id == t.Id);
                        b.Content = Label(t.Title + (t.Status == "done" ? " · 已完结" : ""), Id == t.Id ? Accent : Ink);
                        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                        AutomationProperties.SetName(b, t.Id + " · " + t.Title);
                        b.Margin = new Thickness(0, 0, 0, 4);
                        items.Children.Add(b);
                    }
                    if (items.Children.Count == 0) items.Children.Add(Label("没有匹配的任务", Muted));
                }
                Refresh();
                search.Box.TextChanged += (_, _) => Refresh();
                search.Box.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter && items.Children[0] is Button b)
                    {
                        e.Handled = true;
                        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                };
                picker.Loaded += (_, _) => search.Box.Focus();
                picker.ShowDialog();
            }
        }
    }

    public static void LogForm(Window owner, Store store, string? id = null, string? taskId = null)
    {
        var state = store.Snapshot();
        var log = state.Logs.FirstOrDefault(l => l.Id == id);
        if (id != null && log == null) throw new ArgumentException("日志已不存在。");
        bool automatic = log?.Kind == "auto";
        var form = new Dialog(owner, automatic ? "任务动态" : log == null ? "记工作日志" : "编辑日志");
        if (log != null) Remove(form, store, "log", log.Id, log.Version, "删除这条日志？关联任务不会被删除。");
        var timestamp = (log == null ? DateTimeOffset.Now : DateTimeOffset.FromUnixTimeMilliseconds(log.CreatedAt).ToLocalTime())
            .ToString("yyyy-MM-dd HH:mm", Invariant);
        var text = new Field("记录内容", log?.Text, 155, "今天的进展、反馈或下一步行动…");
        form.Add(text);
        if (automatic)
        {
            text.Box.IsReadOnly = true;
            form.Add(Label(timestamp, Muted));
            var task = state.Tasks.FirstOrDefault(t => t.Id == log?.TaskId);
            if (task != null) form.Add(Label(task.Title, Muted));
            form.ShowEditor(null, "完成", () => { });
            return;
        }
        var link = new TaskLink(form, state, log?.TaskId ?? taskId);
        if (state.Tasks.Count > 0) form.Add(link.Control, "关联任务");
        var when = new Field("记录时间", timestamp);
        form.Add(when, "记录时间");
        form.ShowEditor(text.Box, "保存", () =>
        {
            var args = new Dictionary<string, string> { ["text"] = text.Value, ["task"] = link.Id };
            if (timestamp != when.Value) args["at"] = DateArgument(when);
            store.Execute(log == null ? "log add" : "log update", id, args, ifVersion: log?.Version);
        });
    }

    public static void NoteForm(Window owner, Store store, string? id = null)
    {
        var note = store.Snapshot().Notes.FirstOrDefault(n => n.Id == id);
        if (id != null && note == null) throw new ArgumentException("便签已不存在。");
        var form = new Dialog(owner, note == null ? "新建便签" : "编辑便签", 317);
        var title = new Field("便签标题", note?.Title, hint: "标题（选填）");
        var text = new Field("便签正文", note?.Text, 188, "随手记点什么…");
        form.Add(title);
        form.Add(text);
        string color = note?.Color ?? "yellow";
        bool pinned = note?.Pinned ?? false;
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        void Choose(string value)
        {
            color = value;
            foreach (Button b in swatches.Children)
            {
                bool selected = (string)b.Tag == color;
                b.Content = selected ? "✓" : "";
                AutomationProperties.SetItemStatus(b, selected ? "已选" : "未选");
            }
        }
        foreach (var (value, name, hex) in new[] { ("yellow","杏黄","#F3CB7F"), ("green","薄荷","#80CDB3"),
                     ("blue","雾蓝","#8EBBF1"), ("pink","樱粉","#EEA2B7"), ("purple","淡紫","#BAA7E8") })
        {
            var b = Btn("", () => Choose(value));
            b.Background = Paint(hex);
            b.Foreground = PanelBg;
            b.MinHeight = b.Width = 21;
            b.Padding = new Thickness(0);
            b.Margin = new Thickness(0, 0, 7, 0);
            b.Tag = value;
            AutomationProperties.SetName(b, name);
            swatches.Children.Add(b);
        }
        Choose(color);
        var pin = Btn("", null);
        void Pin()
        {
            pin.Content = pinned ? "已置顶" : "置顶";
            SetSelected(pin, pinned);
            AutomationProperties.SetName(pin, pinned ? "取消置顶" : "置顶便签");
        }
        pin.Click += (_, _) => { pinned = !pinned; Pin(); };
        Pin();
        form.Add(Row(swatches, pin));
        void Save() => store.Execute(note == null ? "note add" : "note update", id,
            new() { ["title"] = title.Value, ["text"] = text.Value, ["color"] = color, ["pinned"] = pinned ? "true" : "false" },
            ifVersion: note?.Version);
        bool convert = false;
        if (note != null)
        {
            Remove(form, store, "note", note.Id, note.Version, "确认删除这条便签？");
            form.Extra("转为任务", () => { Save(); convert = true; form.Close(); });
        }
        form.ShowEditor(note == null ? text.Box : title.Box, "保存", Save);
        if (convert) TaskForm(owner, store, noteId: id);
    }
}
