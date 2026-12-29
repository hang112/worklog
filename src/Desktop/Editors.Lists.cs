using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Worklog.Core;

namespace Worklog.Desktop;

internal static partial class Editors
{
    public static void Notes(Window owner, Store store) => Browse(owner, store, notes: true);
    public static void Logs(Window owner, Store store) => Browse(owner, store, notes: false);

    private static void Browse(Window owner, Store store, bool notes)
    {
        var form = new Dialog(owner, notes ? "便签" : "工作日志", 336);
        var search = new Field(notes ? "搜索便签" : "搜索日志、任务或日期");
        var list = new StackPanel();
        var state = store.Snapshot();
        var scroll = new ScrollViewer
        {
            Height = Math.Clamp(notes ? state.Notes.Count * 45 : state.Logs.Count * 52 + 26, 95, 245),
            Content = list,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly,
            Padding = new Thickness(0, 0, 6, 0)
        };
        var mark = new Border
        {
            Width = 2,
            Background = Paint("#555964"),
            CornerRadius = new CornerRadius(1),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        scroll.ScrollChanged += (_, _) =>
        {
            mark.Visibility = scroll.ScrollableHeight > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (scroll.ScrollableHeight <= 0) return;
            mark.Height = Math.Max(12, scroll.ViewportHeight * scroll.ViewportHeight / scroll.ExtentHeight);
            mark.Margin = new Thickness(0, (scroll.ViewportHeight - mark.Height) * scroll.VerticalOffset / scroll.ScrollableHeight, 0, 0);
        };
        var count = Label("", Muted, 11.5);
        var filters = notes
            ? new Segments("all", ("all", "全部"), ("pin", "已置顶"))
            : new Segments("all", ("all", "全部"), ("today", "今天"), ("week", "近七天"), ("manual", "手动"));
        int limit = 50;
        Action? first = null;

        // Keep the query and scroll position intact when returning from an editor.
        void Edit(Action action) => form.Run(() =>
        {
            action();
            state = store.Snapshot();
            Draw();
        });
        void Open(string? id)
        {
            Edit(() =>
            {
                if (notes) NoteForm(form, store, id);
                else LogForm(form, store, id);
            });
        }
        void Delete(Entry entry, string summary)
        {
            var confirm = new Dialog(form, notes ? "删除便签？" : "删除日志？", 285);
            var preview = Label(Summary(summary), Muted);
            confirm.Add(preview);
            if (confirm.ShowEditor(null, "删除", () => { }))
                Edit(() => store.Execute(notes ? "note delete" : "log delete", entry.Id, new() { ["yes"] = "true" },
                    ifVersion: entry.Version));
        }

        static string Summary(string text) => text.ReplaceLineEndings(" ").Trim();
        Button EntryButton(Entry entry, string text)
        {
            var b = Btn("", () => Open(entry.Id));
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Content = Label(Summary(text));
            b.ToolTip = text.Length > 220 ? text[..220] + "…" : text;
            b.Background = PanelBg;
            b.Padding = new Thickness(0);
            AutomationProperties.SetName(b, text);
            return b;
        }
        Button DeleteButton(Entry entry, string text)
        {
            var remove = Btn("×", () => Delete(entry, text), false, Muted);
            remove.ToolTip = notes ? "删除便签" : "删除日志";
            remove.FontSize = 15;
            remove.VerticalAlignment = VerticalAlignment.Center;
            remove.Padding = new Thickness(6, 0, 6, 0);
            AutomationProperties.SetName(remove, "删除 " + entry.Id);
            return remove;
        }
        void ShowNote(Note note)
        {
            var name = Summary(note.Title.Length > 0 ? note.Title : note.Text);
            var edit = EntryButton(note, name);
            var lines = new StackPanel { Children = { Label(name) } };
            if (note.Title.Length > 0 && note.Text.Length > 0) lines.Children.Add(Label(Summary(note.Text), Muted, 11.5));
            edit.Content = new Border
            {
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(8, 0, 0, 0),
                BorderBrush = Paint(note.Color switch
                {
                    "green" => "#80CDB3",
                    "blue" => "#8EBBF1",
                    "pink" => "#EEA2B7",
                    "purple" => "#BAA7E8",
                    _ => "#F3CB7F"
                }),
                Child = lines
            };
            var pin = Btn(note.Pinned ? "已置顶" : "置顶", () => Edit(() => store.Execute("note update", note.Id,
                new() { ["pinned"] = note.Pinned ? "false" : "true" }, ifVersion: note.Version)),
                false, note.Pinned ? Accent : Muted);
            pin.ToolTip = note.Pinned ? "取消置顶" : "置顶便签";
            var row = Row(edit, pin, DeleteButton(note, name));
            row.Margin = new Thickness(0, 4, 0, 7);
            list.Children.Add(row);
        }
        void ShowLog(LogEntry log, TaskItem? task, DateTime time)
        {
            var line = new StackPanel();
            var stamp = Label(time.ToString("HH:mm", Invariant) + (log.Kind == "auto" ? "  动态" : "  手动"), Muted, 11);
            if (task == null) line.Children.Add(stamp);
            else
            {
                var link = Btn("", () => Edit(() => TaskForm(form, store, task.Id)));
                link.Content = Label(task.Title, Accent, 11.5);
                link.ToolTip = "查看任务 · " + task.Title;
                AutomationProperties.SetName(link, "查看任务 " + task.Title);
                link.Background = PanelBg;
                link.Padding = new Thickness(0);
                link.MinHeight = 18;
                link.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                line.Children.Add(Row(link, stamp));
            }
            line.Children.Add(EntryButton(log, log.Text));
            var row = Row(line, DeleteButton(log, log.Text));
            row.Margin = new Thickness(0, 2, 0, 3);
            list.Children.Add(row);
        }
        void Draw()
        {
            list.Children.Clear();
            first = null;
            var query = search.Value;
            bool Matches(string value) => query.Length == 0 || value.Contains(query, StringComparison.OrdinalIgnoreCase);
            int total = 0;
            if (notes)
            {
                foreach (var note in state.Notes.Where(n => filters.Value != "pin" || n.Pinned)
                    .OrderByDescending(n => n.Pinned).ThenByDescending(n => n.UpdatedAt))
                {
                    if (!Matches(note.Title) && !Matches(note.Text) && !Matches(note.Id)) continue;
                    if (++total > limit) continue;
                    first ??= () => Open(note.Id);
                    ShowNote(note);
                }
            }
            else
            {
                var tasks = state.Tasks.ToDictionary(t => t.Id);
                var today = DateTime.Today;
                var last = DateTime.MinValue;
                foreach (var log in state.Logs.OrderByDescending(l => l.CreatedAt))
                {
                    var time = DateTimeOffset.FromUnixTimeMilliseconds(log.CreatedAt).LocalDateTime;
                    if (filters.Value == "today" && time.Date != today ||
                        filters.Value == "week" && (time.Date < today.AddDays(-6) || time.Date > today) ||
                        filters.Value == "manual" && log.Kind != "manual") continue;
                    tasks.TryGetValue(log.TaskId, out var task);
                    var date = time.ToString("yyyy-MM-dd", Invariant);
                    if (!Matches(log.Text) && !Matches(log.Id) && !Matches(date) &&
                        !Matches(task?.Title ?? "") && !Matches(log.TaskId)) continue;
                    if (++total > limit) continue;
                    first ??= () => Open(log.Id);
                    if (last != time.Date)
                    {
                        var marker = Label(date + (time.Date == today ? " · 今天" : ""), Muted, 11.5);
                        marker.Margin = new Thickness(0, 6, 0, 5);
                        list.Children.Add(marker);
                        last = time.Date;
                    }
                    ShowLog(log, task, time);
                }
            }
            count.Text = total + " 条";
            if (total == 0)
            {
                var empty = Label(query != "" || filters.Value != "all" ? "没有匹配的记录" : notes ? "暂无便签" : "暂无工作日志", Muted);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Margin = new Thickness(0, (scroll.Height - 20) / 2, 0, 0);
                list.Children.Add(empty);
            }
            if (total > limit) list.Children.Add(Btn("继续加载", () => { limit += 50; Draw(); }));
        }
        void Reset()
        {
            limit = 50;
            scroll.ScrollToTop();
            Draw();
        }
        form.Add(Row(search, Btn(notes ? "新建便签" : "记日志", () => Open(null), true)));
        form.Add(filters);
        form.Add(new Grid { Children = { scroll, mark } });
        form.Add(notes ? count : Row(count, Btn("导出全部日志", () => form.Run(() => ExportLogs(form, store)))));
        filters.Changed = Reset;
        search.Box.TextChanged += (_, _) => Reset();
        search.Box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; first?.Invoke(); }
        };
        Draw();

        // The agent CLI may write new records while the picker is open.
        var watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        watch.Tick += (_, _) =>
        {
            if (!form.IsActive) return;
            try
            {
                if (store.ReadRevision() != state.Revision) { state = store.Snapshot(); Draw(); }
            }
            catch (System.Data.Common.DbException) { /* Retry on next refresh. */ }
        };
        form.Loaded += (_, _) => { search.Box.Focus(); watch.Start(); };
        form.Closed += (_, _) => watch.Stop();
        form.ShowDialog();
    }

    private static void ExportLogs(Window owner, Store store)
    {
        var save = new SaveFileDialog
        {
            Title = "导出全部工作日志",
            Filter = "Markdown (*.md)|*.md",
            DefaultExt = ".md",
            FileName = $"工作日志-{DateTime.Today:yyyy-MM-dd}.md",
            OverwritePrompt = true
        };
        if (save.ShowDialog(owner) != true) return;
        if (!string.Equals(Path.GetExtension(save.FileName), ".md", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("文件名请使用 .md 后缀。");
        string text = (string)store.Execute("log export", null, new() { ["format"] = "md" })!;
        File.WriteAllText(save.FileName, text);
    }
}
