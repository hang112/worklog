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
using System.Windows.Threading;
using Worklog.Core;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

internal sealed partial class MainWindow
{
    void DrawHeader()
    {
        editing = false; query = "";
        var tools = GridOf(23, -1, 25, 25, 25, 25, 27);
        var mark = Mark("w", "#E7622F", 20);
        mark.HorizontalAlignment = HorizontalAlignment.Left;
        mark.Cursor = Cursors.SizeAll; mark.ToolTip = "Worklog · 拖动窗口";
        Place(tools, 0, mark);
        var title = Text(view == "all" ? "当前任务" : labels[filters.IndexOf(view)], 13, Ink, true);
        count = Text("0", 10.5, "#B9BDCA", true);
        var badge = new Border
        {
            Background = B("#35363E"),
            CornerRadius = new CornerRadius(5),
            Height = 16,
            Padding = new Thickness(4, 0, 4, 0),
            Child = count,
            VerticalAlignment = VerticalAlignment.Center
        };
        var filter = Btn(Row(title, Gap(badge, 5, 4), Glyph("down", Muted, 12)), "任务筛选", () => ViewMenu(), height: 28);
        filter.HorizontalContentAlignment = HorizontalAlignment.Left;
        Place(tools, 1, filter);
        var actions = new (string Icon, string Tip, Action Run)[]{
            ("search","搜索 · Ctrl K",()=>Input(false)),
            ("notes","便签 · B 新建",()=>Editors.Notes(this,store)),
            ("logs","工作日志 · L 记录",()=>Editors.Logs(this,store)),
            ("more","更多",More)
        };
        int col = 2;
        foreach (var (glyph, tip, run) in actions) Place(tools, col++, Btn(Glyph(glyph, "#B3B5C1"), tip, () => ActionSafe(run), 24));
        Place(tools, 6, Gap(Btn(Mark("plus", "#E96A39", 22), "新建任务 · N", QuickAdd, 23), 3));
        header.Child = tools;
    }
    void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (popup.IsOpen) popup.IsOpen = false;
            else if (editing) { DrawHeader(); DrawRows(); }
            else if (view != "all") SetView("all");
            else Conceal();
            e.Handled = true; return;
        }
        if (e.OriginalSource is TextBox || popup.IsOpen) return;
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) Input(false);
        else if (Keyboard.Modifiers == ModifierKeys.None)
        {
            if (e.Key == Key.N) QuickAdd();
            else if (e.Key == Key.L) ActionSafe(() => Editors.LogForm(this, store));
            else if (e.Key == Key.B) ActionSafe(() => Editors.NoteForm(this, store));
            else return;
        }
        else return;
        e.Handled = true;
    }
    void QuickAdd() => Input(true);
    void Input(bool adding)
    {
        editing = true; query = "";
        string hint = adding ? "任务名称，回车创建" : "搜索任务";
        var field = new TextBox
        {
            FontSize = 12.5,
            Height = 27,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = B(Ink),
            CaretBrush = B(Ink),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(field, hint);
        var box = GridOf(20, -1, 25, 25);
        Place(box, 0, Glyph(adding ? "plus" : "search", Accent, 15));
        var placeholder = Text(hint, 12, "#858996"); placeholder.IsHitTestVisible = false;
        Place(box, 1, Gap(new Grid { Children = { placeholder, field } }, 3));
        void Reset() { DrawHeader(); DrawRows(); Focus(); }
        void Submit()
        {
            if (!adding) { Reset(); return; }
            var value = field.Text.Trim();
            if (value.Length == 0) { field.Focus(); return; }
            var args = new Dictionary<string, string> { { "title", value } };
            if (view is "todo" or "doing" or "waiting" or "tracking") args["status"] = view;
            if (view == "today") args["due"] = DateTime.Today.ToString("yyyy-MM-dd") + "T18:00";
            var created = (TaskItem)store.Execute("task add", null, args);
            if (view is "done" or "late") view = "all";
            Reload(); Reset();
            foreach (FrameworkElement row in rows.Children) if (Equals(row.Tag, created.Id)) row.BringIntoView();
        }
        if (adding) Place(box, 2, Btn(Glyph("more"), "详细设置", () => ActionSafe(() =>
        {
            string value = field.Text; Reset(); Editors.TaskForm(this, store, initialTitle: value);
        }), 24));
        else Place(box, 2, Btn(Glyph("close"), "关闭搜索", Reset, 24));
        Place(box, 3, Btn(Glyph(adding ? "check" : "search", Accent), "确定", () => ActionSafe(Submit), 24));
        field.TextChanged += (_, _) =>
        {
            placeholder.Visibility = field.Text == "" ? Visibility.Visible : Visibility.Hidden;
            if (!adding) { query = field.Text.Trim(); DrawRows(); scroll.ScrollToTop(); }
        };
        field.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; if (adding) ActionSafe(Submit); else if (rows.Children.Count == 1 && rows.Children[0] is FrameworkElement { Tag: string id }) ActionSafe(() => Editors.TaskForm(this, store, id)); }
        };
        header.Child = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(5, 0, 2, 0),
            Height = 31,
            Background = B("#2B2D34"),
            BorderBrush = B("#51525D"),
            BorderThickness = new Thickness(1),
            Child = box
        };
        DrawRows(); Dispatcher.BeginInvoke(new Action(() => field.Focus()), DispatcherPriority.Input);
    }
    void SetView(string key) { view = key; DrawHeader(); DrawRows(); scroll.ScrollToTop(); }
    static bool Match(TaskItem t, string key) => key switch
    {
        "all" => t.Status != "done",
        "late" => t.Status != "done" && t.Due != "" && Store.ParseTime(t.Due) < Store.Now,
        "today" => t.Status != "done" && t.Due.StartsWith(DateTime.Today.ToString("yyyy-MM-dd")),
        _ => t.Status == key
    };
    void DrawRows()
    {
        bool Filter(TaskItem t) => Match(t, view) && (query == "" ||
            string.Join(' ', t.Title, t.Description, t.Project, t.Id).Contains(query, StringComparison.OrdinalIgnoreCase));
        var tasks = state.Tasks.Where(Filter);
        static string Due(TaskItem t) => t.Due.Length > 0 ? t.Due : "9999";
        var displayed = (view == "done" ? tasks.OrderByDescending(t => t.CompletedAt) : sort switch
        {
            "due" => tasks.OrderBy(Due),
            "status" => tasks.OrderBy(t => t.Status).ThenBy(Due),
            "progress" => tasks.OrderByDescending(t => t.Progress),
            "recent" => tasks.OrderByDescending(t => t.UpdatedAt),
            _ => tasks.OrderBy(t => t.Priority).ThenBy(Due).ThenByDescending(t => t.CreatedAt)
        }).ToList();
        count.Text = displayed.Count.ToString(CultureInfo.InvariantCulture);
        rows.Children.Clear();
        if (displayed.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(0, 92, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            var caption = Text(query != "" ? "未找到任务" : view == "all" ? "暂无任务" : "没有匹配的任务", 12.5, Muted);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(Gap(Glyph(query == "" ? "done" : "search", "#676D7C", 28), b: 12));
            empty.Children.Add(caption);
            if (query == "" && view == "all") empty.Children.Add(Gap(Btn(Row(Glyph("plus", Accent, 14), Gap(Text("新建任务", 12, Accent), 4)), "新建任务", QuickAdd, 94), t: 10));
            rows.Children.Add(empty); return;
        }
        foreach (var t in displayed) rows.Children.Add(MakeRow(t));
    }
    FrameworkElement MakeRow(TaskItem t)
    {
        var line = GridOf(22, -1, 29, 39, 45);
        line.Height = 32; line.Margin = new Thickness(9, 0, 9, 0); line.Tag = t.Id;
        line.Background = Brushes.Transparent;
        var divider = new Border { Background = B("#292B30"), Height = 1, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        Grid.SetColumnSpan(divider, 4); Place(line, 1, divider);
        string tone = Tone(t.Status);
        bool done = t.Status == "done";
        var st = Btn(Glyph(t.Status, tone, 14), Store.StatusNames[t.Status] + " · " + (done ? "重新打开" : "完结"), () => ActionSafe(() =>
        {
            var saved = (TaskItem)store.Execute(done ? "task reopen" : "task done", t.Id, new(), ifVersion: t.Version);
            if (!done) Flash("任务已完结", () => store.Execute("task reopen", saved.Id, new(), ifVersion: saved.Version));
        }), 18, 23);
        st.HorizontalAlignment = HorizontalAlignment.Left;
        st.MouseEnter += (_, _) => st.Content = Glyph("check", Accent, 15);
        st.MouseLeave += (_, _) => st.Content = Glyph(t.Status, tone, 14);
        Place(line, 0, st);
        var name = Text(t.Title, 12.5, done ? Muted : "#E1E3E8");
        if (done) name.TextDecorations = TextDecorations.Strikethrough;
        var label = Btn(name, t.Title + (!string.IsNullOrWhiteSpace(t.Description) ? "\n" + t.Description : ""), () => ActionSafe(() => Editors.TaskForm(this, store, t.Id)), height: 28);
        label.HorizontalContentAlignment = HorizontalAlignment.Stretch; label.Padding = new Thickness(0, 0, 3, 0);
        Place(line, 1, label);
        Place(line, 2, Btn(PriorityPill(t.Priority), "优先级", () => Choice(line, ["P0", "P1", "P2", "P3"], t.Priority, k => Patch(t, "priority", k)), 28, 27));
        var number = Text(t.Progress + "%", 11.5, "#B8BCC6"); number.HorizontalAlignment = HorizontalAlignment.Center;
        var meter = new Border
        {
            Height = 2,
            Width = 24,
            Background = B("#3B3E46"),
            CornerRadius = new CornerRadius(1),
            Child = new Border { Height = 2, Width = 24 * t.Progress / 100.0, CornerRadius = new CornerRadius(1), Background = B(tone), HorizontalAlignment = HorizontalAlignment.Left }
        };
        var progress = new StackPanel { Children = { number, Gap(meter, t: 2) } };
        Place(line, 3, Btn(progress, "修改进度", () => Progress(line, t), 36, 27));
        DateTime? deadline = done ? DateTimeOffset.FromUnixTimeMilliseconds(t.CompletedAt).LocalDateTime :
            t.Due == "" ? null : DateTime.ParseExact(t.Due, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
        var date = deadline?.Date;
        string when = deadline == null ? "—" : date == DateTime.Today ? deadline.Value.ToString("HH:mm") :
            date == DateTime.Today.AddDays(-1) ? "昨天" : date == DateTime.Today.AddDays(1) ? "明天" : deadline.Value.ToString("MM/dd", CultureInfo.InvariantCulture);
        string color = done ? Muted : deadline < DateTime.Now ? Red : date == DateTime.Today ? "#FF9A70" : Muted;
        var due = Btn(Text(when, 11.5, color), (done ? "完结时间" : "截止时间") + " · " + (deadline?.ToString("yyyy-MM-dd HH:mm") ?? "未设置"),
            () => { if (done) ActionSafe(() => Editors.TaskForm(this, store, t.Id)); else Deadline(line, t); }, 44, 25);
        due.HorizontalContentAlignment = HorizontalAlignment.Right; due.Padding = new Thickness(0, 0, 1, 0); Place(line, 4, due);
        var more = Btn(Glyph("more", Muted, 13), "任务操作", () => ItemMenu(line, t), 18, 21);
        more.HorizontalAlignment = HorizontalAlignment.Right; more.Visibility = Visibility.Collapsed; Place(line, 1, more);
        line.MouseEnter += (_, _) => { line.Background = B("#25262B"); label.Margin = new Thickness(0, 0, 19, 0); more.Visibility = Visibility.Visible; };
        line.MouseLeave += (_, _) => { line.Background = Brushes.Transparent; label.Margin = new Thickness(); more.Visibility = Visibility.Collapsed; };
        line.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; ItemMenu(line, t); };
        return line;
    }
    void Patch(TaskItem t, string key, string value)
    {
        var a = new Dictionary<string, string> { { key, value } };
        if (key == "progress" && t.Status == "done" && value != "100") a["status"] = t.PrevStatus;
        store.Execute("task update", t.Id, a, ifVersion: t.Version);
    }
}
