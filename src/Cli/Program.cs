using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Worklog.Core;

namespace Worklog.Cli;

internal static class Program
{
    private static readonly JsonSerializerOptions Wire = new(Store.Json) { WriteIndented = false };

    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        Console.InputEncoding = new UTF8Encoding(false, true);
        try
        {
            var request = Invocation.Parse(args);
            if (request.IsHelp && !request.AsJson)
            {
                Console.WriteLine(Catalog.Help(request.Name));
                return 0;
            }
            if (request.IsSchema || request.IsHelp)
                return Success(Catalog.Schema(request.Name));
            if (request.Name.StartsWith("app ", StringComparison.Ordinal))
                return DesktopCommand(request);

            var store = new Store();
            var result = store.Execute(request.Name, request.Id, request.Options, request.DryRun, request.IfVersion, request.RequestId);
            if (request.Name == "quota refresh" && result is IEnumerable<QuotaAccount> accounts
                && accounts.Any(account => account.Stale || account.Error != null))
            {
                var error = new { code = "PARTIAL_FAILURE", message = "部分账号的额度未能更新，请检查各账号的状态" };
                Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error, data = result }, Wire));
                return 6;
            }
            if (request.OutputFile is { } path) return Success(WriteExport(path, result));
            if (request.DryRun) return Success(result, true);
            if (request.Name is "timer add" or "timer update" or "timer resume" or "timer snooze" ||
                ((request.Name == "data import" || request.BatchStartsTimers) &&
                    store.Snapshot().Timers.Any(t => t.Status == "running")))
                StartReminderProcess();
            return Success(result);
        }
        catch (WorklogException error) { return Failure(error.Code, error.Message); }
        catch (CliError error) { return Failure(error.Code, error.Message); }
        catch (JsonException) { return Failure("INVALID_JSON", "JSON 格式错误，未能解析输入"); }
        catch (DecoderFallbackException) { return Failure("INVALID_ARGUMENT", "输入必须使用 UTF-8 编码"); }
        catch (UnauthorizedAccessException) { return Failure("ACCESS_DENIED", "当前用户没有所需的访问权限"); }
        catch (FileNotFoundException) { return Failure("NOT_FOUND", "输入文件不存在"); }
        catch (DirectoryNotFoundException) { return Failure("NOT_FOUND", "目录不存在，请检查文件路径"); }
        catch (IOException) { return Failure("IO_ERROR", "本地文件读写失败，请检查路径、文件占用和磁盘空间"); }
        catch (ArgumentException) { return Failure("INVALID_ARGUMENT", "参数格式错误"); }
        catch (Exception) { return Failure("INTERNAL_ERROR", "操作失败，请检查本地工作台状态"); }
    }

    private static int Success(object? data, bool dryRun = false)
    {
        object output = dryRun ? new { ok = true, data, dryRun } : new { ok = true, data };
        Console.WriteLine(JsonSerializer.Serialize(output, Wire));
        return 0;
    }

    private static int Failure(string code, string message)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = new { code, message } }, Wire));
        return code switch
        {
            "INVALID_ARGUMENT" or "INVALID_JSON" or "INVALID_INPUT" or "CONFIRM_REQUIRED" or "INVALID_BACKUP" => 2,
            "NOT_FOUND" => 3,
            "FILE_EXISTS" or "INVALID_STATE" or "VERSION_CONFLICT" or "REQUEST_ID_CONFLICT" => 4,
            "ACCESS_DENIED" or "AUTH_REQUIRED" or "FORBIDDEN" => 5,
            "RATE_LIMITED" or "UNREACHABLE" or "NO_DATA" or "UNSUPPORTED_SCHEMA" or "PARTIAL_FAILURE" => 6,
            _ => 1
        };
    }

    private static object WriteExport(string path, object? result)
    {
        string contents = result is string markdown ? markdown : JsonSerializer.Serialize(result, Store.Json);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, contents, new UTF8Encoding(false));
            File.Move(temp, path, false);
        }
        catch (IOException) when (File.Exists(path))
        {
            throw new CliError("输出文件已存在，请换一个文件名", "FILE_EXISTS");
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        return new { path, bytes = Encoding.UTF8.GetByteCount(contents) };
    }

    private static int DesktopCommand(Invocation request)
    {
        var action = request.Name[4..];
        if (action == "quit" && !request.Options.ContainsKey("yes"))
            throw new CliError("退出桌面应用将停止后台提醒，请使用 --yes 确认", "CONFIRM_REQUIRED");
        var scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Store.Home.ToUpperInvariant())))[..24];
        var name = @"Local\Worklog-" + scope + "-" + (action == "status" ? "show" : action);
        bool exists = EventWaitHandle.TryOpenExisting(name, out var signal);
        using (signal)
        {
            if (action == "status") return Success(new { running = exists });
            if (signal != null) return Success(new { started = false, signaled = signal.Set() });
        }
        if (action != "show") return Success(new { started = false, signaled = false });
        if (!File.Exists(DesktopPath)) throw new CliError("找不到同目录的 Worklog.Desktop.exe", "NOT_FOUND");
        if (!StartDesktop(false)) throw new CliError("无法启动桌面应用，请检查安装文件和权限", "IO_ERROR");
        return Success(new { started = true, signaled = false });
    }

    private static string DesktopPath => Path.Combine(AppContext.BaseDirectory, "Worklog.Desktop.exe");

    private static bool StartDesktop(bool background)
    {
        try
        {
            // Let Windows launch this GUI executable without inheriting the caller's JSON pipes.
            // Otherwise subprocess.run(capture_output=True) can wait for the whole tray session.
            var start = new ProcessStartInfo(DesktopPath) { UseShellExecute = true, ErrorDialog = false };
            if (background) start.ArgumentList.Add("--background");
            using var child = Process.Start(start);
            return child != null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return false;
        }
    }

    // The write is committed. A notification service problem must not cause duplicate retries.
    private static void StartReminderProcess()
    {
        if (Environment.GetEnvironmentVariable("WORKLOG_NO_BACKGROUND") == "1") return;
        var scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Store.Home.ToUpperInvariant())))[..24];
        if (EventWaitHandle.TryOpenExisting(@"Local\Worklog-" + scope + "-show", out var live))
        {
            live.Dispose();
            return;
        }
        if (File.Exists(DesktopPath) && StartDesktop(true)) return;
        Console.Error.WriteLine("记录已保存。未能启动后台提醒，请打开 Worklog.Desktop.exe。");
    }
}
