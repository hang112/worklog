using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Worklog.Core;

namespace Worklog.Desktop;

internal static partial class Editors
{
    public static void TimerForm(Window owner, Store store, string? taskId = null)
        => ShowTimer(owner, store, taskId, null);

    static Button TimerButton(FrameworkElement content, string name, string id, Action? action = null)
    {
        var b = Btn("", action);
        b.Content = content;
        b.Background = Brushes.Transparent;
        b.Padding = new Thickness(0);
        AutomationProperties.SetAutomationId(b, id);
        AutomationProperties.SetName(b, name);
        return b;
    }

    static string DayName(DateTime day)
    {
        int days = (day.Date - DateTime.Today).Days;
        return days switch
        {
            0 => "今天", 1 => "明天", 2 => "后天",
            _ => day.ToString(day.Year == DateTime.Today.Year ? "M月d日" : "yyyy/M/d", Invariant)
        };
    }

    static void ShowTimer(Window owner, Store store, string? taskId, TimerItem? editing)
    {
        var state = store.Snapshot();
        var total = Label("", Muted, 11.5);
        var all = TimerButton(Ui.Row(Ui.Glyph("list"), Ui.Gap(total, 5)), "全部计时器", "AllTimers");
        all.Padding = new Thickness(5, 0, 5, 0);
        var form = new Dialog(owner, editing == null ? "定时器" : "编辑计时器", 300, editing == null ? all : null);
        var mode = new Segments(editing?.Mode ?? (taskId == null ? "countdown" : "alarm"),
            ("countdown", "倒计时"), ("alarm", "闹钟")) { Height = 28 };
        bool Alarm() => mode.Value == "alarm";
        string Caption() => editing != null ? "保存修改" : Alarm() ? "添加闹钟" : "开始倒计时";
        var initial = editing?.Mode == "alarm"
            ? DateTimeOffset.FromUnixTimeMilliseconds(editing.EndAt).LocalDateTime : DateTime.Now.AddMinutes(25);
        var day = initial.Date;
        var alarm = new TimeWheel(true) { Value = initial.Hour * 3600 + initial.Minute * 60 };
        var countdown = new TimeWheel(false) { Value = editing?.Mode == "countdown" ? (int)(editing.Duration / 1000) : 1500 };
        var stamp = Label("", Ink, 11.5);
        var date = TimerButton(Ui.Row(Ui.Glyph("calendar", size: 14), Ui.Gap(stamp, 6, 5), Ui.Glyph("down", size: 12)),
            "选择日期", "AlarmDate");
        date.MinHeight = 22;
        date.HorizontalAlignment = HorizontalAlignment.Left;
        var length = Ui.Row(Ui.Glyph("timer", size: 14), Ui.Gap(Label("倒计时长", Muted, 11.5), 5));
        var estimate = Label("", Muted, 11.5);
        var when = Row(new Grid { Children = { date, length } }, estimate);
        when.Height = 22;
        var presetTimes = new UniformGrid { Rows = 1, Columns = 3 };
        var presetLengths = new UniformGrid { Rows = 1, Columns = 4 };
        void Preset(UniformGrid panel, string name, int value, Action apply)
        {
            var b = Btn(name, apply);
            b.FontSize = 11.5;
            b.Tag = value;
            b.MinHeight = 26;
            b.Padding = new Thickness(0);
            b.Margin = new Thickness(2, 0, 2, 0);
            panel.Children.Add(b);
        }
        DateTime Target() => day.AddSeconds(alarm.Value);
        static DateTime Shortcut(int minutes, DateTime now) => minutes == 0
            ? now.Date.AddDays(1).AddHours(9) : now.AddMinutes(minutes);
        void UpdateEstimate()
        {
            var now = DateTime.Now;
            bool valid;
            if (Alarm())
            {
                string prefix = DayName(day);
                stamp.Text = (day - now.Date).Days is >= 0 and <= 2 ? $"{prefix} · {day.Month} 月 {day.Day} 日" : prefix;
                var target = Target();
                var wait = target.ToUniversalTime() - now.ToUniversalTime();
                var rounded = TimeSpan.FromMinutes(Math.Max(0, Math.Ceiling(wait.TotalMinutes)));
                valid = wait > TimeSpan.Zero && !TimeZoneInfo.Local.IsInvalidTime(target);
                estimate.Text = !valid ? "请选择未来时间" :
                    ((rounded.Days > 0 ? $"{rounded.Days} 天 " : "") +
                     (rounded.Hours > 0 ? $"{rounded.Hours} 小时 " : "") +
                     (rounded.Minutes > 0 ? $"{rounded.Minutes} 分" : "")).TrimEnd() + "后";
                foreach (Button b in presetTimes.Children)
                {
                    var time = Shortcut((int)b.Tag, now);
                    SetSelected(b, day == time.Date && target.Hour == time.Hour && target.Minute == time.Minute);
                }
            }
            else
            {
                int seconds = countdown.Value;
                valid = seconds != 0;
                var end = DateTimeOffset.Now.AddSeconds(seconds).LocalDateTime;
                estimate.Text = !valid ? "请选择时长" : $"{DayName(end)} {end.ToString(seconds % 60 == 0 ? "HH:mm" : "HH:mm:ss", Invariant)} 结束";
                if (editing?.Mode == "countdown" && editing.Duration == seconds * 1000L)
                {
                    var actual = DateTimeOffset.FromUnixTimeMilliseconds(editing.EndAt).LocalDateTime;
                    estimate.Text = editing.Status == "paused" ? "已暂停" : $"{DayName(actual)} {actual:HH:mm:ss} 结束";
                }
                foreach (Button b in presetLengths.Children) SetSelected(b, seconds == (int)b.Tag);
            }
            estimate.Foreground = valid ? Muted : Danger;
        }
        date.Click += (_, _) =>
        {
            day = PickAlarmDay(form, day);
            TimeChanged();
        };
        foreach (var (name, minutes) in new[] { ("15 分钟后", 15), ("1 小时后", 60), ("明早 9 点", 0) })
            Preset(presetTimes, name, minutes, () =>
            {
                var value = Shortcut(minutes, DateTime.Now);
                day = value.Date;
                alarm.Value = value.Hour * 3600 + value.Minute * 60;
                TimeChanged();
            });
        foreach (int seconds in new[] { 10, 300, 900, 1500 })
            Preset(presetLengths, seconds < 60 ? "10 秒" : seconds / 60 + " 分钟", seconds, () => countdown.Value = seconds);

        var title = new Field("名称", editing?.Title, 25, "选填", inline: true);
        AutomationProperties.SetAutomationId(title.Box, "TimerName");
        var metadata = new StackPanel();
        var nameRow = TimerSetting("tag", "名称", title, false);
        nameRow.MouseLeftButtonDown += (_, _) => title.Box.Focus();
        metadata.Children.Add(nameRow);
        var link = new TaskLink(form, state, taskId, name => TimerSetting("link", "关联任务", Label(name, Ink)));
        void Setting(Button b)
        {
            b.Height = 35;
            b.Padding = new Thickness(0);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Background = Brushes.Transparent;
            metadata.Children.Add(new Border { Height = 1, Background = Edge });
            metadata.Children.Add(b);
        }
        AutomationProperties.SetAutomationId(link.Control, "TimerTask");
        Setting(link.Control);

        var toneName = Label("", Accent);
        var sound = TimerButton(TimerSetting("bell", "铃声", toneName), "铃声", "TimerTone");
        Setting(sound);
        string? chosen = editing?.Tone;
        string Tone() => chosen ?? TimerItem.DefaultTone(Alarm());
        void UpdateTone()
        {
            toneName.Text = Store.ToneNames[Tone()];
            AutomationProperties.SetName(sound, "铃声 · " + toneName.Text);
        }
        sound.Click += (_, _) => form.Run(() =>
        {
            bool loop = Alarm() || (editing?.SnoozedAlarm == true && editing.Duration == countdown.Value * 1000L);
            chosen = PickTone(form, Tone(), store.Snapshot().Config.Sound, loop) ?? chosen;
            UpdateTone();
        });

        form.Add(mode);
        var time = new StackPanel { Children =
        {
            when, new Grid { Children = { countdown, alarm } },
            new Grid { Children = { presetTimes, presetLengths }, Margin = new Thickness(-2, 1, -2, 0) }
        }};
        form.Add(time);
        time.Margin = new Thickness(0, 12, 0, 0);
        var settings = new Border { Background = Surface, CornerRadius = new CornerRadius(8),
            Padding = new Thickness(11, 0, 11, 0), Child = metadata };
        form.Add(settings);
        settings.Margin = new Thickness(0, 13, 0, 0);
        void TimeChanged()
        {
            form.ClearError();
            UpdateEstimate();
        }
        alarm.Changed += TimeChanged;
        countdown.Changed += TimeChanged;
        mode.Changed = () =>
        {
            alarm.Visibility = date.Visibility = presetTimes.Visibility = Alarm() ? Visibility.Visible : Visibility.Collapsed;
            countdown.Visibility = length.Visibility = presetLengths.Visibility = Alarm() ? Visibility.Collapsed : Visibility.Visible;
            form.ActionText = Caption();
            UpdateTone();
            TimeChanged();
        };
        mode.Changed();

        long lastRevision = state.Revision;
        TimerPanel? panel = null;
        var overlay = new Grid { Visibility = Visibility.Collapsed };
        var draft = (FrameworkElement)form.Content;
        var controls = new Border
        {
            Background = Ui.B(Ui.Bar), Padding = new Thickness(10, 3, 0, 3),
            CornerRadius = new CornerRadius(0, 0, 10, 10)
        };
        void Back()
        {
            overlay.Visibility = Visibility.Collapsed;
            draft.IsEnabled = true;
            form.DismissOverlay = null;
            all.Focus();
        }
        void Count(State snapshot)
        {
            lastRevision = snapshot.Revision;
            var timers = MainWindow.ActiveTimers(snapshot).ToArray();
            total.Text = "全部 " + timers.Length;
            all.Visibility = timers.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (overlay.Visibility != Visibility.Visible) return;
            if (timers.Length == 0) { Back(); return; }
            panel!.Populate(timers);
            controls.Child = TimerPanel.Controls(timers.Length, Back, Back);
        }
        Count(state);
        all.Click += (_, _) => form.Run(() =>
        {
            if (panel == null)
            {
                // Keep the draft and its time wheels mounted behind the list.
                form.Content = null;
                form.Content = new Grid { Children = { draft, overlay } };
                panel = new TimerPanel(form, store, action => form.Run(() =>
                {
                    action();
                    Count(store.Snapshot());
                }));
                var shade = new Border { Background = Ui.B("#910D0D11"), CornerRadius = new CornerRadius(11) };
                shade.MouseDown += (_, e) => { e.Handled = true; Back(); };
                overlay.Children.Add(shade);
                overlay.Children.Add(new Border
                {
                    VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(1),
                    Background = PanelBg, CornerRadius = new CornerRadius(0, 0, 10, 10),
                    Child = new StackPanel { Children = { panel.WithPointer(), controls } }
                });
            }
            var snapshot = store.Snapshot();
            draft.IsEnabled = false;
            overlay.Visibility = Visibility.Visible;
            form.DismissOverlay = () =>
            {
                if (panel.Options.IsOpen) panel.Options.IsOpen = false;
                else Back();
            };
            panel.ResetScroll();
            Count(snapshot);
        });
        var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        tick.Tick += (_, _) =>
        {
            UpdateEstimate();
            if (overlay.IsVisible) panel!.Refresh();
            if (!form.IsActive || editing != null) return;
            try
            {
                if (store.ReadRevision() == lastRevision) return;
                Count(store.Snapshot());
            }
            catch (System.Data.Common.DbException) { /* The next tick will retry. */ }
        };
        form.Loaded += (_, _) => tick.Start();
        form.Closed += (_, _) => tick.Stop();

        form.ShowEditor(null, Caption(), () =>
        {
            (Alarm() ? alarm : countdown).Commit();
            var linkedTitle = state.Tasks.FirstOrDefault(t => t.Id == link.Id)?.Title;
            var args = new Dictionary<string, string>
            {
                ["title"] = title.Value.Length > 0 ? title.Value : linkedTitle ?? (Alarm() ? "闹钟" : "倒计时"),
                ["task"] = link.Id,
                ["tone"] = Tone()
            };
            // Metadata edits preserve the deadline and a countdown's paused state.
            if (Alarm())
            {
                var target = Target();
                if (TimeZoneInfo.Local.IsInvalidTime(target)) throw new ArgumentException("该时刻不在本地有效时间范围内。");
                if (target <= DateTime.Now) throw new ArgumentException("请选择未来的闹钟时间。");
                if (editing?.Mode != "alarm" || target != initial)
                    args["at"] = target.ToString("yyyy-MM-ddTHH:mm", Invariant);
            }
            else
            {
                int seconds = countdown.Value;
                if (seconds == 0) throw new ArgumentException("请设置倒计时时长。");
                if (editing?.Mode != "countdown" || editing.Duration != seconds * 1000L)
                    args["seconds"] = seconds.ToString(Invariant);
            }
            store.Execute(editing == null ? "timer add" : "timer update", editing?.Id, args, ifVersion: editing?.Version);
        }, fullWidthAction: true);
    }

    static Grid TimerSetting(string icon, string name, FrameworkElement value, bool arrow = true)
    {
        var row = Ui.GridOf(21, 62, -1, arrow ? 19 : 0);
        row.Height = arrow ? 34 : 35;
        Ui.Place(row, 0, Ui.Gap(Ui.Glyph(icon, size: 14), r: 7));
        Ui.Place(row, 1, Label(name));
        if (value is TextBlock label) label.TextAlignment = TextAlignment.Right;
        Ui.Place(row, 2, value);
        if (arrow) Ui.Place(row, 3, Ui.Gap(Ui.Glyph("right", size: 13), 6));
        return row;
    }
}
