using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using Worklog.Core;

namespace Worklog.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool background = args.Contains("--background");
        string name = @"Local\Worklog-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Store.Home.ToUpperInvariant())))[..24];
        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-show");
        using var mutex = new Mutex(true, name, out bool first);
        if (!first) { if (!background) wake.Set(); return 0; }
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var store = new Store();
            var win = new MainWindow(store, wake, name);
            app.MainWindow = win;
            app.DispatcherUnhandledException += (_, e) =>
            {
                Trace(e.Exception); e.Handled = true;
                if (win.IsVisible) win.Warn(e.Exception);
            };
            if (!background) win.Reveal();
            return app.Run();
        }
        catch (Exception ex)
        {
            Trace(ex);
            if (!background) MessageBox.Show("Worklog 启动失败。请检查本地数据目录和 .NET 10 运行时。\n" + ex.Message, "Worklog");
            return 1;
        }
        finally { mutex.ReleaseMutex(); }
    }
    private static void Trace(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Store.Home);
            File.AppendAllText(Path.Combine(Store.Home, "desktop.log"), $"{DateTimeOffset.Now:u} {ex.GetType().Name} {ex.StackTrace}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
