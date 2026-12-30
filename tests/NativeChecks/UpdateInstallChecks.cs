using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Worklog.Core;
using Worklog.Desktop;

// Exercise the actual desktop dialog, normal shutdown, updater process, and first launch
// from a disposable installation. Only the HTTP response is simulated.
static class UpdateInstallChecks
{
    sealed class Fixture(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }

    sealed class CancelHandoff : IProgress<int>
    {
        public void Report(int value)
        {
            if (value == 102) throw new OperationCanceledException();
        }
    }

    public static void Install(string zip, Version expected)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        if (root.Parent?.Name.StartsWith("worklog-install-") != true ||
            Store.Home != Path.Combine(root.Parent.FullName, "profile")) throw new Exception("Unsafe test path");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var store = new Store();
        store.Execute("task add", null, new() { ["title"] = "升级后保留" });
        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset);
        var window = new MainWindow(store, wake, Guid.NewGuid().ToString("N"));
        byte[] bytes = File.ReadAllBytes(zip);
        var asset = new ReleaseAsset(42, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));
        using var client = new HttpClient(new Fixture(bytes));
        window.InstallRelease = (_, progress, token) => UpdateInstaller.PrepareAsync(expected, stream =>
            UpdateChecker.DownloadAssetAsync(client, _ => throw new Exception("Unexpected auth"), asset,
                stream, progress, token), progress, token);
        var release = new UpdateResult(UpdateStatus.Available, "v" + expected, asset);
        try
        {
            window.InstallRelease(release, new CancelHandoff(), CancellationToken.None).GetAwaiter().GetResult();
            throw new Exception("Update accepted after cancellation");
        }
        catch (OperationCanceledException)
        {
            if (UpdateInstaller.Busy() || root.GetDirectories(".worklog-update-*").Length != 0)
                throw new Exception("Cancellation left a live updater or a staging directory");
        }
        window.ContentRendered += (_, _) => typeof(MainWindow)
            .GetMethod("InstallUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [release]);
        window.Reveal();
        app.Run();
    }

    public static void Check(string source, string zip, Version version)
    {
        UpdatePackageChecks.Check(zip, version);
        Console.WriteLine("ZIP contents, metadata, platform, version and corruption checks passed.");
        foreach (string scenario in new[] { "success", "locked-file", "failed-start" })
        {
            var temp = Directory.CreateTempSubdirectory("worklog-install-");
            var root = temp.CreateSubdirectory("Worklog 测试").FullName;
            var home = temp.CreateSubdirectory("profile").FullName;
            Console.WriteLine($"{scenario} in {root}");
            string Target(string name) => Path.Combine(root, name);
            foreach (string name in UpdatePackage.Files) File.Copy(Path.Combine(source, name), Target(name));
            foreach (string file in Directory.GetFiles(AppContext.BaseDirectory, "Worklog.NativeChecks.*"))
                File.Copy(file, Target(Path.GetFileName(file)));
            File.WriteAllText(Target("personal.json"), "untouched");
            string scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(home.ToUpperInvariant())))[..24];
            string nameBase = @"Local\Worklog-" + scope;
            var start = new ProcessStartInfo(Target("Worklog.NativeChecks.exe"))
            {
                WorkingDirectory = temp.FullName, UseShellExecute = false, ArgumentList = { "--install-fixture", zip, version.ToString() },
                Environment = { ["WORKLOG_HOME"] = "profile", ["WORKLOG_NO_BACKGROUND"] = "1" }
            };
            using var locked = scenario == "locked-file" ? File.OpenRead(Target("CLI.md")) : null;
            // Simulate a candidate that exits before rendering. Release the conflicting
            // single-instance mutex as soon as the first launch has observed it.
            using var busy = scenario == "failed-start" ? new Mutex(false, nameBase) : null;
            using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, nameBase + "-show");
            using var driver = Process.Start(start)!;
            try
            {
                if (!driver.WaitForExit(20000) || driver.ExitCode != 0) throw new Exception("Update handoff failed");
                if (busy != null)
                {
                    if (!signal.WaitOne(10000)) throw new Exception("Missing candidate launch");
                    busy.Dispose();
                }
                long deadline = Environment.TickCount64 + 20000;
                while (Directory.GetDirectories(root, ".worklog-update-*").Length != 0 && Environment.TickCount64 < deadline)
                    Thread.Sleep(80);
                if (Directory.GetDirectories(root, ".worklog-update-*").Length != 0) throw new Exception("Update did not complete");
                using var gui = Process.GetProcessesByName("Worklog.Desktop").Single(p =>
                    string.Equals(p.MainModule?.FileName, Target("Worklog.Desktop.exe"), StringComparison.OrdinalIgnoreCase));
                if (!gui.Responding || gui.MainWindowTitle != "Worklog") throw new Exception("Window not ready");
                using var archive = ZipFile.OpenRead(zip);
                foreach (string name in UpdatePackage.Files)
                {
                    using Stream reference = scenario == "success"
                        ? archive.GetEntry(name)!.Open() : File.OpenRead(Path.Combine(source, name));
                    if (!SHA256.HashData(reference).SequenceEqual(SHA256.HashData(File.ReadAllBytes(Target(name)))))
                        throw new Exception("Unexpected file after update: " + name);
                }
                var read = new ProcessStartInfo(Target("worklog.exe"))
                {
                    UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8,
                    ArgumentList = { "task", "list" }, Environment = { ["WORKLOG_HOME"] = home }
                };
                using var cli = Process.Start(read)!;
                if (!cli.StandardOutput.ReadToEnd().Contains("升级后保留") || File.ReadAllText(Target("personal.json")) != "untouched")
                    throw new Exception("User files or profile changed");
                using var quit = EventWaitHandle.OpenExisting(nameBase + "-quit");
                quit.Set();
                if (!gui.WaitForExit(8000)) throw new Exception("Isolated desktop did not exit");
                locked?.Dispose();
                temp.Delete(recursive: true);
                Console.WriteLine(scenario + " passed.");
            }
            finally
            {
                if (EventWaitHandle.TryOpenExisting(nameBase + "-quit", out var quit))
                    using (quit) quit.Set();
            }
        }
    }
}
