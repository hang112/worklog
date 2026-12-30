using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Worklog.Desktop;

internal static partial class UpdateInstaller
{
    internal static bool Busy()
    {
        if (!EventWaitHandle.TryOpenExisting(LockName(Root), out var gate)) return false;
        gate.Dispose();
        return true;
    }

    // Only a private copy in a fresh job directory can service this switch. Neither the
    // installation path nor the list of files to replace comes from the command line.
    internal static int Apply(string[] args)
    {
        var job = new DirectoryInfo(Root);
        if (args.Length != 3 || !int.TryParse(args[1], out int pid) || job.Parent == null ||
            !job.Name.StartsWith(Prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(job.Name[Prefix.Length..], "N", out var guid)) return 1;
        string root = job.Parent.FullName, id = guid.ToString("N");
        string next = Path.Combine(Root, "next"), previous = Path.Combine(Root, "previous");
        try
        {
            using var parent = Process.GetProcessById(pid);
            using var ready = EventWaitHandle.OpenExisting(Signal(id, "ready"));
            using var commit = EventWaitHandle.OpenExisting(Signal(id, "commit"));
            using var abort = EventWaitHandle.OpenExisting(Signal(id, "abort"));
            using var gate = new EventWaitHandle(false, EventResetMode.ManualReset, LockName(root), out bool first);
            if (!first || !string.Equals(Path.GetDirectoryName(parent.MainModule?.FileName), root, StringComparison.OrdinalIgnoreCase)
                || (job.Attributes & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(next) & FileAttributes.ReparsePoint) != 0 ||
                Directory.Exists(previous) || Fingerprint(next) != args[2]) return 1;
            Directory.CreateDirectory(previous);
            ready.Set();
            if (WaitHandle.WaitAny([commit, abort], 20000) != 0 || !parent.WaitForExit(30000)) return 1;

            var added = new HashSet<string>();
            try
            {
                foreach (string name in UpdatePackage.Files)
                {
                    string target = Path.Combine(root, name), staged = Path.Combine(next, name);
                    if (File.Exists(target))
                    {
                        if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0) throw new IOException();
                        string backup = Path.Combine(previous, name);
                        RetryLocked(() => File.Replace(staged, target, backup), backup);
                    }
                    else
                    {
                        File.Move(staged, target);
                        added.Add(name);
                    }
                }
                if (Fingerprint(root) == args[2] && Restart(root, id, rollback: false)) return 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or
                Win32Exception or InvalidOperationException or ArgumentException)
            {
                // Restore every replaced file, including one whose Replace failed after making its backup.
            }

            bool restored = true;
            foreach (string name in UpdatePackage.Files)
            {
                string target = Path.Combine(root, name), backup = Path.Combine(previous, name);
                try
                {
                    if (File.Exists(backup)) RetryLocked(() => File.Move(backup, target, overwrite: true));
                    else if (added.Contains(name)) RetryLocked(() => File.Delete(target));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { restored = false; }
            }
            if (restored && Restart(root, id, rollback: true)) return 0;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or
            Win32Exception or ArgumentException or InvalidOperationException or WaitHandleCannotBeOpenedException)
        {
            if (!Directory.Exists(previous)) return 1;
        }
        MessageBox.Show("无法自动恢复 Worklog。请从发布包重新解压程序文件。\n备份目录：" + previous,
            "Worklog", MessageBoxButton.OK, MessageBoxImage.Warning);
        return 1;
    }

    static void RetryLocked(Action action, string? backup = null)
    {
        for (int retry = 0; ; retry++)
        {
            try { action(); return; }
            catch (Exception e) when (retry < 4 && (e.HResult & 0xffff) is 5 or 32 or 33 &&
                (backup == null || !File.Exists(backup)))
            {
                // A just-exited process may still have a mapped image. Never overwrite a backup.
                Thread.Sleep(100 << retry);
            }
        }
    }

    static bool Restart(string root, string id, bool rollback)
    {
        using var rendered = new EventWaitHandle(false, EventResetMode.AutoReset, Signal(id, "rendered"));
        var start = new ProcessStartInfo(Path.Combine(root, Desktop))
        {
            UseShellExecute = false, WorkingDirectory = root,
            ArgumentList = { rollback ? "--rolled-back" : "--updated", id, Environment.ProcessId.ToString() }
        };
        using var child = Process.Start(start);
        if (child == null) return false;
        long deadline = Environment.TickCount64 + 30000;
        while (!child.HasExited)
        {
            if (rendered.WaitOne(100)) return true;
            if (Environment.TickCount64 < deadline) continue;
            // Only the new process we just launched can be stuck here. Never stop the
            // original running app or an independent instance by name.
            if (!rollback && !child.HasExited)
            {
                child.Kill();
                child.WaitForExit(10000);
            }
            return false;
        }
        return false;
    }

    // The new instance owns cleanup only after the helper has finished successfully.
    internal static void ConfirmStartup(string[] args, MainWindow window)
    {
        if (args.Length != 3 || !Guid.TryParseExact(args[1], "N", out var guid) ||
            !int.TryParse(args[2], out int pid)) throw new InvalidDataException();
        string id = guid.ToString("N"), folder = Path.Combine(Root, Prefix + id);
        var helper = Process.GetProcessById(pid);
        if (!string.Equals(helper.MainModule?.FileName, Path.Combine(folder, Desktop), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        // GetProcessById opens handles lazily. Keep the helper's handle before releasing
        // it, even if it exits before our background cleanup starts.
        _ = helper.SafeHandle;
        using var rendered = EventWaitHandle.OpenExisting(Signal(id, "rendered"));
        rendered.Set();
        _ = Task.Run(async () =>
        {
            using (helper)
            {
                await helper.WaitForExitAsync().ConfigureAwait(false);
                if (helper.ExitCode == 0) await CleanupAsync(folder).ConfigureAwait(false);
            }
        });
        window.Flash(args[0] == "--updated" ? $"已更新至 v{UpdateChecker.LocalVersion}" : "更新失败，已恢复旧版");
    }
}
