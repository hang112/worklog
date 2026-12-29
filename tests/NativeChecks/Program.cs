using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Worklog.Core;
using Worklog.Desktop;

class Checks
{
    static readonly string exe = Path.GetFullPath("dist/worklog.exe");
    static string Run(params string[] arguments)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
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
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var store = new Store();
        using var evt = new EventWaitHandle(false, EventResetMode.AutoReset);
        var window = new MainWindow(store, evt, "WorklogChecks-" + Guid.NewGuid().ToString("N"));
        var root = (FrameworkElement)window.Content;
        void Invoke(string method) => typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null);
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
        var create = All<Button>(root).Single(b => Equals(b.ToolTip, "新建任务"));
        if (window.CanDragFrom(create, out _)) throw new Exception("Empty-state action intercepted by drag");
        Click(Control("PinWindow"));
        if (!window.Topmost || !store.Snapshot().Config.Topmost) throw new Exception("Pin was not saved");
        Render("pinned", 400);
        Run("config", "set", "topmost", "false");
        Invoke("Tick");
        if (window.Topmost || !Equals(Control("PinWindow").ToolTip, "窗口置顶")) throw new Exception("Pin out of sync");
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
        mock.SelectedAccounts = [1, 2];
        Invoke("DrawFooter");
        Render("quota", 432);
        var rows = (StackPanel)typeof(MainWindow).GetField("rows", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        var first = (Grid)rows.Children[0];
        first.Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!Run("task", "show", "T001").Contains("\"status\":\"done\"")) throw new Exception("GUI -> CLI");
        Render("completed", 400);
        Run("task", "reopen", "T001");
        Run("batch", "--input", file);
        Render("overflow", 560);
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
        Click(All<Button>(header).Single(b => Equals(b.ToolTip, "任务筛选")));
        Pump();
        if (!popup.IsOpen) throw new Exception("No filter menu");
        Click(All<Button>(popup.Child).Single(b => Equals(b.ToolTip, "持续跟踪")));
        Pump();
        if (rows.Children.Count != 4) throw new Exception("Status filter");
        Click(All<Button>(header).Single(b => Equals(b.ToolTip, "任务筛选")));
        Pump();
        Click(All<Button>(popup.Child).Single(b => Equals(b.ToolTip, "全部任务")));
        Pump();
        var line = (Grid)rows.Children[0];
        var id = (string)line.Tag;
        Click(line.Children.OfType<Button>().Single(b => Grid.GetColumn(b) == 4));
        Pump();
        if (!popup.IsOpen) throw new Exception("No deadline menu");
        var date = All<TextBox>(popup.Child).Single();
        date.Text = "2028-01-02 13:45";
        Click(All<Button>(popup.Child).Single(b => Equals(b.ToolTip, "保存")));
        Pump();
        if (!Run("task", "show", id).Contains("2028-01-02T13:45")) throw new Exception("Inline deadline");
        Click(All<Button>(header).Single(b => Equals(b.ToolTip, "新建任务 · N")));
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
        Click(All<Button>(header).Single(b => Equals(b.ToolTip, "确定")));
        Pump();
        if (!store.Snapshot().Tasks.Any(t => t.Title == "测试快捷添加")) throw new Exception("Quick add");
        window.Hide();
        Console.WriteLine(home.FullName);
        Invoke("Quit");
        Console.WriteLine("Native rendering, sizing, drag hit tests, filtering, pin sync, close to tray, restore, inline deadlines and quick add passed.");
    }
}