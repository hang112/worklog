using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Worklog.Core;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

internal sealed partial class MainWindow
{
    void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (popup.IsOpen) popup.IsOpen = false;
            else if (timerPanel.Options.IsOpen) timerPanel.Options.IsOpen = false;
            else if (TimersExpanded) CollapseTimers();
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
            if (view is "todo" or "doing") args["status"] = view;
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
        headerContent.Child = new Border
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
    bool editingProgress, refreshRows;
    void DrawRows()
    {
        // Background refreshes (including the minute tick) must not replace an active editor.
        if (editingProgress) { refreshRows = true; return; }
        refreshRows = false;
        bool Filter(TaskItem t) => Match(t, view) && (query == "" ||
            string.Join(' ', t.Title, t.Description, t.Project, t.Id).Contains(query, StringComparison.OrdinalIgnoreCase));
        if (draggingTask) return;
        pendingRow = null;
        var displayed = Store.OrderedTasks(state).Where(Filter).ToList();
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
    const int TaskHeadingHeight = 28;
    int RowHeight(TaskItem task) => currentUpdates.TryGetValue(task.Id, out var updates)
        ? TaskHeadingHeight + ProgressRow.Height * updates.Length : TaskRowHeight;

    FrameworkElement MakeRow(TaskItem t)
    {
        var line = GridOf(22, -1, 32, 40);
        line.Height = RowHeight(t); line.Margin = new Thickness(9, 0, 9, 0); line.Tag = t.Id;
        line.Background = Brushes.Transparent;
        var divider = new Border { Background = B("#292B30"), Height = 1, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        Grid.SetColumnSpan(divider, 3); Panel.SetZIndex(divider, -1); Place(line, 1, divider);
        if (currentUpdates.TryGetValue(t.Id, out var updates))
        {
            line.RowDefinitions.Add(new() { Height = new GridLength(TaskHeadingHeight) });
            line.RowDefinitions.Add(new());
            Grid.SetRow(divider, 1);
            var list = new StackPanel();
            foreach (var entry in updates)
            {
                var time = DateTimeOffset.FromUnixTimeMilliseconds(entry.CreatedAt).LocalDateTime;
                string stamp = time.ToString(time.Date == DateTime.Today ? "HH:mm" : "MM-dd", CultureInfo.InvariantCulture);
                var open = Btn(Text(stamp, 10.5, Muted), "查看进展 · " + t.Title,
                    () => ActionSafe(() => Editors.TaskHistory(this, store, t.Id, entry.Completed)), 40, ProgressRow.Height);
                AutomationProperties.SetAutomationId(open, "History_" + entry.Id);
                list.Children.Add(ProgressRow.Create(entry, store, ActionSafe,
                    () => ActionSafe(() => ProgressRow.SetCompleted(store, entry, !entry.Completed)), open, compact: true,
                    editingChanged: active =>
                    {
                        editingProgress = active;
                        line.Height = active ? double.NaN : TaskHeadingHeight + updates.Length * ProgressRow.Height;
                    }));
            }
            Grid.SetRow(list, 1); Grid.SetColumnSpan(list, 4); Place(line, 0, list);
        }
        string tone = Tone(t.Status);
        bool done = t.Status == "done";
        var status = Glyph(t.Status, tone, 14);
        status.IsHitTestVisible = false;
        status.HorizontalAlignment = HorizontalAlignment.Left;
        Place(line, 0, Gap(status, 2));
        var name = Text(t.Title, 12.5, done ? Muted : "#E1E3E8");
        if (done) name.TextDecorations = TextDecorations.Strikethrough;
        var label = Btn(name, t.Title + (!string.IsNullOrWhiteSpace(t.Description) ? "\n" + t.Description : ""), () => ActionSafe(() => Editors.TaskForm(this, store, t.Id)), height: 28);
        AutomationProperties.SetItemStatus(label, Store.StatusNames[t.Status]);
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
        var more = Btn(Glyph("more", Muted, 13), "任务操作", () => ItemMenu(line, t), 18, 21);
        more.HorizontalAlignment = HorizontalAlignment.Right; more.Visibility = Visibility.Collapsed; Place(line, 1, more);
        void Hover(bool on)
        {
            on &= !draggingTask;
            line.Background = on ? B("#25262B") : Brushes.Transparent;
            label.Margin = on ? new Thickness(0, 0, 19, 0) : new Thickness();
            more.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
        line.MouseEnter += (_, _) => Hover(true);
        line.MouseLeave += (_, _) => Hover(false);
        line.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // Progress selection and completion must never initiate a task reorder.
            if (updates != null && e.GetPosition(line).Y >= TaskHeadingHeight) return;
            PrepareTaskDrag(line, e.GetPosition(scroll));
        };
        line.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (Keyboard.FocusedElement is ProgressRow.Editor field && field.IsMouseOver) return;
            e.Handled = true;
            ItemMenu(line, t);
        };
        return line;
    }
    void Patch(TaskItem t, string key, string value)
    {
        var a = new Dictionary<string, string> { { key, value } };
        if (key == "progress" && t.Status == "done" && value != "100") a["status"] = t.PrevStatus;
        store.Execute("task update", t.Id, a, ifVersion: t.Version);
    }
}
