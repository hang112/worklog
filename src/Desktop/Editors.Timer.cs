using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Worklog.Core;

namespace Worklog.Desktop;

internal static partial class Editors
{
    public static void TimerForm(Window owner, Store store, string? taskId = null)
        => ShowTimer(owner, store, taskId, null);

    private static void ShowTimer(Window owner, Store store, string? taskId, TimerItem? editing)
    {
        var state = store.Snapshot();
        var form = new Dialog(owner, editing == null ? "定时器" : "编辑提醒", 300);
        var mode = new Segments(editing?.Mode ?? "countdown", ("countdown", "倒计时"), ("alarm", "定时提醒"));
        form.Add(mode);
        var duration = new StackPanel();
        var digits = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var boxes = new List<TextBox>();
        foreach (string part in new[] { "时", "分", "秒" })
        {
            if (boxes.Count != 0) digits.Children.Add(Label(" : ", Muted, 21));
            var field = new Field(part, "00", 41) { Width = 57 };
            var box = field.Box;
            box.MaxLength = 2;
            box.FontSize = 24;
            box.FontWeight = FontWeights.SemiBold;
            box.TextAlignment = TextAlignment.Center;
            box.GotKeyboardFocus += (_, _) => box.SelectAll();
            box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
            box.LostKeyboardFocus += (_, _) => box.Text = box.Text.PadLeft(2, '0');
            boxes.Add(box);
            digits.Children.Add(field);
        }

        void SetDuration(int seconds)
        {
            boxes[0].Text = (seconds / 3600).ToString("00", Invariant);
            boxes[1].Text = (seconds / 60 % 60).ToString("00", Invariant);
            boxes[2].Text = (seconds % 60).ToString("00", Invariant);
        }
        int Seconds(bool validate = true)
        {
            int result = 0;
            foreach (var box in boxes)
            {
                if (!int.TryParse(box.Text, out int n) || n < 0 || n > (box == boxes[0] ? 99 : 59))
                {
                    if (!validate) return -1;
                    box.Focus();
                    throw new ArgumentException("小时范围为 0–99，分钟和秒为 0–59。");
                }
                result = result * 60 + n;
            }
            if (validate && result == 0) throw new ArgumentException("请设置倒计时时长。");
            return result;
        }

        SetDuration(editing?.Mode == "countdown" ? (int)(editing.Duration / 1000) : 1500);
        duration.Children.Add(digits);
        var shortcuts = new UniformGrid { Columns = 4, Margin = new Thickness(0, 8, 0, 0) };
        foreach (int seconds in new[] { 10, 300, 900, 1500 })
        {
            var b = Btn(seconds == 10 ? "10 秒" : seconds / 60 + " 分钟", () => SetDuration(seconds));
            b.Tag = seconds;
            b.Padding = new Thickness(1, 2, 1, 2);
            b.Margin = new Thickness(2, 0, 2, 0);
            shortcuts.Children.Add(b);
        }
        void SelectDuration()
        {
            int current = Seconds(validate: false);
            foreach (Button b in shortcuts.Children) SetSelected(b, (int)b.Tag == current);
        }
        foreach (var box in boxes) box.TextChanged += (_, _) => SelectDuration();
        SelectDuration();
        duration.Children.Add(shortcuts);
        form.Add(duration);

        const string timeFormat = "yyyy-MM-dd HH:mm";
        var initial = editing?.Mode == "alarm" ? DateTimeOffset.FromUnixTimeMilliseconds(editing.EndAt).LocalDateTime : DateTime.Now.AddMinutes(25);
        var at = new Field("提醒时间", initial.ToString(timeFormat, Invariant));
        var alarm = new StackPanel { Children = { at } };
        var times = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (name, time) in new (string, Func<DateTime>)[] {
            ("15 分钟后", () => DateTime.Now.AddMinutes(15)), ("1 小时后", () => DateTime.Now.AddHours(1)),
            ("明早 9 点", () => DateTime.Today.AddDays(1).AddHours(9))
        })
        {
            var b = Btn(name, () => at.Value = time().ToString(timeFormat, Invariant));
            b.Margin = new Thickness(2, 0, 2, 0);
            times.Children.Add(b);
        }
        alarm.Children.Add(times);
        form.Add(alarm);

