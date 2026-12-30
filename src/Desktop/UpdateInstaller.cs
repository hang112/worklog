using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Worklog.Core;

namespace Worklog.Desktop;

// The current desktop binary, copied out of the way, is also the updater. The downloaded
// program never runs until its entire ZIP has passed validation and the old app has exited.
internal static partial class UpdateInstaller
{
    const string Desktop = "Worklog.Desktop.exe";
    const string Prefix = ".worklog-update-";
    static readonly string Root = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    static readonly string[] HelperFiles =
    [
        Desktop, "Worklog.Desktop.dll", "Worklog.Desktop.deps.json",
        "Worklog.Desktop.runtimeconfig.json", "Worklog.Core.dll"
    ];

    static string Signal(string id, string phase) => @"Local\Worklog-Update-" + id + "-" + phase;
    static string LockName(string root) => Signal(Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant())))[..24], "busy");

    internal static Task StartAsync(UpdateResult update, IProgress<int> progress, CancellationToken cancellation)
    {
        if (update.Status != UpdateStatus.Available || update.Asset == null || update.ReleaseTag == null ||
            !Version.TryParse(update.ReleaseTag.TrimStart('v'), out var version) || version <= UpdateChecker.LocalVersion)
            throw new InvalidDataException();
        return PrepareAsync(version, stream => UpdateChecker.DownloadAsync(update, stream, progress, cancellation),
            progress, cancellation);
    }

    internal static async Task PrepareAsync(Version version, Func<Stream, Task> download,
        IProgress<int> progress, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        string id = Guid.NewGuid().ToString("N");
        string folder = Directory.CreateDirectory(Path.Combine(Root, Prefix + id)).FullName;
        bool committed = false;
        try
        {
            string next = Directory.CreateDirectory(Path.Combine(folder, "next")).FullName;
            string digest;
            await using (var zip = new FileStream(Path.Combine(folder, "release.zip"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose))
            {
                await download(zip).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                progress.Report(101);
                digest = await Task.Run(() =>
                {
                    zip.Position = 0;
                    UpdatePackage.Extract(zip, next, version, cancellation);
                    foreach (string name in HelperFiles)
                        File.Copy(Path.Combine(Root, name), Path.Combine(folder, name));
                    return Fingerprint(next);
                }, cancellation).ConfigureAwait(false);
            }

            cancellation.ThrowIfCancellationRequested();
            using var ready = new EventWaitHandle(false, EventResetMode.AutoReset, Signal(id, "ready"));
            using var commit = new EventWaitHandle(false, EventResetMode.AutoReset, Signal(id, "commit"));
            using var abort = new EventWaitHandle(false, EventResetMode.AutoReset, Signal(id, "abort"));
            var start = new ProcessStartInfo(Path.Combine(folder, Desktop))
            {
                UseShellExecute = false, WorkingDirectory = folder,
                ArgumentList = { "--apply-update", Environment.ProcessId.ToString(), digest }
            };
            // Preserve the effective profile even for a relative WORKLOG_HOME.
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WORKLOG_HOME")))
                start.Environment["WORKLOG_HOME"] = Store.Home;
            using var helper = Process.Start(start) ?? throw new IOException();
            try
            {
                long deadline = Environment.TickCount64 + 15000;
                while (!ready.WaitOne(0))
                {
                    if (helper.HasExited || Environment.TickCount64 >= deadline) throw new IOException();
                    await Task.Delay(40, cancellation).ConfigureAwait(false);
                }
                cancellation.ThrowIfCancellationRequested();
                progress.Report(102);
                committed = commit.Set();
                if (!committed) throw new IOException();
            }
            finally
            {
                // A cancelled preflight must not survive the UI and install later.
                if (!committed && !helper.HasExited)
                {
                    abort.Set();
                    await Task.WhenAny(helper.WaitForExitAsync(), Task.Delay(3000)).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (!committed) await CleanupAsync(folder).ConfigureAwait(false);
        }
    }

    static string Fingerprint(string dir)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string name in UpdatePackage.Files)
        {
            string path = Path.Combine(dir, name);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
            using var file = File.OpenRead(path);
            hash.AppendData(SHA256.HashData(file));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // Windows can keep an apphost mapped briefly after its process signals exit.
    static async Task CleanupAsync(string folder)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                // Only remove known files. Never recurse through user files or links.
                if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return;
                foreach (string sub in new[] { "next", "previous" })
                {
                    string path = Path.Combine(folder, sub);
                    if (!Directory.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (string name in UpdatePackage.Files) File.Delete(Path.Combine(path, name));
                    Directory.Delete(path);
                }
                foreach (string name in HelperFiles) File.Delete(Path.Combine(folder, name));
                Directory.Delete(folder);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(200).ConfigureAwait(false);
            }
        }
    }
}
