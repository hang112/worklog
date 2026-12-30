using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Worklog.Core;
using Forms = System.Windows.Forms;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

internal sealed partial class MainWindow : Window
{
    readonly Store store;
    readonly EventWaitHandle showSignal, hideSignal, quitSignal;
    readonly DispatcherTimer heartbeat = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly DispatcherTimer clearNotice = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly Dictionary<string, Reminder> alerts = new();
    readonly Forms.NotifyIcon tray;
    readonly DesktopCompanion companion;
    readonly Grid root = new();
    readonly Border header = new(), footer = new();
    readonly StackPanel rows = new();
    readonly ScrollViewer scroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false
    };
    readonly Border thumb = new()
    {
        Width = 2,
        Background = B("#53565F"),
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        CornerRadius = new CornerRadius(2),
        IsHitTestVisible = false
    };
    readonly Border notice = new()
    {
        Background = B("#393B44"),
        CornerRadius = new CornerRadius(7),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        MaxWidth = 276,
        Padding = new Thickness(10, 7, 10, 7),
        Margin = new Thickness(0, 0, 0, 6),
        Visibility = Visibility.Collapsed
    };
    readonly Popup popup = new() { AllowsTransparency = true, StaysOpen = false, PopupAnimation = PopupAnimation.None };
    State state;
    string view = "all", query = "";
    readonly string[] labels = ["全部任务", "今日截止", "已逾期", .. Store.StatusNames.Values];
    readonly string[] filters = ["all", "today", "late", .. Store.StatusNames.Keys];
    Dictionary<string, LogEntry[]> currentUpdates = new();
    TextBlock count = Text("0", 10.5, "#B9BDCA", true);
    TextBlock? remaining;
    TimerItem? activeTimer;
    bool quitting, busyQuota, editing;
    long lastQuotaTry;
    DateTime lastMinute = DateTime.Now;
    readonly string coords = System.IO.Path.Combine(Store.Home, "window.txt");

    public MainWindow(Store source, EventWaitHandle wake, string name)
    {
        store = source; showSignal = wake;
        hideSignal = new(false, EventResetMode.AutoReset, name + "-hide");
        quitSignal = new(false, EventResetMode.AutoReset, name + "-quit");
        state = source.Snapshot();
        Title = "Worklog";
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanMinimize;
        Background = Brushes.Transparent; AllowsTransparency = true;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"); FontSize = 12;
        Foreground = B(Ink); UseLayoutRounding = true; SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Width = 300; Height = 400;
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 24; Top = area.Top + Math.Max(12, (area.Height - Height) / 3);
        if (File.Exists(coords))
        {
            var pair = File.ReadAllText(coords).Split(',');
            if (pair.Length == 2 && int.TryParse(pair[0], out int x) && int.TryParse(pair[1], out int y))
            {
                Left = x; Top = y;
            }
        }
        root.RowDefinitions.Add(new() { Height = new GridLength(45) });
        root.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = new GridLength(33) });
        foreach (var (edge, top) in new[] { (header, true), (footer, false) })
        {
            edge.Background = B(Bar); edge.BorderBrush = B(Line);
            edge.CornerRadius = top ? new CornerRadius(11, 11, 0, 0) : new CornerRadius(0, 0, 11, 11);
            edge.BorderThickness = top ? new Thickness(0, 0, 0, 1) : new Thickness(0, 1, 0, 0);
            edge.Padding = new Thickness(10, 0, 10, 0); Grid.SetRow(edge, top ? 0 : 3); root.Children.Add(edge);
        }
        ConfigureTitleBar();
        ConfigureFooter();
        ConfigureTimerList();
        scroll.Background = Brushes.Transparent;
        scroll.Content = rows;
        ConfigureTaskDrag();
        foreach (var el in new FrameworkElement[] { scroll, thumb, notice }) { Grid.SetRow(el, 1); root.Children.Add(el); }
        scroll.ScrollChanged += (_, _) => UpdateScroll();
        Content = new Border
        {
            Background = B(Bg),
            BorderBrush = B("#404249"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Child = root
        };
        clearNotice.Tick += (_, _) => { notice.Visibility = Visibility.Collapsed; clearNotice.Stop(); };
        KeyDown += Keys;
        Deactivated += (_, _) => { if (popup.IsOpen && !popup.IsKeyboardFocusWithin) popup.IsOpen = false; };
        var menu = new Forms.ContextMenuStrip { ShowItemToolTips = false };
        menu.Items.Add("显示 Worklog", null, (_, _) => Reveal());
        menu.Items.Add("新建任务", null, (_, _) => { Reveal(); ActionSafe(QuickAdd); });
        menu.Items.Add("定时器", null, (_, _) => { Reveal(); ActionSafe(() => Editors.TimerForm(this, store)); });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 Worklog", null, (_, _) => Quit());
        // Use the same multi-size artwork for the window, title bar and notification area.
        using var iconData = typeof(MainWindow).Assembly.GetManifestResourceStream("Worklog.ico")!;
        var icons = new IconBitmapDecoder(iconData, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Icon = icons.Frames.MaxBy(frame => frame.PixelWidth);
        iconData.Position = 0;
        tray = new Forms.NotifyIcon
        {
            Text = "Worklog",
            Icon = new System.Drawing.Icon(iconData, Forms.SystemInformation.SmallIconSize),
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Reveal(); };
        tray.BalloonTipClicked += (_, _) => Reveal();
        companion = new DesktopCompanion(this);
        DrawHeader(); RenderState();
        heartbeat.Tick += (_, _) => Tick();
        heartbeat.Start();
        SystemEventsSetup();
    }
    void SystemEventsSetup()
    {
        Loaded += (_, _) => Fit();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Fit);
        Closed += (_, _) =>
        {
            heartbeat.Stop(); clearNotice.Stop(); tray.Visible = false;
            TimerSounds.StopAll();
            tray.Icon?.Dispose(); tray.Dispose();
            hideSignal.Dispose(); quitSignal.Dispose();
        };
        Closing += (_, e) =>
        {
            if (quitting) return;
            e.Cancel = true; Conceal();
        };
    }
    public void Reveal()
    {
        if (!IsVisible) { ShowInTaskbar = true; Show(); Fit(); }
        WindowState = WindowState.Normal;
        Activate();
        foreach (Window w in OwnedWindows) if (w.IsVisible) w.Activate();
    }
    void Conceal()
    {
        popup.IsOpen = false;
        if (!IsEnabled) return;
        EndTaskDrag(false);
        CollapseTimers();
        Hide();
        ShowInTaskbar = false;
    }
    void Quit()
    {
        if (quitting) return;
        quitting = true; heartbeat.Stop(); popup.IsOpen = false;
        foreach (var w in alerts.Values) w.Close();
        Application.Current.Shutdown();
    }
    void Fit()
    {
        var area = SystemParameters.WorkArea;
        if (IsVisible && PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
        {
            var device = Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
            var transform = target.TransformFromDevice;
            area = new Rect(transform.Transform(new Point(device.Left, device.Top)), transform.Transform(new Point(device.Right, device.Bottom)));
        }
        int listHeight = state.Tasks.Where(t => t.Status != "done").Sum(t => RowHeight(t));
        double clearance = companion.Enabled && IsVisible ? companion.Clearance : 0;
        Height = Math.Min(Math.Max(0, area.Height - clearance), 80 + Math.Clamp(listHeight, 320, 480));
        // Wait for a real HWND before constraining saved coordinates to a monitor.
        if (!IsVisible) return;
        if (Left + Width < area.Left || Left > area.Right) Left = area.Right - Width - 18;
        Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width));
        Top = Math.Clamp(Top, area.Top + clearance, Math.Max(area.Top + clearance, area.Bottom - Height));
    }
    void UpdateScroll()
    {
        if (scroll.ExtentHeight <= scroll.ViewportHeight || scroll.ViewportHeight <= 10) { thumb.Visibility = Visibility.Hidden; return; }
        double ratio = (scroll.ViewportHeight - 8) / scroll.ExtentHeight;
        thumb.Visibility = Visibility.Visible; thumb.Height = Math.Max(4, scroll.ViewportHeight * ratio);
        thumb.Margin = new Thickness(0, 4 + scroll.VerticalOffset * ratio, 1, 0);
    }
    public void Warn(Exception e)
    {
        string msg = e is WorklogException or ArgumentException ? e.Message : "操作失败，请检查数据目录和文件权限";
        Flash(msg);
    }
    internal void Flash(string message, Action? undo = null)
    {
        var caption = Text(message, 11.5);
        caption.TextWrapping = TextWrapping.Wrap;
        caption.MaxWidth = undo == null ? 246 : 186;
        notice.Child = undo == null ? caption : Row(caption, Gap(Btn(Text("撤销", 11.5, Accent), "撤销完结", () =>
        {
            notice.Visibility = Visibility.Collapsed; ActionSafe(undo);
        }, 35, 20), 7));
        notice.Visibility = Visibility.Visible; clearNotice.Stop(); clearNotice.Start();
    }
    void ActionSafe(Action action)
    {
        try { action(); Reload(); }
        catch (Exception e) when (e is WorklogException or ArgumentException or IOException or UnauthorizedAccessException or System.Data.Common.DbException)
        { Warn(e); Reload(); }
    }
    void RenderState()
    {
        currentUpdates = state.TaskUpdates()
            .GroupBy(l => l.TaskId).ToDictionary(g => g.Key, g => g.ToArray());
        SyncPin();
        Fit(); DrawRows(); DrawFooter();
    }
    void Reload()
    {
        if (store.ReadRevision() == state.Revision) return;
        state = store.Snapshot(); RenderState();
    }
    void Tick()
    {
        if (quitSignal.WaitOne(0)) { Quit(); return; }
        if (showSignal.WaitOne(0)) Reveal();
        if (hideSignal.WaitOne(0)) Conceal();
        try
        {
            Reload();
            // A blur save can run during MouseDown on a neighbouring control. Let that
            // click finish before replacing its target with a fresh task row.
            if (refreshRows && !editingProgress && Mouse.Captured == null) DrawRows();
            long now = Store.Now;
            if (state.Timers.Any(t => t.Status == "running" && t.EndAt <= now)) { store.ExpireTimers(); Reload(); }
            if (lastMinute.Minute != DateTime.Now.Minute || lastMinute.Date != DateTime.Today) { lastMinute = DateTime.Now; DrawRows(); }
            UpdateClock(); Deliver();
            var c = state.Config;
            if (!busyQuota && c.QuotaMinutes > 0 && c.QuotaServer != "" && state.SelectedAccounts.Count != 0 &&
                now - Math.Max(state.QuotaCheckedAt, lastQuotaTry) >= c.QuotaMinutes * 60000L)
                RefreshQuota();
        }
        catch (Exception ex) when (ex is WorklogException or System.Data.Common.DbException or IOException)
        {
            if (IsVisible && notice.Visibility != Visibility.Visible) Warn(ex);
        }
    }
    async void RefreshQuota(bool manual = false)
    {
        if (busyQuota || state.SelectedAccounts.Count == 0) return;
        busyQuota = true;
        lastQuotaTry = Store.Now;
        refreshButton.IsEnabled = false;
        var rotation = new RotateTransform();
        var spinner = Glyph("refresh", Accent, 15);
        spinner.RenderTransformOrigin = new Point(.5, .5);
        spinner.RenderTransform = rotation;
        refreshButton.Content = spinner;
        rotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(850))
        {
            RepeatBehavior = RepeatBehavior.Forever
        });
        bool success = false;
        try
        {
            // The service persists stale markers even on failure. Show those immediately.
            try { await Task.Run(() => store.Execute("quota refresh", null, new())); }
            finally { if (!quitting) Reload(); }
            success = state.QuotaError == null;
            if (manual && IsVisible && state.QuotaError is string error) Flash(error);
        }
        catch (Exception ex)
        {
            if (IsVisible && (manual || ex is not WorklogException)) Warn(ex);
        }
        finally
        {
            rotation.BeginAnimation(RotateTransform.AngleProperty, null);
            busyQuota = false;
            refreshButton.IsEnabled = true;
            refreshButton.Content = refreshIcon;
        }

        if (manual && success && IsVisible)
        {
            var check = Glyph("check", Green, 15);
            refreshButton.Content = check;
            await Task.Delay(1200);
            if (refreshButton.Content == check) refreshButton.Content = refreshIcon;
        }
    }
    void Deliver()
    {
        var area = SystemParameters.WorkArea;
        var due = state.Timers.Where(t => t.Notice && t.Status == "finished").OrderBy(t => t.FinishedAt).ToList();
        var pending = due.Take(Math.Max(1, (int)(area.Height - 8) / 126)).ToList();
        TimerSounds.Update(pending, state.Config.Sound, due);
        foreach (var (id, w) in alerts.ToArray())
            if (!pending.Any(t => t.Id == id && t.Version == w.TimerVersion))
            {
                w.Close(); alerts.Remove(id);
            }
        for (int i = 0; i < pending.Count; i++)
        {
            var t = pending[i];
            if (!alerts.TryGetValue(t.Id, out var w))
            {
                w = new Reminder(t, action =>
                {
                    if (action == "open") Reveal();
                    else ActionSafe(() => store.Execute("timer " + action, t.Id, new(), ifVersion: t.Version));
                    if (action != "open") Dispatcher.BeginInvoke(new Action(Deliver));
                });
                alerts.Add(t.Id, w);
                if (state.Config.Notify && !IsVisible) TrayBalloon.ShowSilent(tray, t.Title);
            }
            w.Left = area.Right - 316; w.Top = area.Bottom - 132 - i * 126;
            if (!w.IsVisible) w.Show();
        }
    }
}
