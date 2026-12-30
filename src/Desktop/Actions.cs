using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Worklog.Core;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

internal sealed partial class MainWindow
{
    void ShowPopup(FrameworkElement anchor, FrameworkElement content, double width = 155, bool above = false)
    {
        popup.IsOpen = false;
        var surface = new Border
        {
            Width = width,
            Background = B("#23242A"),
            BorderBrush = B("#41434B"),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(5),
            BorderThickness = new Thickness(1),
            Child = content
        };
        surface.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; } };
        popup.PlacementTarget = anchor; popup.Placement = above ? PlacementMode.Top : PlacementMode.Bottom;
        popup.VerticalOffset = above ? -2 : 1; popup.HorizontalOffset = Math.Max(0, anchor.ActualWidth - width);
        popup.Child = surface; popup.IsOpen = true;
    }
    Button Option(string text, Action action, string? suffix = null, bool active = false)
    {
        var line = GridOf(-1, 30);
        Place(line, 0, Text(text, 12, active ? Accent : Ink));
        var detail = Text(suffix ?? (active ? "✓" : ""), 11.5, active ? Accent : Muted); detail.HorizontalAlignment = HorizontalAlignment.Right;
        Place(line, 1, detail);
        var item = Btn(line, text, () =>
        {
            popup.IsOpen = false;
            Dispatcher.BeginInvoke(new Action(() => ActionSafe(action)));
        }, height: 28);
        item.HorizontalContentAlignment = HorizontalAlignment.Stretch; item.Padding = new Thickness(7, 0, 7, 0);
        return item;
    }
    void Choice(FrameworkElement anchor, string[] choices, string current, Action<string> apply)
    {
        var list = new StackPanel();
        foreach (var c in choices) list.Children.Add(Option(c, () => apply(c), active: c == current));
        ShowPopup(anchor, list, 120);
    }
    void ViewMenu()
    {
        var list = new StackPanel();
        for (int i = 0; i < filters.Length; i++)
        {
            var key = filters[i]; var n = state.Tasks.Count(t => Match(t, key));
            list.Children.Add(Option(labels[i], () => SetView(key), n.ToString(), key == view));
        }
        ShowPopup(filterButton, list, 144);
    }
    void ItemMenu(FrameworkElement anchor, TaskItem t)
    {
        var list = new StackPanel();
        void ChangeStatus(string status)
        {
            if (status == t.Status) return;
            if (status != "done") { Patch(t, "status", status); return; }
            var saved = (TaskItem)store.Execute("task done", t.Id, new(), ifVersion: t.Version);
            Flash("任务已完结", () => store.Execute("task reopen", saved.Id, new(), ifVersion: saved.Version));
        }
        if (t.Status == "done")
            list.Children.Add(Option("重新打开", () => store.Execute("task reopen", t.Id, new(), ifVersion: t.Version)));
        foreach (var (key, title) in Store.StatusNames)
            list.Children.Add(Option(title, () => ChangeStatus(key), active: key == t.Status));
        list.Children.Add(new Border { Background = B("#404249"), Height = 1, Margin = new Thickness(3, 4, 3, 4) });
        list.Children.Add(Option("记进展", () => Editors.LogForm(this, store, taskId: t.Id)));
        list.Children.Add(Option("设提醒", () => Editors.TimerForm(this, store, t.Id)));
        list.Children.Add(Option("编辑", () => Editors.TaskForm(this, store, t.Id)));
        list.Children.Add(Option("删除", () =>
        {
            if (MessageBox.Show(this, "删除「" + t.Title + "」？日志和定时器将保留。", "Worklog",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK)
                store.Execute("task delete", t.Id, new() { ["yes"] = "true" }, ifVersion: t.Version);
        }));
        ShowPopup(anchor, list, 138);
    }
    void More()
    {
        void Toggle(string key, bool value) => store.Execute("config set", key, new() { ["value"] = (!value).ToString() });
        var c = state.Config;
        var commands = new StackPanel();
        void Add(string title, Action action, bool active = false) => commands.Children.Add(Option(title, action, active: active));
        Add("排序", () =>
        {
            var list = new StackPanel();
            foreach (var (key, label) in new[] { ("manual", "手动排序"), ("priority", "优先级"), ("due", "截止时间"), ("status", "状态"), ("progress", "进度"), ("recent", "最近更新") })
                list.Children.Add(Option(label, () =>
                {
                    store.Execute("config set", "taskSort", new() { ["value"] = key });
                    scroll.ScrollToTop();
                }, active: c.TaskSort == key));
            ShowPopup(header, list);
        });
        Add("已完结", () => SetView("done"));
        Add("工作日志", () => Editors.Logs(this, store));
        Add("自动记日志", () => Toggle("autoLog", c.AutoLog), c.AutoLog);
        Add("提醒音", () => Toggle("sound", c.Sound), c.Sound);
        Add("桌面伙伴", CompanionMenu);
        Add("额度设置", () => QuotaDialog.Open(this, store));
        Add("导出备份", Export);
        Add("导入备份", Import);
        Add("检查更新", ShowUpdateCheck);
        Add("隐藏到托盘", Conceal);
        Add("退出", Quit);
        ShowPopup(header, commands, 155);
    }
    void Export()
    {
        var save = new SaveFileDialog { FileName = $"Worklog-{DateTime.Today:yyyy-MM-dd}.json", Filter = "JSON 备份|*.json" };
        if (save.ShowDialog(this) != true) return;
        string path = save.FileName, temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(store.Snapshot(), Store.Json));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        Flash("已导出备份");
    }
    void Import()
    {
        var file = new OpenFileDialog { Filter = "JSON 备份|*.json" };
        if (file.ShowDialog(this) != true) return;
        var args = new Dictionary<string, string> { { "payload", File.ReadAllText(file.FileName) }, { "yes", "true" } };
        long version = state.Revision;
        store.Execute("data import", null, args, true, version);
        if (MessageBox.Show(this, "导入会替换工作记录，原数据将自动备份。确认导入？", "Worklog",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        store.Execute("data import", null, args, ifVersion: version); SetView("all"); Flash("备份已导入");
    }

    sealed class ProgressSlider : Slider
    {
        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonDown(e);
            // Move-to-point consumes track presses. Let the thumb start its native drag
            // from the new position, leaving direct presses on the thumb alone.
            if (!e.Handled || GetTemplateChild("PART_Track") is not Track { Thumb: { } thumb }) return;
            UpdateLayout();
            thumb.RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, MouseButton.Left)
            {
                RoutedEvent = MouseLeftButtonDownEvent
            });
        }
    }

    void Progress(FrameworkElement anchor, TaskItem t)
    {
        var content = new StackPanel { Margin = new Thickness(6) };
        var info = Text($"进度   {t.Progress}%", 12, Ink, true);
        var meter = new ProgressSlider
        {
            Minimum = 0,
            Maximum = 100,
            Value = t.Progress,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            Margin = new Thickness(0, 6, 0, 6),
            IsMoveToPointEnabled = true
        };
        meter.ValueChanged += (_, _) => info.Text = $"进度   {meter.Value:0}%";
        // Releasing the thumb outside the popup must not discard the pending value.
        meter.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => popup.StaysOpen = true));
        meter.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => popup.StaysOpen = false));
        content.Children.Add(info); content.Children.Add(meter);
        var buttons = new UniformGrid { Rows = 1 };
        void Commit(int value) { popup.IsOpen = false; ActionSafe(() => Patch(t, "progress", value.ToString())); }
        foreach (int n in new[] { 0, 25, 50, 75, 100 }) buttons.Children.Add(Btn(Text(n + "%", 11, Muted), "进度 " + n + "%", () => Commit(n)));
        content.Children.Add(buttons);
        content.Children.Add(Btn(Text("保存", 12, Accent), "保存进度", () => Commit((int)meter.Value)));
        ShowPopup(anchor, content, 232);
    }
    static string? AccountBrand(QuotaAccount account)
    {
        if (account.Platform.Contains("anthropic", StringComparison.OrdinalIgnoreCase)) return "Claude";
        if (account.Platform.Contains("openai", StringComparison.OrdinalIgnoreCase)) return "ChatGPT";
        return null;
    }
    readonly Border footerContent = new();
    readonly FrameworkElement refreshIcon = Glyph("refresh", "#B7BCC8", 15);
    Button refreshButton = null!;
    TimerDial? alarmDial;

    void ConfigureFooter()
    {
        // Keep the hit target fixed when timer text or quota percentages change width.
        var bar = GridOf(0, -1, 0);
        bar.ColumnDefinitions[0].Width = bar.ColumnDefinitions[2].Width = GridLength.Auto;
        Place(bar, 0, timerControls);
        Place(bar, 1, footerContent);
        refreshButton = Btn(refreshIcon, "刷新 7d 额度", () => RefreshQuota(manual: true), 24, 25);
        AutomationProperties.SetAutomationId(refreshButton, "RefreshQuota");
        refreshButton.Margin = new Thickness(4, 0, -4, 0);
        Place(bar, 2, refreshButton);
        footer.Child = bar;
    }

    // Use the same order in the footer and the full list. Paused timers have no EndAt.
    internal static IEnumerable<TimerItem> ActiveTimers(State state) => state.Timers
        .Where(t => t.Status is "running" or "paused")
        .OrderBy(t => t.Status == "paused")
        .ThenBy(t => t.Status == "paused" ? t.Remaining : t.EndAt)
        .ThenBy(t => t.Id.Length).ThenBy(t => t.Id, StringComparer.Ordinal);

    Editors.TimerPanel timerPanel = null!;
    Grid timerSlot = null!;
    readonly Border timerControls = new() { MaxWidth = 105, HorizontalAlignment = HorizontalAlignment.Left };
    bool TimersExpanded => timerSlot.Visibility == Visibility.Visible;
    bool editingTimer;

    void ConfigureTimerList()
    {
        timerPanel = new Editors.TimerPanel(this, store, RunTimerAction);
        timerSlot = timerPanel.WithPointer();
        timerSlot.Visibility = Visibility.Collapsed;
        Grid.SetRow(timerSlot, 2);
        root.Children.Add(timerSlot);
        PreviewMouseDown += (_, e) =>
        {
            if (!TimersExpanded || e.OriginalSource is not Visual hit ||
                timerSlot.IsAncestorOf(hit) || timerControls.IsAncestorOf(hit) ||
                timerPanel.Options.Child?.IsAncestorOf(hit) == true) return;
            CollapseTimers();
        };
        Deactivated += (_, _) =>
        {
            if (!editingTimer && !timerPanel.Options.IsOpen) CollapseTimers();
        };
    }

    void RunTimerAction(Action action)
    {
        // An owned editor temporarily deactivates this window. Keep the list open on return.
        editingTimer = true;
        try { ActionSafe(action); }
        finally { editingTimer = false; }
    }

    void CollapseTimers()
    {
        if (!TimersExpanded) return;
        timerSlot.Visibility = Visibility.Collapsed;
        DrawTimerControls();
    }

    void ExpandTimers()
    {
        timerPanel.ResetScroll();
        timerSlot.Visibility = Visibility.Visible;
        DrawTimerControls();
    }

    void DrawTimerControls()
    {
        var timers = ActiveTimers(state).ToArray();
        activeTimer = timers.FirstOrDefault();
        if (activeTimer == null) timerSlot.Visibility = Visibility.Collapsed;
        alarmDial = null;
        remaining = null;
        void Create() => RunTimerAction(() => Editors.TimerForm(this, store));
        if (TimersExpanded)
        {
            timerPanel.Populate(timers);
            timerControls.Child = Editors.TimerPanel.Controls(timers.Length, CollapseTimers, Create);
            UpdateClock();
            return;
        }
        string tone = activeTimer?.Status == "running" ? Accent : Muted;
        alarmDial = activeTimer is { Mode: "alarm" } alarm ? new TimerDial(alarm, 19, tone) : null;
        remaining = activeTimer is { Mode: "countdown" } ? Text("", 11.5, tone, true) : null;
        FrameworkElement content = alarmDial ?? Glyph("timer", tone, activeTimer == null ? 17 : 15);
        if (activeTimer != null)
        {
            var caption = remaining ?? Text(activeTimer.Title, 12, tone, true);
            // Bound the text so it ellipsizes before reaching the quota controls.
            caption.MaxWidth = alarmDial != null ? 80 : 70;
            content = Row(content, Gap(caption, alarmDial != null ? 6 : 4));
        }
        UpdateClock();
        var open = Btn(content, activeTimer?.Title ?? "定时器", activeTimer == null ? Create : ExpandTimers,
            width: activeTimer == null ? 28 : null, height: 28);
        if (activeTimer == null) open.Margin = new Thickness(-5, 0, 0, 0);
        AutomationProperties.SetAutomationId(open, "FooterTimer");
        AutomationProperties.SetHelpText(open, activeTimer == null ? "新建计时器" : "查看全部计时器");
        var clock = Row(open);
        if (activeTimer is { Mode: "countdown" } timer)
        {
            bool pause = timer.Status == "running";
            clock.Children.Add(Btn(Glyph(pause ? "pause" : "play", tone, 11), pause ? "暂停" : "继续",
                () => ActionSafe(() => store.Execute("timer " + (pause ? "pause" : "resume"), timer.Id, new(), ifVersion: timer.Version)), 16, 20));
        }
        timerControls.Child = clock;
    }

    void DrawFooter()
    {
        DrawTimerControls();
        var weekly = Row(Text("7d", 10, "#969BA8"));
        var selected = state.SelectedAccounts.Select(id => state.Accounts.Find(x => x.Id == id)).OfType<QuotaAccount>().ToList();
        var accessibleSummary = new List<string> { "Sub2API · 7d 已用" };
        if (state.QuotaError != null) accessibleSummary.Add(state.QuotaError);
        if (selected.Count == 0) weekly.Children.Add(Gap(Text("额度设置", 11, Muted), 5));
        int shown = 0;
        foreach (var acc in selected)
        {
            var value = acc.Windows.Find(w => w.Label == "7d");
            string used = value == null ? "—" : $"{value.Used:0}%";
            var hue = value == null || acc.Stale ? Muted : value.Used >= 90 ? Red : value.Used >= 70 ? Amber : Green;
            if (shown++ < 2)
            {
                weekly.Children.Add(Gap(UsageRing(value?.Used ?? 0, hue), 10, 4));
                string? brand = AccountBrand(acc);
                if (brand != null) weekly.Children.Add(ProviderIcon(brand));
                if (brand == null || selected.Take(2).Count(a => AccountBrand(a) == brand) > 1)
                {
                    var name = brand == null && acc.Name.Length <= 6 ? acc.Name : "#" + acc.Id;
                    var label = Text(name, 10.5, "#C1C6D0");
                    label.MaxWidth = selected.Count > 2 ? 30 : 40;
                    weekly.Children.Add(Gap(label, brand == null ? 0 : 2));
                }
                weekly.Children.Add(Gap(Text((acc.Stale ? "旧" : "") + used, 11, acc.Stale ? Amber : Ink, true), 3));
            }
            accessibleSummary.Add($"{acc.Name}  #{acc.Id} · {used}" + (acc.Stale ? "（旧数据）" : ""));
            if (acc.SampledAt > 0) accessibleSummary.Add("采样 " + DateTimeOffset.FromUnixTimeMilliseconds(acc.SampledAt).LocalDateTime.ToString("MM-dd HH:mm"));
            if (value?.ResetAt > 0) accessibleSummary.Add("重置 " + DateTimeOffset.FromUnixTimeMilliseconds(value.ResetAt).LocalDateTime.ToString("MM-dd HH:mm"));
        }
        if (selected.Count > 2) weekly.Children.Add(Gap(Text("+" + (selected.Count - 2), 10, Muted), 4));
        var scaled = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = weekly };
        var quota = Btn(scaled, string.Join("\n", accessibleSummary), () => ActionSafe(() => QuotaDialog.Open(this, store)), height: 27);
        quota.HorizontalAlignment = HorizontalAlignment.Right;
        quota.HorizontalContentAlignment = HorizontalAlignment.Right;
        footerContent.Child = quota;
        refreshButton.Visibility = selected.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    void UpdateClock()
    {
        if (TimersExpanded) timerPanel.Refresh();
        alarmDial?.Refresh();
        if (activeTimer != null && remaining != null)
            remaining.Text = Editors.TimerPanel.Countdown(activeTimer, Store.Now);
    }
}
