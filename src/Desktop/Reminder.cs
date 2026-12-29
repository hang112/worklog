using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Worklog.Core;

namespace Worklog.Desktop;

/// <summary>The tray process owns delivery, stacking and lifetime. Buttons only report intent.</summary>
internal sealed class Reminder : Window
{
    private readonly Action<string> respond;
    internal long TimerVersion { get; }

    public Reminder(TimerItem item, Action<string> respond)
    {
        this.respond = respond;
        TimerVersion = item.Version;
        Title = "Worklog · " + (item.Mode == "alarm" ? "定时提醒" : "计时结束");
        Width = 300;
        Height = 118;
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        FontSize = 12;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Content = Editors.ReminderView(Title, item, respond);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(Hook);
    }

    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Accept mouse clicks without taking foreground focus from the user's active application.
        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, WM_SYSCOMMAND = 0x112, SC_CLOSE = 0xF060;
        if (message == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(MA_NOACTIVATE);
        }
        if (message == WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0) == SC_CLOSE)
        {
            handled = true;
            respond("dismiss");
        }
        return IntPtr.Zero;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape || (e.SystemKey == Key.F4 && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
        {
            e.Handled = true;
            respond("dismiss");
            return;
        }
        base.OnPreviewKeyDown(e);
    }
}

internal static partial class Editors
{
    internal static Border ReminderView(string heading, TimerItem item, Action<string> respond)
    {
        var bell = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 2 12 Q 4 10 4 8 V 6 A 5 5 0 0 1 14 6 V 8 Q 14 10 16 12 Z M 7 15 Q 9 17 11 15"),
            Stroke = Accent,
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 18,
            Height = 18,
            Margin = new Thickness(0, 0, 6, 0)
        };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Children = { bell, Label(heading, Accent) } };
        var due = item.FinishedAt > 0 ? item.FinishedAt : item.EndAt;
        var at = due > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(due).ToLocalTime() : DateTimeOffset.Now;
        var time = Label(at.ToString(at.Date == DateTime.Today ? "HH:mm" : "MM/dd HH:mm", Invariant), Muted, 11.5);

        var title = string.IsNullOrWhiteSpace(item.Title) ? "提醒时间已到" : item.Title;
        var open = Btn("", () => respond("open"));
        var text = Label(title, Ink, 15);
        text.FontWeight = FontWeights.SemiBold;
        open.Content = text;
        open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        open.ToolTip = title + "\n打开 Worklog";
        AutomationProperties.SetName(open, "打开 Worklog · " + title);
        open.Background = PanelBg;
        open.Padding = new Thickness(0);
        open.Margin = new Thickness(0, 5, 0, 10);

        var later = Btn("5 分钟后提醒", () => respond("snooze"));
        var dismiss = Btn("知道了", () => respond("dismiss"), true);
        later.Height = dismiss.Height = 29;
        dismiss.Width = 85;
        return new Border
        {
            Background = PanelBg,
            BorderBrush = Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(13, 12, 13, 12),
            Child = new StackPanel { Children = { Row(header, time), open, Row(later, dismiss) } }
        };
    }
}
