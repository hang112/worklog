using System.Text.Json.Serialization;

namespace Worklog.Core;

public sealed class WorklogException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public abstract class Entry
{
    public string Id { get; set; } = "";
    public long Version { get; set; } = 1;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
}
public sealed class TaskItem : Entry, IJsonOnDeserialized
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Project { get; set; } = "";
    public string Status { get; set; } = "todo";
    public string Priority { get; set; } = "P2";
    public int Progress { get; set; }
    public string Due { get; set; } = "";
    public string PrevStatus { get; set; } = "doing";
    public int PrevProgress { get; set; }
    public long CompletedAt { get; set; }

    // Read old SQLite rows and backups without rewriting task history or versions.
    void IJsonOnDeserialized.OnDeserialized()
    {
        static string Normalize(string status) => status is "waiting" or "tracking" ? "doing" : status;
        Status = Normalize(Status);
        PrevStatus = Normalize(PrevStatus);
    }
}
public sealed class Note : Entry
{
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Color { get; set; } = "yellow";
    public bool Pinned { get; set; }
}
public sealed class LogEntry : Entry
{
    public string Text { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string Kind { get; set; } = "manual";
    public bool Completed { get; set; }
    internal bool IsTaskUpdate => Kind == "manual" && !string.IsNullOrEmpty(TaskId);
}
public sealed class TimerItem : Entry
{
    public string Title { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string Mode { get; set; } = "countdown";
    // Snoozing creates a five-minute countdown, but an alarm must still ring on repeat.
    public bool SnoozedAlarm { get; set; }
    [JsonIgnore] public bool Loops => Mode == "alarm" || SnoozedAlarm;
    public static string DefaultTone(bool loop) => loop ? "dawn" : "brook";
    // Resolve missing and retired tones after the mode is known, regardless of JSON field order.
    private string? tone;
    public string Tone
    {
        get => tone is null or "drip" or "cricket" or "beep" or "buzzer" ? DefaultTone(Loops) : tone;
        set => tone = value ?? "";
    }
    public string Status { get; set; } = "running";
    public long Duration { get; set; }
    public long EndAt { get; set; }
    public long Remaining { get; set; }
    public long FinishedAt { get; set; }
    public bool Notice { get; set; }
    public bool Demo { get; set; }
}
public sealed class QuotaAccount
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Platform { get; set; } = "";
    public long SampledAt { get; set; }
    public List<QuotaWindow> Windows { get; set; } = [];
    public string? Error { get; set; }
    public bool Stale { get; set; }
}
public sealed class QuotaWindow
{
    public string Label { get; set; } = "7d";
    public double Used { get; set; }
    public long ResetAt { get; set; }
}
public sealed class Settings
{
    public string Priority { get; set; } = "P2";
    public string TaskSort { get; set; } = "priority";
    public bool AutoLog { get; set; } = true;
    public bool Notify { get; set; } = true;
    public bool Topmost { get; set; }
    public bool Sound { get; set; } = true;
    public int QuotaMinutes { get; set; } = 15;
    public string QuotaServer { get; set; } = "";
}
public sealed class State
{
    public int Version { get; set; } = 1;
    public long Revision { get; set; }
    public List<TaskItem> Tasks { get; set; } = [];
    public List<string> TaskOrder { get; set; } = [];
    public List<Note> Notes { get; set; } = [];
    public List<LogEntry> Logs { get; set; } = [];
    // Use the recorded time, not the last edit time. A backdated note belongs in history.
    public IEnumerable<LogEntry> TaskUpdates(string? taskId = null) => Logs
        .Where(l => l.IsTaskUpdate && (taskId == null || l.TaskId == taskId))
        .OrderByDescending(l => l.CreatedAt)
        .ThenByDescending(l => l.Id.Length).ThenByDescending(l => l.Id, StringComparer.Ordinal);
    public List<TimerItem> Timers { get; set; } = [];
    public Dictionary<string, long> Counters { get; set; } = [];
    public Settings Config { get; set; } = new();
    public List<int> SelectedAccounts { get; set; } = [];
    public List<QuotaAccount> Accounts { get; set; } = [];
    public long QuotaCheckedAt { get; set; }
    public string? QuotaError { get; set; }
}
