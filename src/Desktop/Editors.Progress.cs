using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Worklog.Core;

namespace Worklog.Desktop;

internal static partial class Editors
{
    private static string ProgressTime(LogEntry entry) =>
        DateTimeOffset.FromUnixTimeMilliseconds(entry.CreatedAt).ToLocalTime().ToString("yyyy-MM-dd HH:mm", Invariant);

    // Progress changes are independent writes. Refresh only the list, never rebuild the task draft.
    private static void ChangeProgress(Dialog form, Store store, LogEntry entry, Action refresh)
    {
        form.Run(() =>
        {
            try { ProgressRow.SetCompleted(store, entry, !entry.Completed); }
            finally { refresh(); }
        });
    }

    private static void AddTaskProgress(Dialog form, Store store, State state, TaskItem task, Field follow)
    {
        var section = new StackPanel();
        var updates = new StackPanel();
        var heading = Label("任务进展", Accent);
        var add = Btn("＋ 记进展", () =>
        {
            follow.Visibility = Visibility.Visible;
            follow.Box.Focus();
        }, color: Accent);
        AutomationProperties.SetName(add, "记进展");
        add.Background = Brushes.Transparent;

        var manage = Btn("管理", null, color: Muted);
        bool allCompleted = false;
        void Reload() => Refresh(store.Snapshot());
        manage.Click += (_, _) => form.Run(() =>
        {
            TaskHistory(form, store, task.Id, allCompleted);
            Reload();
        });
        AutomationProperties.SetName(manage, "管理进展");
        foreach (var button in new[] { manage, add })
        {
            button.MinHeight = 22;
            button.Padding = new Thickness(4, 1, 4, 1);
        }

        void Refresh(State snapshot)
        {
            var entries = snapshot.TaskUpdates(task.Id).ToList();
            updates.Children.Clear();
            foreach (var entry in entries)
            {
                var time = DateTimeOffset.FromUnixTimeMilliseconds(entry.CreatedAt).ToLocalTime();
                var stamp = Label(time.ToString(time.Date == DateTime.Today ? "HH:mm" : "MM-dd", Invariant), Muted, 10.5);
                stamp.VerticalAlignment = VerticalAlignment.Top;
                stamp.Margin = new Thickness(0, 5, 0, 0);
                updates.Children.Add(ProgressRow.Create(entry, store, form.Run, () => ChangeProgress(form, store, entry, Reload), stamp));
            }
            allCompleted = entries.All(e => e.Completed);
            heading.Text = entries.Count == 0 ? "暂无进展" : "任务进展";
            heading.Foreground = entries.Count == 0 ? Muted : Accent;
            manage.Visibility = entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        Refresh(state);
        follow.Visibility = Visibility.Collapsed;
        follow.Margin = new Thickness(0, 7, 0, 0);
        section.Children.Add(Row(heading, manage, add));
        section.Children.Add(follow);
        section.Children.Add(updates);
        form.Add(new Border
        {
            Background = Paint("#24252B"), CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 6, 8, 8), Child = section
        });
    }

    public static void TaskHistory(Window owner, Store store, string taskId, bool completed = false)
    {
        var form = new Dialog(owner, "任务进展 · " + taskId, 348);
        var title = Label("", Ink, 13);
        var tabs = new Segments(completed ? "completed" : "current", ("current", "当前进展"), ("completed", "已完成"));
        AutomationProperties.SetAutomationId(tabs.Children[0], "CurrentProgress");
        AutomationProperties.SetAutomationId(tabs.Children[1], "CompletedProgress");
        var history = new StackPanel();
        void Edit(string? id) => form.Run(() =>
        {
            LogForm(form, store, id, taskId);
            Refresh();
        });
        void Refresh()
        {
            var state = store.Snapshot();
            var task = state.Tasks.FirstOrDefault(t => t.Id == taskId) ?? throw new ArgumentException("任务已不存在。");
            title.Text = task.Title;
            history.Children.Clear();
            bool archived = tabs.Value == "completed";
            foreach (var entry in state.TaskUpdates(taskId).Where(e => e.Completed == archived))
            {
                var date = Label(ProgressTime(entry), Muted, 11);
                var edit = Btn("编辑", () => Edit(entry.Id), color: Muted);
                edit.MinHeight = 22;
                edit.Padding = new Thickness(6, 1, 6, 1);
                AutomationProperties.SetName(edit, "编辑进展 " + entry.Id);
                var item = new StackPanel();
                void Change() => ChangeProgress(form, store, entry, Refresh);
                if (archived)
                {
                    var restore = Btn("恢复", Change, color: Accent);
                    restore.MinHeight = 22;
                    restore.Padding = edit.Padding;
                    AutomationProperties.SetAutomationId(restore, "RestoreProgress_" + entry.Id);
                    AutomationProperties.SetName(restore, "恢复进展 · " + entry.Text);
                    var text = Label(entry.Text, Ink, 12.5);
                    text.TextWrapping = TextWrapping.Wrap;
                    text.Margin = new Thickness(0, 4, 0, 0);
                    item.Children.Add(Row(date, edit, restore));
                    item.Children.Add(text);
                }
                else
                {
                    item.Children.Add(Row(date, edit));
                    item.Children.Add(ProgressRow.Create(entry, store, form.Run, Change));
                }
                history.Children.Add(new Border
                {
                    BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(0, 8, 0, 8), Child = item
                });
            }
            if (history.Children.Count == 0) history.Children.Add(Label(archived ? "暂无已完成进展" : "暂无进展", Muted));
        }
        tabs.Changed = () => form.Run(Refresh);
        form.Add(Row(title, Btn("＋ 记进展", () => Edit(null), color: Accent)));
        form.Add(tabs);
        form.Add(history);
        Refresh();
        form.ShowDialog();
    }
}