        string Caption() => editing != null ? "保存" : mode.Value == "alarm" ? "设置提醒" : "开始计时";
        mode.Changed = () =>
        {
            bool scheduled = mode.Value == "alarm";
            duration.Visibility = scheduled ? Visibility.Collapsed : Visibility.Visible;
            alarm.Visibility = scheduled ? Visibility.Visible : Visibility.Collapsed;
            form.ActionText = Caption();
        };
        mode.Changed();
        var title = new Field("提醒内容", editing?.Title, hint: "提醒内容（选填）");
        form.Add(title);
        var link = new TaskLink(form, state, taskId);
        if (state.Tasks.Count > 0) form.Add(link.Control);
        if (editing == null) ShowActive(form, store, state);
        form.ShowEditor(title.Box, Caption(), () =>
        {
            bool scheduled = mode.Value == "alarm";
            var linkedTitle = state.Tasks.FirstOrDefault(t => t.Id == link.Id)?.Title;
            var args = new Dictionary<string, string>
            {
                ["title"] = title.Value.Length > 0 ? title.Value : linkedTitle ?? (scheduled ? "定时提醒" : "倒计时"),
                ["task"] = link.Id
            };
            // Renaming or relinking a running timer must not restart it.
            if (scheduled)
            {
                string stamp = DateArgument(at);
                if (editing?.Mode != "alarm" || initial.ToString("yyyy-MM-ddTHH:mm", Invariant) != stamp)
                    args["at"] = stamp;
            }
            else
            {
                int seconds = Seconds();
                if (editing?.Mode != "countdown" || editing.Duration != seconds * 1000L)
                    args["seconds"] = seconds.ToString(Invariant);
            }
            store.Execute(editing == null ? "timer add" : "timer update", editing?.Id, args, ifVersion: editing?.Version);
        });
    }

    private static void ShowActive(Dialog form, Store store, State state)
    {
        var rows = new StackPanel();
        var scroll = new ScrollViewer { MaxHeight = 112, Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        form.Add(scroll);
        var clocks = new List<(TimerItem Timer, TextBlock Text)>();
        var revision = state.Revision;
        void Refresh()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var (timer, text) in clocks)
            {
                if (timer.Mode == "alarm")
                    text.Text = DateTimeOffset.FromUnixTimeMilliseconds(timer.EndAt).ToLocalTime().ToString("MM/dd HH:mm", Invariant);
                else
                {
                    long remaining = timer.Status == "paused" ? timer.Remaining : timer.EndAt - now;
                    long sec = Math.Max(0, remaining + 999) / 1000;
                    text.Text = $"{sec / 3600:00}:{sec / 60 % 60:00}:{sec % 60:00}";
                }
            }
        }
        void Populate(State data)
        {
            revision = data.Revision;
            rows.Children.Clear();
            clocks.Clear();
            foreach (var item in data.Timers.Where(t => t.Status is "running" or "paused"))
            {
                void Change(string operation) => form.Run(() =>
                {
                    store.Execute("timer " + operation, item.Id,
                        operation == "delete" ? new() { ["yes"] = "true" } : new(), ifVersion: item.Version);
                    Populate(store.Snapshot());
                });
                var details = Btn("", () => form.Run(() =>
                {
                    ShowTimer(form, store, item.TaskId, item);
                    Populate(store.Snapshot());
                }));
                details.Content = Label(item.Title);
                details.Background = PanelBg;
                details.Padding = new Thickness(0);
                details.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                AutomationProperties.SetName(details, "编辑 " + item.Title);
                var time = Label("", item.Status == "paused" ? Muted : Ink, 11.5);
                clocks.Add((item, time));
                var controls = new List<FrameworkElement> { time };
                if (item.Mode == "countdown")
                {
                    bool paused = item.Status == "paused";
                    var pause = Btn(paused ? "继续" : "暂停", () => Change(paused ? "resume" : "pause"));
                    pause.Padding = new Thickness(5, 0, 5, 0);
                    controls.Add(pause);
                }
                var remove = Btn("×", () => Change("delete"), false, Muted);
                remove.FontSize = 15;
                AutomationProperties.SetName(remove, "取消计时器 " + item.Title);
                controls.Add(remove);
                var row = Row(details, controls.ToArray());
                row.Margin = new Thickness(0, 4, 0, 4);
                rows.Children.Add(row);
            }
            scroll.Visibility = clocks.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            Refresh();
        }
        Populate(state);
        // The tray process owns alarms. Refresh the rows only when another writer changed the store.
        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        long checkAfter = 0;
        tick.Tick += (_, _) =>
        {
            Refresh();
            if (!form.IsActive || Environment.TickCount64 < checkAfter) return;
            checkAfter = Environment.TickCount64 + 1500;
            try
            {
                if (store.ReadRevision() != revision) Populate(store.Snapshot());
            }
            catch (System.Data.Common.DbException) { /* Retry on the next refresh. */ }
        };
        form.Loaded += (_, _) => tick.Start();
        form.Closed += (_, _) => tick.Stop();
    }
}
