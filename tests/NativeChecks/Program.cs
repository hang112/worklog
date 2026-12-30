using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Worklog.Core;
using Worklog.Desktop;

class Checks
{
    static readonly string exe = Path.GetFullPath(Environment.GetEnvironmentVariable("WORKLOG_TEST_EXE") ?? "dist/worklog.exe");
    static string Run(params string[] arguments)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (string arg in arguments) info.ArgumentList.Add(arg);
        using var p = Process.Start(info)!;
        string output = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(5000) || p.ExitCode != 0) throw new Exception("CLI failed " + output);
        return output;
    }
    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--update-package", var zip, var version])
        {
            UpdateInstallChecks.Check(Path.GetDirectoryName(exe)!, Path.GetFullPath(zip), Version.Parse(version));
            return;
        }
        if (args is ["--install-fixture", var fixture, var fixtureVersion])
        {
            UpdateInstallChecks.Install(fixture, Version.Parse(fixtureVersion));
            return;
        }
        var home = Directory.CreateTempSubdirectory("worklog-native-checks-");
        Environment.SetEnvironmentVariable("WORKLOG_HOME", home.FullName);
        Environment.SetEnvironmentVariable("WORKLOG_NO_BACKGROUND", "1");
        Environment.SetEnvironmentVariable("NO_PROXY", "127.0.0.1,localhost");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var store = new Store();
        using var evt = new EventWaitHandle(false, EventResetMode.AutoReset);
        var window = new MainWindow(store, evt, "WorklogChecks-" + Guid.NewGuid().ToString("N"));
        var root = (FrameworkElement)window.Content;
        void Invoke(string method, params object[] args) => typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args);
        void Render(string name, int height)
        {
            Invoke("Tick");
            if (window.Width != 300 || window.Height != height) throw new Exception("Window height " + window.Height);
            var size = new Size(300, height);
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            Capture(root, name);
        }
        RenderTargetBitmap Capture(FrameworkElement view, string name)
        {
            view.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth * 2), (int)Math.Ceiling(view.ActualHeight * 2),
                192, 192, PixelFormats.Pbgra32);
            bitmap.Render(view);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(home.FullName, name + ".png")); encoder.Save(stream);
            return bitmap;
        }
        var header = (Border)typeof(MainWindow).GetField("header", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        Button Control(string id) => All<Button>(header).Single(b => AutomationProperties.GetAutomationId(b) == id);
        bool CanDrag(int x, int y)
        {
            var hit = VisualTreeHelper.HitTest(root, new Point(x, y))?.VisualHit;
            return window.CanDragFrom(hit, out _);
        }
        Render("empty", 400);
        var idleTimer = All<Button>(root).Single(b => AutomationProperties.GetAutomationId(b) == "FooterTimer");
        if (All<TextBlock>(idleTimer).Any() || !All<System.Windows.Shapes.Path>(idleTimer).Any() ||
            AutomationProperties.GetName(idleTimer) != "定时器" || idleTimer.ActualWidth < 28 ||
            idleTimer.ActualHeight < 28 || CanDrag(20, 383))
            throw new Exception("Idle timer must be an accessible icon-only button with a 28px hit area");
        var logo = All<Image>(header).Single(i => AutomationProperties.GetName(i) == "Worklog · 拖动窗口");
        if (window.Icon == null || logo.Source != window.Icon || logo.Width != 20 || logo.Height != 20)
            throw new Exception("Title bar must show the window icon at 20 x 20");
        if (All<TextBlock>(header).Any(t => t.Text == "当前任务")) throw new Exception("Unexpected header title");
        for (int x = 3; x < 297; x += 2)
            if (!CanDrag(x, 22)) throw new Exception("Non-draggable header at " + x);
        if (!CanDrag(150, 300)) throw new Exception("No drag on empty list");
        if (!CanDrag(150, 383)) throw new Exception("No drag on empty footer");
        var create = All<Button>(root).Single(b => Equals(AutomationProperties.GetName(b), "新建任务"));
        if (window.CanDragFrom(create, out _)) throw new Exception("Empty-state action intercepted by drag");
        Click(Control("PinWindow"));
        if (!window.Topmost || !store.Snapshot().Config.Topmost) throw new Exception("Pin was not saved");
        Render("pinned", 400);
        Run("config", "set", "topmost", "false");
        Invoke("Tick");
        if (window.Topmost || !Equals(AutomationProperties.GetName(Control("PinWindow")), "窗口置顶")) throw new Exception("Pin out of sync");
        string[] titles = ["优化素材库检索性能", "确认接口联调排期", "整理新版工作台需求", "工作台交互原型设计", "跟踪新版本上线表现", "收集设计评审反馈", "补充 API 接入文档", "申请测试环境权限", "接入自动化构建流程", "跟进 AI 工具使用情况", "准备本周项目周报"];
        int[] progress = [65, 80, 0, 40, 70, 60, 0, 50, 25, 35, 0];
        var batch = titles.Select((t, i) => new
        {
            command = "task add",
            title = t,
            status = i is 2 or 6 ? "todo" : "doing",
            priority = i == 0 ? "P0" : i <= 4 ? "P1" : i <= 9 ? "P2" : "P3",
            progress = progress[i],
            due = DateTime.Today.AddDays(i == 0 ? 0 : i == 1 ? -1 : i / 3).AddHours(i == 0 ? 16 : 18).AddMinutes(i == 0 ? 30 : 0).ToString("yyyy-MM-ddTHH:mm")
        });
        string file = Path.Combine(home.FullName, "batch.json");
        File.WriteAllText(file, JsonSerializer.Serialize(batch));
        Run("batch", "--input", file);
        Run("timer", "add", "--seconds", "1500");
        Render("tasks", 432);
        if (CanDrag(100, 62)) throw new Exception("Task intercepted by drag");
        // Test layout with synthetic readings held in the test window only.
        var mock = (State)typeof(MainWindow).GetField("state", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        mock.Accounts = [
            new(){Id=1,Name="测试 A",Platform="openai",Windows=[new(){Used=18}]},
            new(){Id=2,Name="测试 B",Platform="anthropic",Windows=[new(){Used=76}]}
        ];
        mock.SelectedAccounts = [2, 1];
        Invoke("DrawFooter");
        Render("quota", 432);
        var brands = All<System.Windows.Shapes.Path>(root).Select(AutomationProperties.GetName)
            .Where(name => name is "Claude" or "ChatGPT");
        if (!brands.SequenceEqual(new[] { "Claude", "ChatGPT" }) ||
            All<TextBlock>(root).Any(t => t.Text is "Claude" or "GPT" or "ChatGPT"))
            throw new Exception("Quota icons or order incorrect");
        var rows = (StackPanel)typeof(MainWindow).GetField("rows", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        if (All<FrameworkElement>(root).Any(element => element.ToolTip != null)) throw new Exception("Unexpected tooltip");
        static Button TitleButton(Grid row) => row.Children.OfType<Button>()
            .Single(b => Grid.GetRow(b) == 0 && Grid.GetColumn(b) == 1 && b.Content is TextBlock);
        static void CheckRow(Grid row, string status)
        {
            var cells = row.Children.Cast<UIElement>().ToArray();
            if (row.ColumnDefinitions.Count != 4 || cells.Any(c => Grid.GetColumn(c) >= 4))
                throw new Exception("Unexpected task columns");
            var icon = cells.Single(c => Grid.GetColumn(c) == 0);
            if (icon.IsHitTestVisible || icon.Focusable || All<ButtonBase>(icon).Any()) throw new Exception("Status icon must be read-only");
            if (AutomationProperties.GetItemStatus(TitleButton(row)) != Store.StatusNames[status])
                throw new Exception("Missing accessible status on task title");
            foreach (var (column, name) in new[] { (2, "优先级"), (3, "修改进度") })
                if (!cells.OfType<Button>().Any(b => Grid.GetColumn(b) == column && AutomationProperties.GetName(b) == name))
                    throw new Exception("Missing inline control: " + name);
        }
        var first = (Grid)rows.Children[0];
        string firstId = (string)first.Tag;
        var original = store.Snapshot().Tasks.Single(t => t.Id == firstId);
        CheckRow(first, original.Status);

        // Before Show(), transforms settle immediately. The source follows the pointer even
        // within one destination slot, and only the crossed rows should move out of its way.
        double Offset(int i) => rows.Children[i].RenderTransform?.Value.OffsetY ?? 0;
        void AssertRestingRows()
        {
            if (Enumerable.Range(0, rows.Children.Count).Any(i => Math.Abs(Offset(i)) > .1))
                throw new Exception("Cancelled drag left a displaced row");
        }
        var orderBeforeDrag = RowIds();
        long revisionBeforeDrag = store.ReadRevision();
        Invoke("PrepareTaskDrag", rows.Children[2], new Point(90, 80));
        Invoke("StartTaskDrag");
        Invoke("AimTaskDrag", new Point(90, 28));
        if (Math.Abs(Offset(2) + 52) > .1) throw new Exception("Source did not follow the pointer");
        Invoke("AimTaskDrag", new Point(90, 24));
        if (Math.Abs(Offset(2) + 56) > .1 || Math.Abs(Offset(0) - 32) > .1 ||
            Math.Abs(Offset(1) - 32) > .1 || Math.Abs(Offset(3)) > .1)
            throw new Exception("Incorrect upward drag offsets");
        Render("drag", 432);
        Invoke("AimTaskDrag", new Point(90, 151));
        if (Math.Abs(Offset(2) - 71) > .1 || Math.Abs(Offset(3) + 32) > .1 ||
            Math.Abs(Offset(4) + 32) > .1 || Math.Abs(Offset(1)) > .1)
            throw new Exception("Incorrect offsets after reversing direction");
        Render("drag-down", 432);
        Invoke("EndTaskDrag", false);
        AssertRestingRows();
        if (!orderBeforeDrag.SequenceEqual(RowIds()) || store.ReadRevision() != revisionBeforeDrag)
            throw new Exception("Preview changed the task order");
        // Only a task with a handwritten update gets extra height. Check both directions
        // across the midpoint of a neighbour of a different height.
        var entry = (LogEntry)store.Execute("log add", null, new() { ["task"] = firstId, ["text"] = "索引重建完成，等待复测" });
        Render("latest", 448);
        Invoke("PrepareTaskDrag", rows.Children[0], new Point(90, 12));
        Invoke("StartTaskDrag");
        Invoke("AimTaskDrag", new Point(90, 29));
        if (Offset(1) != -48) throw new Exception("Tall task should shift neighbour by 48");
        Invoke("EndTaskDrag", false);
        Render("latest", 448);
        Invoke("PrepareTaskDrag", rows.Children[1], new Point(90, 60));
        Invoke("StartTaskDrag");
        Invoke("AimTaskDrag", new Point(90, 37));
        if (Offset(0) != 0) throw new Exception("Crossed tall row too early");
        Invoke("AimTaskDrag", new Point(90, 35));
        if (Offset(0) != 32) throw new Exception("Short task should shift neighbour by 32");
        Invoke("EndTaskDrag", false);
        var second = (LogEntry)store.Execute("log add", null, new() { ["task"] = firstId, ["text"] = "等待产品验收" });
        Render("multiple-progress", 468);
        Invoke("PrepareTaskDrag", rows.Children[1], new Point(90, 82));
        Invoke("StartTaskDrag");
        Invoke("AimTaskDrag", new Point(90, 49));
        if (Offset(0) != 0) throw new Exception("Crossed multi-update task too early");
        Invoke("AimTaskDrag", new Point(90, 47));
        if (Offset(0) != 32) throw new Exception("Wrong midpoint for a task with two updates");
        Invoke("EndTaskDrag", false);
        store.Execute("log delete", second.Id, new() { ["yes"] = "true" });
        store.Execute("log delete", entry.Id, new() { ["yes"] = "true" });
        Render("compact", 432);
        // Drive the actual WPF controls. No Windows input injection or external accounts.
        void Pump() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static IEnumerable<T> All<T>(DependencyObject element) where T : DependencyObject
        {
            if (element is T match) yield return match;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                foreach (var child in All<T>(VisualTreeHelper.GetChild(element, i))) yield return child;
        }
        var popup = (Popup)typeof(MainWindow).GetField("popup", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Opacity = 0;
        window.Show(); Pump();
        string[] RowIds() => rows.Children.Cast<Grid>().Select(t => (string)t.Tag).ToArray();
        string[] CliIds() => JsonDocument.Parse(Run("task", "list")).RootElement.GetProperty("data")
            .EnumerateArray().Select(t => t.GetProperty("id").GetString()!).ToArray();
        Grid TaskRow(string taskId) => rows.Children.OfType<Grid>().Single(r => Equals(r.Tag, taskId));
        void Choose(string option)
        {
            Pump();
            if (!popup.IsOpen) throw new Exception("No menu for " + option);
            Click(All<Button>(popup.Child).Single(b => AutomationProperties.GetName(b) == option));
            Pump();
        }
        void CheckCompanion()
        {
            void Menu()
            {
                Click(All<Button>(header).Single(b => AutomationProperties.GetName(b) == "更多"));
                Choose("桌面伙伴");
                if (!popup.IsOpen) throw new Exception("Companion picker did not open");
            }
            var source = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(window)!;
            CompanionView Overlay() => PresentationSource.CurrentSources.Cast<PresentationSource>()
                .Select(s => s.RootVisual).OfType<CompanionView>().Single();
            void CheckPosition(bool portrait)
            {
                var view = Overlay();
                var expected = window.PointToScreen(new Point(window.ActualWidth * .7, 0));
                var actual = view.PointToScreen(new Point(view.ActualWidth / 2, view.ActualHeight));
                var dpi = VisualTreeHelper.GetDpi(window);
                if (Math.Abs(actual.X - expected.X) > 2 || Math.Abs(actual.Y - expected.Y) > 4 * dpi.DpiScaleY + 1 ||
                    (portrait ? view.ActualHeight < 110 || view.ActualWidth >= view.ActualHeight
                              : Math.Abs(view.ActualHeight - 74) > 1 || Math.Abs(view.ActualWidth - 90) > 1))
                    throw new Exception("Companion size or top-edge anchor did not follow the selected skin");
            }
            CompanionChecks.Registration(source.Handle, true);
            CheckPosition(false);
            Menu();
            Capture((FrameworkElement)popup.Child, "companion-skins");
            if (All<CompanionView>(popup.Child).Count() != 4 ||
                !All<Button>(popup.Child).Any(b => AutomationProperties.GetItemStatus(b) == "已选中" &&
                    AutomationProperties.GetName(b) == "暖橙")) throw new Exception("Expected four skins and default orange");
            Choose("芙宁娜");
            CheckPosition(true);
            if (CompanionSkin.ReadPreference() != ("furina", false)) throw new Exception("Furina not saved");
            Menu();
            if (!All<Button>(popup.Child).Any(b => AutomationProperties.GetName(b) == "芙宁娜" &&
                AutomationProperties.GetItemStatus(b) == "已选中")) throw new Exception("Furina not selected in picker");
            Capture((FrameworkElement)popup.Child, "companion-furina-selected");
            Choose("隐藏伙伴");
            CompanionChecks.Registration(source.Handle, false);
            if (CompanionSkin.ReadPreference() != ("furina", true)) throw new Exception("Hide lost Furina");
            Menu(); Choose("显示伙伴");
            CompanionChecks.Registration(source.Handle, true);
            CheckPosition(true);
            if (CompanionSkin.ReadPreference() != ("furina", false)) throw new Exception("Show lost Furina");
            Menu();
            Choose("冰蓝");
            CheckPosition(false);
            if (CompanionSkin.ReadPreference() != ("ice", false)) throw new Exception("Skin not saved");
            Menu(); Choose("隐藏伙伴");
            CompanionChecks.Registration(source.Handle, false);
            if (CompanionSkin.ReadPreference() != ("ice", true)) throw new Exception("Hide lost selected skin");
            Menu(); Choose("显示伙伴");
            CompanionChecks.Registration(source.Handle, true);
            if (CompanionSkin.ReadPreference() != ("ice", false)) throw new Exception("Show lost selected skin");
            Menu(); Choose("薄荷");
            CompanionChecks.Artwork(Capture);
            Menu(); Choose("紫罗兰");
            if (CompanionSkin.ReadPreference() != ("violet", false)) throw new Exception("External skin not selected");
            Menu(); Choose("暖橙");
            CompanionChecks.Registration(source.Handle, true);
        }
        void Filter(string label)
        {
            Click(All<Button>(header).Single(b => AutomationProperties.GetName(b) == "任务筛选"));
            Choose(label);
        }
        void ContextAction(Grid row, string action)
        {
            row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
            {
                RoutedEvent = UIElement.PreviewMouseRightButtonUpEvent
            });
            Choose(action);
        }
        void CheckDialogFocus(Button opener, string title)
        {
            if (!opener.Focus() || opener.FocusVisualStyle == null) throw new Exception("Button lost keyboard navigation");
            string? opened = null;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                var dialog = window.OwnedWindows.Cast<Window>().Single();
                opened = dialog.Title;
                if (title.StartsWith("任务详情") && !All<TextBox>(dialog).Any(b =>
                    AutomationProperties.GetName(b) == "截止时间" && b.Text == original.Due.Replace('T', ' ')))
                    throw new Exception("Deadline missing from task details");
                dialog.Close();
            }));
            Click(opener);
            Pump();
            if (opened != title) throw new Exception("Wrong dialog for " + title);
            // WPF can restore keyboard focus to the opener. Its base fill should
            // be unchanged, and a blank press must release the button focus.
            if (!opener.Focus()) throw new Exception("Could not restore focus for " + title);
            var surface = (Border)opener.Template.FindName("ButtonSurface", opener);
            if (surface.Background != (opener.IsMouseOver ? Ui.B(Ui.Hover) : opener.Background))
                throw new Exception("Lingering selection after " + title);
            var blank = (ScrollViewer)rows.Parent;
            var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = Mouse.PreviewMouseDownEvent
            };
            blank.RaiseEvent(press);
            if (opener.IsKeyboardFocused) throw new Exception("Blank press left focus on " + title);
        }
        window.Activate(); Pump();
        void CheckUpdateMenu(bool live)
        {
            UpdateChecks.Check();
            var saved = window.CheckRelease;
            void Open()
            {
                Click(All<Button>(header).Single(b => AutomationProperties.GetName(b) == "更多"));
                Pump();
                Capture((FrameworkElement)popup.Child, "update-menu");
                Choose("检查更新");
            }
            Button Retry() => All<Button>(popup.Child).Single(b => AutomationProperties.GetAutomationId(b) == "RetryUpdate");
            string Status() => All<TextBlock>(popup.Child).Single(t => AutomationProperties.GetAutomationId(t) == "UpdateStatus").Text;
            bool HasInstall() => All<Button>(popup.Child).Any(b => AutomationProperties.GetAutomationId(b) == "InstallUpdate");
            var pending = new TaskCompletionSource<UpdateResult>();
            CancellationToken token = default;
            int calls = 0;
            window.CheckRelease = cancellation => { token = cancellation; calls++; return pending.Task; };
            Open();
            if (!popup.IsOpen || Retry().IsEnabled || HasInstall() || !Status().Contains("正在检查"))
                throw new Exception("Unexpected initial release check state");
            Click(Retry()); Pump();
            if (calls != 1) throw new Exception("Duplicate update request");
            var release = new UpdateResult(UpdateStatus.Available, "v1.10.0", new ReleaseAsset(12, 12345, new string('1', 64)));
            pending.SetResult(release);
            Pump();
            if (!Retry().IsEnabled || !Status().Contains("v1.10.0") || !HasInstall())
                throw new Exception("Missing one-click update");
            Capture((FrameworkElement)popup.Child, "update-available");
            foreach (var state in new[] { UpdateStatus.Current, UpdateStatus.MissingPackage, UpdateStatus.AccessDenied,
                UpdateStatus.Timeout, UpdateStatus.NoRelease, UpdateStatus.Unverified })
            {
                pending = new();
                Click(Retry()); Pump();
                if (HasInstall()) throw new Exception("Stale update action while retrying");
                pending.SetResult(new(state, "v1.10.0")); Pump();
                if (HasInstall() || !Retry().IsEnabled || !popup.IsOpen) throw new Exception("Invalid result for " + state);
                Capture((FrameworkElement)popup.Child, "update-" + state);
            }
            pending = new();
            Click(Retry()); Pump();
            popup.IsOpen = false; Pump();
            if (!token.IsCancellationRequested) throw new Exception("Closing the panel must cancel the request");
            Click(All<Button>(header).Single(b => AutomationProperties.GetName(b) == "更多")); Pump();
            var more = popup.Child;
            pending.SetResult(new(UpdateStatus.Failed)); Pump();
            if (!popup.IsOpen || popup.Child != more || !All<Button>(more).Any(b => AutomationProperties.GetName(b) == "检查更新"))
                throw new Exception("A completed request replaced the next menu");
            popup.IsOpen = false; Pump();
            var savedInstaller = window.InstallRelease;
            window.CheckRelease = _ => Task.FromResult(release);
            void TryInstall(Exception? failure, string expected, string image)
            {
                int installs = 0;
                CancellationToken download = default;
                bool handoff = failure is System.ComponentModel.Win32Exception;
                var result = new TaskCompletionSource();
                window.InstallRelease = (info, progress, cancellation) =>
                {
                    if (info != release) throw new Exception("Wrong release");
                    installs++;
                    download = cancellation;
                    progress.Report(handoff ? 102 : failure == null ? 43 : 101);
                    if (handoff) return result.Task;
                    return failure == null ? Task.Delay(Timeout.Infinite, cancellation) : Task.FromException(failure);
                };
                Open();
                var action = All<Button>(popup.Child).Single(b => AutomationProperties.GetName(b) == "立即更新");
                string? caption = null;
                window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var dialog = window.OwnedWindows.Cast<Window>().Single();
                    Click(action); // A stale button cannot start a second install.
                    if (handoff)
                    {
                        dialog.Close();
                        if (download.IsCancellationRequested || !dialog.IsVisible)
                            throw new Exception("Cancellation after handoff must be locked");
                        result.SetException(failure!);
                        Pump();
                    }
                    caption = All<TextBlock>(dialog).Single(t => AutomationProperties.GetAutomationId(t) == "InstallStatus").Text;
                    Capture((FrameworkElement)dialog.Content, image);
                    Click(All<Button>(dialog).Single(b => AutomationProperties.GetName(b) == (failure == null ? "取消" : "关闭")));
                }));
                Click(action); Pump();
                if (installs != 1 || caption?.Contains(expected) != true || (failure == null && !download.IsCancellationRequested)
                    || window.OwnedWindows.Count != 0 || !window.IsVisible || !window.IsEnabled)
                    throw new Exception("Incorrect update dialog state: " + caption);
            }
            TryInstall(null, "43%", "update-downloading");
            TryInstall(new InvalidDataException("sensitive details"), "校验失败", "update-integrity");
            TryInstall(new System.Net.Http.HttpRequestException(), "下载失败", "update-network");
            TryInstall(new System.ComponentModel.Win32Exception(), "无法启动", "update-handoff");
            window.InstallRelease = savedInstaller;
            window.CheckRelease = saved;
            if (live)
            {
                Open();
                var deadline = Environment.TickCount64 + 20000;
                while (popup.IsOpen && !Retry().IsEnabled && Environment.TickCount64 < deadline) { Pump(); Thread.Sleep(15); }
                if (!popup.IsOpen || !Retry().IsEnabled) throw new Exception("Update check did not finish");
                Console.WriteLine("Live GitHub Releases result: " + Status());
                Capture((FrameworkElement)popup.Child, "update-live");
                popup.IsOpen = false; Pump();
            }
        }
        if (args.Contains("--updates-only") || args.Contains("--updates-live"))
        {
            CheckUpdateMenu(args.Contains("--updates-live"));
            // Last test only. Simulate the helper accepting the handoff and exercise normal shutdown.
            window.CheckRelease = _ => Task.FromResult(new UpdateResult(UpdateStatus.Available, "v1.10.0",
                new ReleaseAsset(12, 12345, new string('1', 64))));
            window.InstallRelease = (_, progress, _) => Task.Run(() => { progress.Report(100); progress.Report(101); progress.Report(102); });
            Invoke("ShowUpdateCheck"); Pump();
            Click(All<Button>(popup.Child).Single(b => AutomationProperties.GetName(b) == "立即更新"));
            if (!true.Equals(typeof(MainWindow).GetField("quitting", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)))
                throw new Exception("Accepted update must quit the old app");
            Console.WriteLine(home.FullName);
            Console.WriteLine("Release selection, matching ZIP, one-click action, progress, failures, retry, cancellation and shutdown passed.");
            return;
        }
        void CheckTimers() => TimerChecks.Check(window, store, (view, name) => Capture(view, name), Pump, () => Invoke("Tick"));
        if (args.Contains("--timers-only"))
        {
            CheckTimers();
            window.Hide();
            Console.WriteLine(home.FullName);
            Invoke("Quit");
            Console.WriteLine("Timer wheel input, dates, tones, simultaneous timers, management and footer passed.");
            return;
        }
        // Independent of desktop mouse capture, so this can also run in a locked session.
        if (args.Contains("--progress-only"))
        {
            CheckTaskProgress();
            window.Hide();
            Console.WriteLine(home.FullName);
            Invoke("Quit");
            Console.WriteLine("Progress hover, inline editing, main list strikethrough and restoration, history filtering and draft retention passed.");
            return;
        }
        CheckCompanion();
        if (args.Contains("--companion-only"))
        {
            window.Hide();
            Console.WriteLine(home.FullName);
            Invoke("Quit");
            Console.WriteLine("Companion input, portrait and robot animation, picker, placement and persistence passed.");
            return;
        }
        CheckDialogFocus(TitleButton(TaskRow(firstId)), "任务详情 · " + firstId);
        CheckDialogFocus(All<Button>(root).Single(b => AutomationProperties.GetName(b).StartsWith("Sub2API · 7d")), "Sub2API · 7d 额度");
        ContextAction(TaskRow(firstId), "已完结");
        if (RowIds().Contains(firstId) || !Run("task", "show", firstId).Contains("\"status\":\"done\""))
            throw new Exception("Context menu failed to complete task");
        Render("completed", 400);
        Filter("已完结");
        CheckRow(TaskRow(firstId), "done");
        ContextAction(TaskRow(firstId), "重新打开");
        var reopened = store.Snapshot().Tasks.Single(t => t.Id == firstId);
        if (reopened.Status != original.Status || reopened.Progress != original.Progress || reopened.Due != original.Due)
            throw new Exception("Reopen lost status, progress or deadline");
        Filter("全部任务");
        CheckRow(TaskRow(firstId), original.Status);
        Run("batch", "--input", file);
        Render("overflow", 560);
        Pump();
        void Drag(int from, int to, bool commit = true)
        {
            var row = (Grid)rows.Children[from];
            var start = new Point(90, from * 32 + 16);
            var button = TitleButton(row);
            if (!button.CaptureMouse()) throw new Exception("Could not capture task title");
            Invoke("PrepareTaskDrag", row, start);
            Invoke("ContinueTaskDrag", new Point(90, start.Y + 1));
            if (!button.IsMouseCaptured) throw new Exception("Tiny movement intercepted click");
            Invoke("ContinueTaskDrag", new Point(90, to * 32 + 16));
            if (button.IsMouseCaptured) throw new Exception("Drag failed to cancel click");
            if (commit) Invoke("EndTaskDrag", true);
            else
            {
                var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!,
                    Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                window.RaiseEvent(escape);
                if (!escape.Handled || !window.IsVisible) throw new Exception("Esc did not cancel drag");
            }
            Pump();
            AssertRestingRows();
        }
        var initial = RowIds();
        var previousRevision = store.ReadRevision();
        Drag(1, 4, false);
        Drag(1, -1);
        if (!initial.SequenceEqual(RowIds()) || store.ReadRevision() != previousRevision)
            throw new Exception("Cancelled drop persisted");
        Drag(0, 3);
        var shifted = initial.Skip(1).Take(3).Append(initial[0]).Concat(initial.Skip(4)).ToArray();
        if (!shifted.SequenceEqual(RowIds()) || !shifted.SequenceEqual(CliIds()))
            throw new Exception("Downward drag or CLI mismatch");
        Drag(3, 0);
        if (!initial.SequenceEqual(RowIds()) || !initial.SequenceEqual(CliIds()))
            throw new Exception("Upward drag or CLI mismatch");
        Filter("待办");
        if (rows.Children.Count != 4) throw new Exception("Status filter");
        var filtered = RowIds();
        Drag(2, 0);
        var expected = (string[])initial.Clone();
        expected[Array.IndexOf(initial, filtered[0])] = filtered[2];
        expected[Array.IndexOf(initial, filtered[1])] = filtered[0];
        expected[Array.IndexOf(initial, filtered[2])] = filtered[1];
        if (!CliIds().SequenceEqual(expected)) throw new Exception("Filtered reorder changed hidden slots");
        if (All<FrameworkElement>(root).Any(element => element.ToolTip != null)) throw new Exception("Tooltip after drag");
        Filter("全部任务");
        var line = (Grid)rows.Children[0];
        var id = (string)line.Tag;
        var previous = store.Snapshot().Tasks.Single(t => t.Id == id);
        var priority = previous.Priority == "P0" ? "P2" : "P0";
        Click(line.Children.OfType<Button>().Single(b => Grid.GetColumn(b) == 2));
        Choose(priority);
        Click(TaskRow(id).Children.OfType<Button>().Single(b => Grid.GetColumn(b) == 3));
        Pump();
        if (!popup.IsOpen) throw new Exception("No progress menu");
        var slider = All<Slider>(popup.Child).Single();
        var track = (Track)slider.Template.FindName("PART_Track", slider);
        var thumb = track.Thumb;
        // Start away from the pointer and exercise the track press without moving the system cursor.
        slider.Value = Mouse.GetPosition(track).X < track.ActualWidth / 2 ? 100 : 0;
        slider.UpdateLayout();
        Mouse.Synchronize();
        var startValue = slider.Value;
        slider.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
        if (slider.Value == startValue || !thumb.IsDragging || !thumb.IsMouseCaptured)
            throw new Exception("Track press must jump and start dragging in one gesture");
        var travel = track.ActualWidth - thumb.ActualWidth;
        void DragTo(int percent)
        {
            thumb.RaiseEvent(new DragDeltaEventArgs((percent - slider.Value) * travel / 100, 0));
            slider.UpdateLayout();
            if (slider.Value != percent || !All<TextBlock>(popup.Child).Any(t => t.Text == $"进度   {percent}%"))
                throw new Exception("Slider did not follow drag to " + percent);
        }
        DragTo(82);
        DragTo(0);
        DragTo(100);
        thumb.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        if (!popup.IsOpen || popup.StaysOpen || thumb.IsDragging) throw new Exception("Track drag did not end cleanly");
        // A second drag can start directly on the thumb before committing the value.
        thumb.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        if (!thumb.IsDragging || !thumb.IsMouseCaptured) throw new Exception("Cannot drag the thumb again");
        DragTo(47);
        thumb.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        if (thumb.IsDragging || thumb.IsMouseCaptured) throw new Exception("Thumb did not release capture");
        if (!popup.IsOpen || popup.StaysOpen) throw new Exception("Progress popup did not restore outside-click handling");
        if (store.Snapshot().Tasks.Single(t => t.Id == id).Progress != previous.Progress)
            throw new Exception("Slider committed progress before save");
        Choose("保存进度");
        var edited = store.Snapshot().Tasks.Single(t => t.Id == id);
        if (edited.Priority != priority || edited.Progress != 47 || edited.Due != previous.Due)
            throw new Exception("Inline priority or progress failed, or changed the deadline");
        Click(All<Button>(header).Single(b => Equals(AutomationProperties.GetName(b), "新建任务 · N")));
        Pump();
        var input = All<TextBox>(header).Single();
        if (window.CanDragFrom(input, out _)) throw new Exception("Input intercepted by drag");
        input.Text = "测试快捷添加";
        Click(Control("PinWindow"));
        if (!window.Topmost || input.Text != "测试快捷添加") throw new Exception("Pin reset draft");
        Click(Control("CloseToTray"));
        Pump();
        if (window.IsVisible || window.ShowInTaskbar) throw new Exception("Close did not hide the window");
        var tray = typeof(MainWindow).GetField("tray", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        if (!true.Equals(tray.GetType().GetProperty("Visible")!.GetValue(tray)) ||
            tray.GetType().GetProperty("Icon")!.GetValue(tray) == null) throw new Exception("Missing tray icon");
        window.Reveal();
        Pump();
        if (!window.IsVisible || !window.ShowInTaskbar || !window.Topmost || input.Text != "测试快捷添加")
            throw new Exception("Restore lost window state");
        Click(Control("PinWindow"));
        if (window.Topmost) throw new Exception("Unpin failed");
        Click(All<Button>(header).Single(b => Equals(AutomationProperties.GetName(b), "确定")));
        Pump();
        if (!store.Snapshot().Tasks.Any(t => t.Title == "测试快捷添加")) throw new Exception("Quick add");
        CheckTaskProgress();
        CheckTimers();
        CheckUpdateMenu(false);
        CheckQuotaRefresh();
        window.Hide();
        Console.WriteLine(home.FullName);
        Invoke("Quit");
        Console.WriteLine("Native rendering, companion input, animation and skin switching, dialog focus, task updates, per-update completion and history, mixed-height drag, context completion/reopen, Esc, filtered reorder, pin sync, tray, inline priority/progress, quick add and quota refresh passed.");

        void CheckTaskProgress()
        {
            const string old = "初步方案已评审", recent = "索引重建完成，等待复测", next = "复测通过，准备上线";
            const string changed = "评审已确认";
            Invoke("ItemMenu", TaskRow(firstId), store.Snapshot().Tasks.Single(t => t.Id == firstId));
            Pump();
            var options = All<Button>(popup.Child).ToArray();
            if (options.Any(b => AutomationProperties.GetName(b) is "等反馈" or "持续跟踪"))
                throw new Exception("Obsolete statuses in task menu");
            Inspect(options.Single(b => AutomationProperties.GetName(b) == "记进展"), dialog =>
            {
                if (dialog.Title != "记进展" || !Shows(dialog, original.Title)) throw new Exception("Wrong task context");
                All<TextBox>(dialog).Single(t => AutomationProperties.GetName(t) == "记录内容").Text = recent;
                Click(All<Button>(dialog).Single(b => b.IsDefault));
            });
            var older = (LogEntry)store.Execute("log add", null, new() { ["task"] = firstId, ["text"] = old, ["at"] = "2020-01-02T14:00" });
            store.Execute("log add", null, new() { ["text"] = "未关联的日志" });
            store.Execute("task update", firstId, new() { ["progress"] = "52" });
            Invoke("Tick"); Pump();
            bool Shows(DependencyObject view, string value) => All<TextBlock>(view).Any(t => t.Text == value);
            Button ProgressButton(DependencyObject view, string automationId) => All<Button>(view)
                .Single(b => AutomationProperties.GetAutomationId(b) == automationId);
            void Hover(Button check, bool over)
            {
                ((Grid)check.Parent).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                {
                    RoutedEvent = over ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent
                });
                if (check.IsVisible != over) throw new Exception("Progress check must follow pointer hover only");
            }
            TextBox EditProgress(DependencyObject view, string? id = null)
            {
                id ??= older.Id;
                var target = ProgressButton(view, "SelectProgress_" + id);
                target.Focus();
                Click(target); Pump();
                var editor = All<TextBox>(view).Single(t => AutomationProperties.GetAutomationId(t) == "EditProgress_" + id);
                if (!editor.IsVisible || !editor.IsKeyboardFocused) throw new Exception("Click must focus the inline editor");
                return editor;
            }
            void PressKey(TextBox editor, Key key)
            {
                var press = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(editor)!,
                    Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                editor.RaiseEvent(press); Pump();
                if (!press.Handled || editor.IsVisible) throw new Exception("Inline editor did not handle " + key);
            }
            static bool Struck(TextBlock text) =>
                text.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true;
            void CheckMain(params (string Text, bool Completed)[] expected)
            {
                var row = TaskRow(firstId);
                var labels = All<Button>(row).Where(b => AutomationProperties.GetAutomationId(b).StartsWith("SelectProgress_")).ToArray();
                var entries = labels.Select(b => (TextBlock)b.Content).ToArray();
                if (!entries.Select(t => (t.Text, Struck(t))).SequenceEqual(expected) ||
                    entries.Any(t => !t.IsVisible || (Struck(t) && t.Foreground != Ui.B(Ui.Muted))) ||
                    row.Height != (expected.Length == 0 ? 32 : 28 + 20 * expected.Length) ||
                    Shows(row, "未关联的日志") || All<TextBlock>(row).Any(t => t.Text.Contains("已完成") || t.Text.Contains("→")))
                    throw new Exception("Main row must show every update in order and mute and strike only completed text");
                foreach (var label in labels.Where(b => Struck((TextBlock)b.Content)))
                {
                    var line = (Grid)label.Parent;
                    var id = AutomationProperties.GetAutomationId(label)["SelectProgress_".Length..];
                    if (!ProgressButton(line, "History_" + id).IsVisible)
                        throw new Exception("Completed updates must keep their timestamp link");
                    var restore = ProgressButton(line, "RestoreProgress_" + id);
                    Hover(restore, true);
                    Hover(restore, false);
                    if (line.Children.Cast<UIElement>().Any(c => Grid.GetColumn(c) == 0 && c.IsVisible))
                        throw new Exception("Completed main updates must have no leading marker when the pointer leaves");
                }
            }
            void CheckDetail(Window dialog, params (string Text, bool Completed)[] expected)
            {
                var texts = All<TextBlock>(dialog).ToArray();
                var entries = texts.Where(t => t.Text is old or recent or next or changed).ToArray();
                var restores = All<Button>(dialog).Where(b => AutomationProperties.GetAutomationId(b).StartsWith("RestoreProgress_")).ToArray();
                foreach (var restore in restores)
                    ((Grid)restore.Parent).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });
                if (!entries.Select(t => (t.Text, Struck(t))).SequenceEqual(expected) ||
                    texts.Count(Struck) != expected.Count(e => e.Completed) ||
                    !Shows(dialog, "任务进展") || Shows(dialog, "暂无进展") || Shows(dialog, "未关联的日志") ||
                    All<Button>(dialog).Count(b => AutomationProperties.GetAutomationId(b).StartsWith("SelectProgress_")) != expected.Length ||
                    restores.Length != expected.Count(e => e.Completed) || restores.Any(b => !b.IsVisible))
                    throw new Exception("Task details must retain every update in order and strike only completed text");
            }
            void CheckText(DependencyObject view, params string[] expected)
            {
                var entries = All<TextBlock>(view).Where(t => t.Text is old or recent or next or changed).ToArray();
                if (!entries.Select(t => t.Text).SequenceEqual(expected) ||
                    entries.Any(Struck) ||
                    Shows(view, "未关联的日志") || All<TextBlock>(view).Any(t => t.Text.Contains("→")))
                    throw new Exception("Expected plain progress text for this task and tab, newest first");
            }
            void CheckEntries(DependencyObject view, params string[] expected)
            {
                CheckText(view, expected);
                var ids = All<Button>(view).Select(AutomationProperties.GetAutomationId).ToArray();
                if (ids.Count(i => i.StartsWith("SelectProgress_")) != expected.Length ||
                    ids.Any(i => i.StartsWith("RestoreProgress_")))
                    throw new Exception("Current list must only offer active updates");
            }
            void ChangeCompletion(DependencyObject view, string entryId, bool completed, string? edited = null)
            {
                var before = store.Snapshot();
                var task = before.Tasks.Single(t => t.Id == firstId);
                var check = ProgressButton(view, (completed ? "ToggleProgress_" : "RestoreProgress_") + entryId);
                if (completed || view is Grid) Hover(check, true);
                if (!check.IsVisible || !check.IsEnabled || !check.IsHitTestVisible)
                    throw new Exception("Cannot complete or restore update");
                if (edited != null) check.Focus(); // A real mouse press moves focus before the click.
                Click(check); Pump();
                var after = store.Snapshot();
                var saved = after.Tasks.Single(t => t.Id == firstId);
                var entry = before.Logs.Single(l => l.Id == entryId);
                var updated = after.Logs.Single(l => l.Id == entryId);
                if ((saved.Status, saved.Progress, saved.Version) != (task.Status, task.Progress, task.Version) ||
                    entry.Completed == completed || updated.Completed != completed ||
                    (edited ?? entry.Text, entry.CreatedAt, entry.TaskId) != (updated.Text, updated.CreatedAt, updated.TaskId) ||
                    before.Logs.Count != after.Logs.Count || before.Logs.Where(l => l.Id != entryId)
                        .Any(l => !after.Logs.Any(a => a.Id == l.Id && a.Version == l.Version && a.Completed == l.Completed)))
                    throw new Exception("Completion must affect only the chosen progress entry");
            }
            TaskRow(firstId).BringIntoView(); Pump();
            CheckMain((recent, false), (old, false));
            var beforeEdit = store.Snapshot();
            var pending = ProgressButton(TaskRow(firstId), "ToggleProgress_" + older.Id);
            Hover(pending, true);
            Capture(root, "progress-selected");
            var editor = EditProgress(TaskRow(firstId));
            if (editor.Text != old || window.CanDragFrom(editor, out _)) throw new Exception("Cannot edit progress in place");
            Hover(pending, false);
            if (!editor.IsKeyboardFocused) throw new Exception("Leaving the row interrupted editing");
            editor.Text = "初步方案已评审，等待确认";
            editor.CaretIndex = editor.Text.Length;
            Invoke("DrawRows"); Pump();
            if (!editor.IsKeyboardFocused || editor.Text != "初步方案已评审，等待确认" || pending.IsVisible)
                throw new Exception("Refreshing the list interrupted an active edit or restored its check");
            Capture(root, "progress-editing");
            PressKey(editor, Key.Escape);
            editor = EditProgress(TaskRow(firstId));
            editor.Text = "   ";
            PressKey(editor, Key.Enter);
            CheckMain((recent, false), (old, false));
            if (store.ReadRevision() != beforeEdit.Revision) throw new Exception("Cancel or blank edit changed data");

            const string multiline = "方案调整\n等待反馈";
            editor = EditProgress(TaskRow(firstId));
            editor.Text = multiline;
            PressKey(editor, Key.Enter);
            Invoke("Tick"); Pump();
            var savedEdit = store.Snapshot();
            var updatedLog = savedEdit.Logs.Single(l => l.Id == older.Id);
            if (updatedLog.Text.ReplaceLineEndings("\n") != multiline || updatedLog.Completed ||
                updatedLog.CreatedAt != older.CreatedAt || updatedLog.TaskId != firstId ||
                savedEdit.Tasks.Single(t => t.Id == firstId).Version != beforeEdit.Tasks.Single(t => t.Id == firstId).Version ||
                beforeEdit.Logs.Where(l => l.Id != older.Id).Any(l => !savedEdit.Logs.Any(a => a.Id == l.Id && a.Version == l.Version)))
                throw new Exception("Inline edit must only change the chosen description");
            editor = EditProgress(TaskRow(firstId));
            if (editor.Text.ReplaceLineEndings("\n") != multiline) throw new Exception("Editing lost line breaks");
            PressKey(editor, Key.Enter);
            if (store.ReadRevision() != savedEdit.Revision) throw new Exception("Unchanged edit wrote data");
            editor = EditProgress(TaskRow(firstId));
            editor.Text = changed;
            var recentId = savedEdit.Logs.Single(l => l.Text == recent).Id;
            var other = EditProgress(TaskRow(firstId), recentId);
            Invoke("Tick"); Pump();
            if (editor.IsVisible || !other.IsKeyboardFocused || other.Text != recent ||
                store.Snapshot().Logs.Single(l => l.Id == older.Id).Text != changed)
                throw new Exception("Switching progress rows did not save the first edit and focus the next one");
            if (!Control("PinWindow").Focus()) throw new Exception("Could not move focus away from progress");
            Pump();
            if (other.IsVisible) throw new Exception("Leaving the inline editor did not close it");
            Invoke("Tick"); Pump();
            EditProgress(TaskRow(firstId)).Text = old;
            ChangeCompletion(TaskRow(firstId), older.Id, true, old);
            CheckMain((recent, false), (old, true));
            Capture(root, "progress-checked");
            editor = EditProgress(TaskRow(firstId));
            if (editor.Text != old) throw new Exception("Completed progress lost its original text");
            editor.Text = "撤销修改";
            PressKey(editor, Key.Escape);
            CheckMain((recent, false), (old, true));
            Hover(ProgressButton(TaskRow(firstId), "RestoreProgress_" + older.Id), true);
            Capture(root, "progress-main-restore-hover");
            ChangeCompletion(TaskRow(firstId), older.Id, false);
            CheckMain((recent, false), (old, false));
            Capture(root, "progress-main-reopened");
            ChangeCompletion(TaskRow(firstId), older.Id, true);
            CheckMain((recent, false), (old, true));
            void Inspect(Button opener, Action<Window> inspect, Window? owner = null)
            {
                bool opened = false;
                window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    var dialog = (owner ?? window).OwnedWindows.Cast<Window>().Single();
                    opened = true;
                    inspect(dialog);
                    if (dialog.IsVisible) dialog.Close();
                }));
                Click(opener);
                Pump();
                if (!opened) throw new Exception("Progress dialog did not open");
            }
            Inspect(ProgressButton(TaskRow(firstId), "History_" + older.Id), dialog => CheckText(dialog, old));
            Inspect(TitleButton(TaskRow(firstId)), dialog =>
            {
                CheckDetail(dialog, (recent, false), (old, true));
                Capture((FrameworkElement)dialog.Content, "detail-progress-mixed");
                Click(All<Button>(dialog).Single(b => AutomationProperties.GetName(b) == "记进展"));
                var field = All<TextBox>(dialog).Single(t => AutomationProperties.GetName(t) == "记进展");
                if (!field.IsVisible) throw new Exception("Cannot write progress");
                field.Text = next;
                var completedEditor = EditProgress(dialog);
                completedEditor.Text = "撤销修改";
                PressKey(completedEditor, Key.Escape);
                CheckDetail(dialog, (recent, false), (old, true));
                ChangeCompletion(dialog, older.Id, false);
                CheckDetail(dialog, (recent, false), (old, false));
                if (!field.IsVisible || field.Text != next) throw new Exception("Reopening progress lost the draft");
                Capture((FrameworkElement)dialog.Content, "detail-progress");
                Click(All<Button>(dialog).Single(b => b.IsDefault));
            });
            CheckMain((next, false), (recent, false), (old, false));
            Inspect(ProgressButton(TaskRow(firstId), "History_" + older.Id), dialog =>
            {
                var updates = store.Snapshot().TaskUpdates(firstId).ToArray();
                if (!updates.Select(l => l.Text).SequenceEqual(new[] { next, recent, old }))
                    throw new Exception("Saving an update changed history");
                CheckEntries(dialog, next, recent, old);
                EditProgress(dialog).Text = changed;
                ChangeCompletion(dialog, older.Id, true, changed);
                CheckEntries(dialog, next, recent);
                Capture((FrameworkElement)dialog.Content, "history");
                Click(ProgressButton(dialog, "CompletedProgress")); Pump();
                CheckText(dialog, changed);
                Capture((FrameworkElement)dialog.Content, "progress-completed");
                Click(ProgressButton(dialog, "CurrentProgress")); Pump();
                CheckEntries(dialog, next, recent);
            });
            CheckMain((next, false), (recent, false), (changed, true));
            var remainingUpdates = store.Snapshot().TaskUpdates(firstId).Where(l => !l.Completed).ToArray();
            Inspect(TitleButton(TaskRow(firstId)), dialog =>
            {
                CheckDetail(dialog, (next, false), (recent, false), (changed, true));
                var completedEditor = EditProgress(dialog);
                completedEditor.Text = old;
                PressKey(completedEditor, Key.Enter);
                CheckDetail(dialog, (next, false), (recent, false), (old, true));
                ChangeCompletion(dialog, remainingUpdates[0].Id, true);
                CheckDetail(dialog, (next, true), (recent, false), (old, true));
            });
            CheckMain((next, true), (recent, false), (old, true));
            ChangeCompletion(TaskRow(firstId), remainingUpdates[1].Id, true);
            CheckMain((next, true), (recent, true), (old, true));
            Capture(root, "progress-main-complete");
            Inspect(TitleButton(TaskRow(firstId)), dialog =>
            {
                CheckDetail(dialog, (next, true), (recent, true), (old, true));
                Capture((FrameworkElement)dialog.Content, "detail-progress-complete");
                Inspect(All<Button>(dialog).Single(b => AutomationProperties.GetName(b) == "管理进展"), history =>
                {
                    CheckText(history, next, recent, old);
                    ChangeCompletion(history, older.Id, false);
                    CheckText(history, next, recent);
                }, dialog);
                CheckDetail(dialog, (next, true), (recent, true), (old, false));
            });
            CheckMain((next, true), (recent, true), (old, false));
            Capture(root, "progress-main-restored");
        }

        void CheckQuotaRefresh()
        {
            var footer = (Border)typeof(MainWindow).GetField("footer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            Button? Refresh() => All<Button>(footer).SingleOrDefault(b => AutomationProperties.GetAutomationId(b) == "RefreshQuota");
            bool Shows(string value) => All<TextBlock>(footer).Any(t => t.Text == value);
            void Press() => window.Dispatcher.Invoke(() => Click(Refresh()!), DispatcherPriority.Normal);

            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            string server = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            string key = "mock-" + Guid.NewGuid().ToString("N");
            using var stop = new CancellationTokenSource();
            var token = stop.Token;
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int requests = 0;
            var mockServer = Task.Run(async () =>
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync(token);
                    using var stream = client.GetStream();
                    using var reader = new StreamReader(stream);
                    var request = await reader.ReadLineAsync(token);
                    bool authorized = false;
                    while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
                        authorized |= line.Equals("x-api-key: " + key, StringComparison.OrdinalIgnoreCase);
                    if (!authorized || request?.StartsWith("GET /api/v1/admin/accounts?") != true)
                        throw new Exception("Unexpected mock request");
                    int n = Interlocked.Increment(ref requests);
                    if (n == 2) await release.Task.WaitAsync(token);
                    string status = n == 3 ? "429 Too Many Requests" : "200 OK";
                    int used = n switch { 1 => 12, 2 => 47, _ => 83 };
                    var extra = new { codex_7d_used_percent = used, codex_7d_reset_at = DateTimeOffset.UtcNow.AddDays(1) };
                    var items = new[] { new { id = 7, name = "Mock", platform = "openai", extra } };
                    string body = JsonSerializer.Serialize(new { code = 0, data = new { items, pages = 1 } });
                    string headers = $"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n";
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(headers + body), token);
                }
            });
            void WaitFor(Func<bool> ready, string reason)
            {
                var elapsed = Stopwatch.StartNew();
                do
                {
                    Pump();
                    if (mockServer.IsFaulted) mockServer.GetAwaiter().GetResult();
                    if (ready()) return;
                    Thread.Sleep(10);
                } while (elapsed.Elapsed < TimeSpan.FromSeconds(7));
                throw new Exception("Quota refresh: " + reason);
            }
            try
            {
                store.Execute("config set", "quotaMinutes", new() { ["value"] = "0" });
                store.Execute("quota connect", null, new() { ["server"] = server, ["key"] = key });
                store.Execute("quota discover", null, new());
                Invoke("Tick"); Pump();
                if (Refresh() is { IsVisible: true }) throw new Exception("Refresh shown without a selection");
                store.Execute("quota select", "7", new());
                Invoke("Tick");
                WaitFor(() => Shows("12%") && Refresh() is { IsVisible: true, IsEnabled: true }, "initial reading");
                if (window.CanDragFrom(Refresh(), out _)) throw new Exception("Refresh intercepted by drag");
                Press();
                WaitFor(() => Volatile.Read(ref requests) == 2 && Refresh() is { IsEnabled: false }, "busy button");
                Press(); // A second routed click must not start a concurrent request.
                release.SetResult();
                WaitFor(() => Shows("47%") && Refresh() is { IsEnabled: true }, "updated reading");
                if (Volatile.Read(ref requests) != 2) throw new Exception("Duplicate quota request");
                Press();
                WaitFor(() => Shows("旧47%") && Refresh() is { IsEnabled: true }, "429 recovery");
                Press();
                WaitFor(() => Shows("83%") && Refresh() is { IsEnabled: true }, "retry after 429");
                if (Volatile.Read(ref requests) != 4) throw new Exception("Unexpected quota request count");
            }
            finally
            {
                release.TrySetResult();
                stop.Cancel();
                try { store.Execute("quota disconnect", null, new() { ["yes"] = "true" }); }
                finally { QuotaClient.ClearKey(server); }
                try { mockServer.GetAwaiter().GetResult(); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            }
        }
    }
}
