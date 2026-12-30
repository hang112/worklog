using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

internal sealed partial class MainWindow
{
    readonly Border headerContent = new();
    Button pinButton = null!, filterButton = null!;
    Point? buttonPress;

    void ConfigureTitleBar()
    {
        // Keep window controls stationary in list, search and quick-add modes.
        header.Padding = new Thickness(9, 0, 5, 0);
        var bar = GridOf(-1, 11, 27, 27);
        Place(bar, 0, headerContent);
        Place(bar, 1, new Border
        {
            Width = 1,
            Height = 15,
            Background = B("#41434C"),
            VerticalAlignment = VerticalAlignment.Center
        });
        pinButton = Btn(Glyph("pin"), "窗口置顶", () => ActionSafe(() =>
        {
            store.Execute("config set", "topmost", new() { ["value"] = (!Topmost).ToString() });
        }), 26, 26);
        AutomationProperties.SetAutomationId(pinButton, "PinWindow");
        Place(bar, 2, pinButton);
        var close = Btn(Glyph("close", "#BEC1CB", 16), "关闭到托盘", Conceal, 26, 26);
        AutomationProperties.SetAutomationId(close, "CloseToTray");
        close.MouseEnter += (_, _) => close.Content = Glyph("close", Red, 16);
        close.MouseLeave += (_, _) => close.Content = Glyph("close", "#BEC1CB", 16);
        Place(bar, 3, close);
        header.Child = bar;

        // The window itself redirects focus to the previous control.
        // Use a neutral focus target for blank clicks without adding a Tab stop.
        root.Focusable = true;
        KeyboardNavigation.SetIsTabStop(root, false);
        root.PreviewMouseLeftButtonDown += WindowPress;
        root.PreviewMouseMove += WindowDrag;
        root.PreviewMouseLeftButtonUp += (_, _) => buttonPress = null;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    static extern int GetWindowLong(nint hwnd, int index);

    void SyncPin()
    {
        const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 8;
        Topmost = state.Config.Topmost;
        // A background pin can leave WPF's property set without moving the native window
        // (and its owned companion) to the topmost band. Reapply once on a mismatch.
        if (Topmost && IsVisible && WindowState == WindowState.Normal &&
            (GetWindowLong(new WindowInteropHelper(this).Handle, GWL_EXSTYLE) & WS_EX_TOPMOST) == 0)
        {
            Topmost = false;
            Topmost = true;
        }
        var pin = Glyph("pin", Topmost ? Accent : "#B4B8C4", 16);
        if (!Topmost)
        {
            pin.RenderTransformOrigin = new Point(.5, .5);
            pin.RenderTransform = new RotateTransform(35);
        }
        pinButton.Content = pin;
        pinButton.Background = Topmost ? B("#463028") : Brushes.Transparent;
        string label = Topmost ? "取消置顶" : "窗口置顶";
        AutomationProperties.SetName(pinButton, label);
    }

    void DrawHeader()
    {
        editing = false; query = "";
        var tools = GridOf(-1, 26, 26, 26);
        var left = Row();
        left.HorizontalAlignment = HorizontalAlignment.Left;
        if (view == "all")
        {
            var mark = new Image { Source = Icon, Width = 20, Height = 20, Cursor = Cursors.SizeAll };
            RenderOptions.SetBitmapScalingMode(mark, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(mark, "Worklog · 拖动窗口");
            left.Children.Add(Gap(mark, r: 5));
        }
        count = Text("0", 11, view == "all" ? "#C9CDD7" : Accent, true);
        var badge = new Border
        {
            Background = B(view == "all" ? "#34363F" : "#463028"),
            CornerRadius = new CornerRadius(5),
            Height = 18,
            Padding = new Thickness(5, 0, 5, 0),
            Child = count,
            VerticalAlignment = VerticalAlignment.Center
        };
        var filterLabel = Row();
        if (view != "all")
            filterLabel.Children.Add(Gap(Text(labels[filters.IndexOf(view)], 11, Accent), r: 4));
        filterLabel.Children.Add(badge);
        filterLabel.Children.Add(Gap(Glyph("down", Muted, 12), 2));
        filterButton = Btn(filterLabel, "任务筛选", ViewMenu, height: 26);
        filterButton.Padding = new Thickness(2, 0, 2, 0);
        left.Children.Add(filterButton);
        left.Children.Add(Gap(Btn(Mark("plus", "#E96A39", 21), "新建任务 · N", QuickAdd, 26, 26), 4));
        Place(tools, 0, left);

        var actions = new (string Icon, string Label, Action Run)[] {
            ("search", "搜索 · Ctrl K", () => Input(false)),
            ("notes", "便签 · B 新建", () => Editors.Notes(this, store)),
            ("more", "更多", More)
        };
        int column = 1;
        foreach (var (glyph, label, run) in actions)
            Place(tools, column++, Btn(Glyph(glyph, "#B3B5C1"), label, () => ActionSafe(run), 25, 26));
        headerContent.Child = tools;
    }

    // A click on a title-bar icon is a command. A drag from the same spot
    // moves the window after the system drag threshold. Never capture text selection.
    internal bool CanDragFrom(DependencyObject? source, out bool overButton)
    {
        overButton = false;
        while (source is Visual)
        {
            if (source is TextBoxBase or ScrollBar || source == notice) return false;
            if (source is ButtonBase) overButton = true;
            if (source == headerContent && editing) return false;
            if (source == header) return true;
            if (source == rows && overButton) return false;
            if (source is Grid { Tag: string } row && row.Parent == rows) return false;
            if (source == scroll || source == footer) return !overButton;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    void WindowPress(object sender, MouseButtonEventArgs e)
    {
        buttonPress = null;
        if (!CanDragFrom(e.OriginalSource as DependencyObject, out bool onButton)) return;
        if (onButton)
        {
            buttonPress = e.GetPosition(this);
            return;
        }
        if (Keyboard.FocusedElement is ButtonBase or ProgressRow.Editor) root.Focus();
        e.Handled = true;
        MoveWindow();
    }

    void WindowDrag(object sender, MouseEventArgs e)
    {
        if (buttonPress is not Point start) return;
        if (e.LeftButton != MouseButtonState.Pressed) { buttonPress = null; return; }
        var offset = e.GetPosition(this) - start;
        if (Math.Abs(offset.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(offset.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        buttonPress = null;
        if (Mouse.Captured is not ButtonBase button || !header.IsAncestorOf(button)) return;
        e.Handled = true;
        button.ReleaseMouseCapture();
        MoveWindow();
    }

    void MoveWindow()
    {
        popup.IsOpen = false;
        if (Mouse.LeftButton != MouseButtonState.Pressed) return;
        DragMove();
        Fit();
        try { File.WriteAllText(coords, $"{(int)Left},{(int)Top}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn(ex); }
    }
}
