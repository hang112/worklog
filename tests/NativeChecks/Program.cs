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
    static void Main()
    {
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
            var bitmap = new RenderTargetBitmap(600, height * 2, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(home.FullName, name + ".png")); encoder.Save(stream);
        }
        var header = (Border)typeof(MainWindow).GetField("header", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        Button Control(string id) => All<Button>(header).Single(b => AutomationProperties.GetAutomationId(b) == id);
        bool CanDrag(int x, int y)
        {
            var hit = VisualTreeHelper.HitTest(root, new Point(x, y))?.VisualHit;
            return window.CanDragFrom(hit, out _);
        }
        Render("empty", 400);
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
            status = new[] { "doing", "waiting", "todo", "doing", "tracking", "waiting", "todo", "waiting", "doing", "tracking", "todo" }[i],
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
            .Single(b => Grid.GetColumn(b) == 1 && b.Content is TextBlock);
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
        Filter("持续跟踪");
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
        All<Slider>(popup.Child).Single().Value = 47;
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
        if (!true.Equals(tray.GetType().GetProperty("Visible")!.GetValue(tray))) throw new Exception("Missing tray icon");
        window.Reveal();
        Pump();
        if (!window.IsVisible || !window.ShowInTaskbar || !window.Topmost || input.Text != "测试快捷添加")
            throw new Exception("Restore lost window state");
        Click(Control("PinWindow"));
        if (window.Topmost) throw new Exception("Unpin failed");
        Click(All<Button>(header).Single(b => Equals(AutomationProperties.GetName(b), "确定")));
        Pump();
        if (!store.Snapshot().Tasks.Any(t => t.Title == "测试快捷添加")) throw new Exception("Quick add");
        CheckQuotaRefresh();
        window.Hide();
        Console.WriteLine(home.FullName);
        Invoke("Quit");
        Console.WriteLine("Native rendering, dialog focus and blank presses, four-column tasks, context completion/reopen, live drag offsets, Esc, filtered reorder, pin sync, tray, inline priority/progress, quick add and quota refresh passed.");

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
