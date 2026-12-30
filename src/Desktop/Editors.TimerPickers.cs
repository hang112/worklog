using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Worklog.Core;

namespace Worklog.Desktop;

internal static partial class Editors
{
    static DateTime PickAlarmDay(Window owner, DateTime selected)
    {
        var form = new Dialog(owner, "选择日期", 300);
        var month = new DateTime(selected.Year, selected.Month, 1);
        var heading = Label("", Ink, 13);
        heading.TextAlignment = TextAlignment.Center;
        var previous = TimerButton(Ui.Glyph("left"), "上个月", "PrevMonth");
        var next = TimerButton(Ui.Glyph("right"), "下个月", "NextMonth");
        previous.Width = next.Width = 30;
        var bar = Ui.GridOf(30, -1, 30);
        Ui.Place(bar, 0, previous);
        Ui.Place(bar, 1, heading);
        Ui.Place(bar, 2, next);
        form.Add(bar);
        var grid = new UniformGrid { Columns = 7, Rows = 7 };
        form.Add(grid);
        void Pick(DateTime day) { selected = day; form.Close(); }
        void Draw()
        {
            grid.Children.Clear();
            var today = DateTime.Today;
            heading.Text = month.ToString("yyyy 年 M 月", Invariant);
            previous.IsEnabled = month > today;
            next.IsEnabled = month < new DateTime(9998, 12, 1);
            previous.Opacity = previous.IsEnabled ? 1 : .32;
            next.Opacity = next.IsEnabled ? 1 : .32;
            foreach (char weekday in "一二三四五六日")
            {
                var label = Label(weekday.ToString(), Muted, 11.5);
                label.TextAlignment = TextAlignment.Center;
                grid.Children.Add(label);
            }
            int offset = ((int)month.DayOfWeek + 6) % 7;
            for (int i = 0; i < offset; i++) grid.Children.Add(new Border());
            for (int i = 0; i < DateTime.DaysInMonth(month.Year, month.Month); i++)
            {
                var day = month.AddDays(i);
                bool current = day == selected;
                var b = Btn(day.Day.ToString(Invariant), () => Pick(day), current, !current && day == today ? Accent : null);
                b.Margin = new Thickness(2);
                b.Padding = new Thickness(0);
                if (!current) b.Background = Brushes.Transparent;
                if (day < today) { b.IsEnabled = false; b.Opacity = .30; }
                AutomationProperties.SetName(b, day.ToString("yyyy-MM-dd", Invariant));
                AutomationProperties.SetAutomationId(b, "Day_" + day.ToString("yyyyMMdd", Invariant));
                grid.Children.Add(b);
            }
        }
        previous.Click += (_, _) => { month = month.AddMonths(-1); Draw(); };
        next.Click += (_, _) => { month = month.AddMonths(1); Draw(); };
        var quick = new UniformGrid { Columns = 3 };
        foreach (int i in new[] { 0, 1, 2 })
        {
            var b = Btn(DayName(DateTime.Today.AddDays(i)), () => Pick(DateTime.Today.AddDays(i)));
            b.Margin = new Thickness(2, 0, 2, 0);
            quick.Children.Add(b);
        }
        form.Add(quick);
        Draw();
        form.ShowDialog();
        return selected;
    }

    static string? PickTone(Window owner, string initial, bool soundEnabled, bool loop)
    {
        string? selected = null;
        Button? playing = null;
        var form = new Dialog(owner, "铃声", 300);
        var options = new StackPanel();
        foreach (var (tone, caption) in Store.ToneNames)
        {
            bool chosen = initial == tone;
            var check = Ui.Glyph("check", Ui.Accent);
            check.Visibility = chosen ? Visibility.Visible : Visibility.Hidden;
            var choose = TimerButton(Row(Label(caption, chosen ? Accent : Ink, 12.5), check),
                caption, "Tone_" + tone, () => { selected = tone; form.Close(); });
            choose.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            choose.Padding = new Thickness(4, 0, 6, 0);
            AutomationProperties.SetItemStatus(choose, chosen ? "已选" : "");
            var preview = TimerButton(Ui.Glyph("preview", size: 17), "试听" + caption, "Preview_" + tone);
            preview.Click += (_, _) =>
            {
                if (playing == preview) { TimerSounds.StopPreview(); return; }
                TimerSounds.StopPreview();
                playing = preview;
                preview.Content = Ui.Glyph("stopPreview", Ui.Accent, 17);
                AutomationProperties.SetName(preview, "停止试听" + caption);
                TimerSounds.Preview(tone, loop, () =>
                {
                    preview.Content = Ui.Glyph("preview", size: 17);
                    AutomationProperties.SetName(preview, "试听" + caption);
                    if (playing == preview) playing = null;
                });
            };
            preview.Width = 28;
            if (tone == "none") preview.Visibility = Visibility.Hidden;
            if (options.Children.Count > 0) options.Children.Add(new Border { Height = 1, Background = Ui.B(Ui.Line) });
            var line = Row(choose, preview);
            line.Height = 37;
            options.Children.Add(line);
        }
        form.Add(options);
        if (!soundEnabled)
        {
            var note = Label("全局提醒音已关闭。可在「…」中打开提醒音。", Muted, 11.5);
            note.TextWrapping = TextWrapping.Wrap;
            form.Add(note);
        }
        form.Closed += (_, _) => TimerSounds.StopPreview();
        form.ShowDialog();
        return selected;
    }
}
