using System;
using System.Collections.Generic;
using System.Globalization;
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
        foreach (var (key, title) in Store.StatusNames)
            list.Children.Add(Option(title, () => Patch(t, "status", key), active: key == t.Status));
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
        Add("自动记日志", () => Toggle("autoLog", c.AutoLog), c.AutoLog);
        Add("提醒音", () => Toggle("sound", c.Sound), c.Sound);
        Add("额度设置", () => QuotaDialog.Open(this, store));
        Add("导出备份", Export);
        Add("导入备份", Import);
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
    void Progress(FrameworkElement anchor, TaskItem t)
    {
        var content = new StackPanel { Margin = new Thickness(6) };
        var info = Text($"进度   {t.Progress}%", 12, Ink, true);
        var meter = new Slider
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
        content.Children.Add(info); content.Children.Add(meter);
        var buttons = new UniformGrid { Rows = 1 };
        void Commit(int value) { popup.IsOpen = false; ActionSafe(() => Patch(t, "progress", value.ToString())); }
        foreach (int n in new[] { 0, 25, 50, 75, 100 }) buttons.Children.Add(Btn(Text(n + "%", 11, Muted), "进度 " + n + "%", () => Commit(n)));
        content.Children.Add(buttons);
        content.Children.Add(Btn(Text("保存", 12, Accent), "保存进度", () => Commit((int)meter.Value)));
        ShowPopup(anchor, content, 232);
    }
    void Deadline(FrameworkElement anchor, TaskItem t)
    {
        var panel = new StackPanel { Margin = new Thickness(3) };
        var box = new TextBox
        {
            Text = t.Due.Replace('T', ' '),
            Foreground = B(Ink),
            Background = B(Hover),
            CaretBrush = B(Ink),
            BorderBrush = B("#464853"),
            Padding = new Thickness(6),
            FontSize = 12
        };
        AutomationProperties.SetName(box, "截止时间 YYYY-MM-DD HH:mm");
        panel.Children.Add(box);
        var buttons = new UniformGrid { Rows = 1, Margin = new Thickness(0, 6, 0, 0) };
        void Commit(string date)
        {
            try
            {
                Patch(t, "due", date.Trim().Replace(' ', 'T')); popup.IsOpen = false; Reload();
            }
            catch (WorklogException e) { box.BorderBrush = B(Red); box.Focus(); box.SelectAll(); Flash(e.Message); }
        }
        void Day(int delta)
        {
            var hour = DateTime.TryParse(box.Text, out var date) ? date.ToString("HH:mm") : "18:00";
            box.Text = DateTime.Today.AddDays(delta).ToString("yyyy-MM-dd ") + hour;
        }
        buttons.Children.Add(Btn(Text("今天"), "今天", () => Day(0)));
        buttons.Children.Add(Btn(Text("明天"), "明天", () => Day(1)));
        buttons.Children.Add(Btn(Text("清除", 12, Muted), "清除", () => Commit("")));
        buttons.Children.Add(Btn(Text("保存", 12, Accent), "保存", () => Commit(box.Text)));
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(box.Text); };
        panel.Children.Add(buttons); ShowPopup(anchor, panel, 228);
        box.Focus(); box.SelectAll();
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

    void ConfigureFooter()
    {
        // Keep the hit target fixed when timer text or quota percentages change width.
        var bar = GridOf(-1, 0);
        bar.ColumnDefinitions[1].Width = GridLength.Auto;
        Place(bar, 0, footerContent);
        refreshButton = Btn(refreshIcon, "刷新 7d 额度", () => RefreshQuota(manual: true), 24, 25);
        AutomationProperties.SetAutomationId(refreshButton, "RefreshQuota");
        refreshButton.Margin = new Thickness(4, 0, -4, 0);
        Place(bar, 1, refreshButton);
        footer.Child = bar;
    }

    void DrawFooter()
    {
        var line = GridOf(105, -1);
        line.ColumnDefinitions[0].Width = GridLength.Auto;
        var active = state.Timers.Where(t => t.Status != "finished").OrderBy(t => t.Status == "paused").ThenBy(t => t.EndAt).ToList();
        activeTimer = active.FirstOrDefault();
        string tone = activeTimer?.Status == "running" ? Accent : Muted;
        remaining = Text("--:--", 11.5, tone, true); UpdateClock();
        var clock = Row(Btn(Row(Glyph("timer", tone, 14), Gap(remaining, 4)),
            activeTimer?.Title ?? "定时器", () => ActionSafe(() => Editors.TimerForm(this, store)), height: 24));
        if (activeTimer is { Mode: "countdown" } timer)
        {
            bool pause = timer.Status == "running";
            clock.Children.Add(Btn(Glyph(pause ? "pause" : "play", tone, 11), pause ? "暂停" : "继续",
                () => ActionSafe(() => store.Execute("timer " + (pause ? "pause" : "resume"), timer.Id, new(), ifVersion: timer.Version)), 16, 20));
        }
        if (active.Count > 1) clock.Children.Add(Text("+" + (active.Count - 1), 10, Muted));
        clock.HorizontalAlignment = HorizontalAlignment.Left;
        clock.MaxWidth = 105;
        Place(line, 0, clock);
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
        Place(line, 1, quota);
        refreshButton.Visibility = selected.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        footerContent.Child = line;
    }
    void UpdateClock()
    {
        if (activeTimer == null || remaining == null) return;
        long seconds = Math.Max(0, ((activeTimer.Status == "paused" ? activeTimer.Remaining : activeTimer.EndAt - Store.Now) + 999) / 1000);
        remaining.Text = seconds >= 86400 ? $"{seconds / 86400}天{seconds / 3600 % 24:00}时" :
            (seconds >= 3600 ? $"{seconds / 3600:00}:" : "") + $"{seconds / 60 % 60:00}:{seconds % 60:00}";
    }
}
