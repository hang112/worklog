using System.IO;
using Worklog.Core;
using Worklog.Desktop;

static class AlarmPlaybackChecks
{
    // Drive clip boundaries directly. Never send test audio to the user's speakers.
    public static void Check()
    {
        foreach (string key in Store.ToneNames.Keys.Where(name => name != "none"))
        {
            using var source = typeof(TimerSounds).Assembly.GetManifestResourceStream($"Worklog.TimerSounds.{key}.wav")
                ?? throw new Exception("Missing alarm sound " + key);
            var bytes = new byte[source.Length];
            source.ReadExactly(bytes);
            if (TimerSounds.Duration(bytes) <= TimeSpan.Zero || TimerSounds.Duration(bytes[..43]) != TimeSpan.Zero)
                throw new Exception("Invalid cycle duration for " + key);
        }

        Action? boundary = null;
        string? playing = null;
        int starts = 0, stopped = 0;
        bool Start(string tone, bool loop, Action cycle)
        {
            if (playing != null) throw new Exception("Overlapping alarm audio");
            starts++;
            if (tone == "unavailable") return false;
            playing = tone + (loop ? "*" : "");
            boundary = cycle;
            return true;
        }
        AlarmPlayback Player(string? path = null) => new(Start, () => { playing = null; boundary = null; }, path);
        var audio = Player();
        void CheckState(string? expected)
        {
            if (playing != expected) throw new Exception($"Expected sound {expected}, got {playing}");
        }
        void Cycle() => (boundary ?? throw new Exception("No sound to advance"))();

        var a = new TimerItem { Id = "A", Mode = "alarm", Tone = "dawn" };
        var b = new TimerItem { Id = "B", Mode = "alarm", Tone = "sky" };
        var c = new TimerItem { Id = "C", Mode = "countdown", Tone = "brook" };
        var muted = new TimerItem { Id = "S", Mode = "alarm", Tone = "none" };
        audio.Preview("sky", true, () => stopped++);
        Cycle();
        CheckState("sky*");
        audio.Update([muted], true);
        CheckState("sky*");
        audio.Update([a, muted], true);
        CheckState("dawn*");
        audio.Preview("brook", false, () => stopped++);
        audio.StopPreview();
        Cycle();
        audio.Update([a], true);
        Cycle();
        if (starts != 2 || stopped != 2) throw new Exception("A lone alarm restarted or a preview interfered");

        audio.Update([a, b, c], true);
        audio.Update([a, b, c], true);
        CheckState("dawn*");
        Cycle(); CheckState("sky*");
        Cycle(); CheckState("brook");
        Cycle(); CheckState("dawn*");
        Cycle(); CheckState("sky*");
        audio.Update([a, c], true);
        CheckState("dawn*");
        audio.Update([c], true);
        CheckState(null);
        audio.Update([c], true);
        CheckState(null);

        var snooze = new TimerItem { Id = "Later", Mode = "countdown", SnoozedAlarm = true, Tone = "sky" };
        audio.Update([snooze, a, b], true);
        CheckState("sky*");
        audio.Update([snooze, b], true);
        Cycle(); CheckState("sky*");
        audio.Update([snooze, b], false);
        CheckState(null);
        audio.Update([snooze, b], true);
        CheckState(null);
        audio.Preview("dawn", false, () => stopped++);
        Cycle(); CheckState(null);
        audio.Preview("sky", true, () => stopped++);
        audio.StopPreview(); audio.StopPreview();
        CheckState(null);
        if (stopped != 4) throw new Exception("Preview callbacks must run exactly once");

        int before = starts;
        var bad = new TimerItem { Id = "Bad", Mode = "alarm", Tone = "unavailable" };
        audio.Update([bad], true);
        audio.Update([bad], true);
        if (starts != before + 1) throw new Exception("Failed playback retried on every tick");
        audio.Update([bad, a, b], true);
        CheckState("dawn*");
        a.Version++;
        a.Tone = "brook";
        audio.Update([a], true);
        CheckState("brook*");
        audio.StopAll();
        CheckState(null);

        var home = Directory.CreateTempSubdirectory("worklog-playback-");
        string path = Path.Combine(home.FullName, "countdown-played.json");
        try
        {
            audio = Player(path);
            c.FinishedAt = 12345;
            audio.Update([c], true);
            CheckState("brook");
            before = starts;
            c.Version++; // e.g. an associated task was deleted
            audio.Update([c], true);
            if (starts != before) throw new Exception("Editing a task restarted the same countdown");
            audio.StopAll(); // restart during the one-shot sound, before the popup was dismissed
            audio = Player(path);
            audio.Update([c], true);
            CheckState(null);
            audio.Update([], true, [c]); // temporarily outside the available work area
            audio.Update([c], true);
            CheckState(null);
            audio.Update([c, snooze], true);
            CheckState("sky*");
            audio.StopAll();
            audio = Player(path);
            audio.Update([c, snooze], true);
            CheckState("sky*"); // snoozed alarms must ring again until acknowledged
            audio.Update([], true);
            if (File.Exists(path)) throw new Exception("Dismissed countdown record was not cleared");

            audio.Update([b, c], true);
            CheckState("sky*");
            audio.StopAll();
            audio = Player(path);
            audio.Update([c], true);
            CheckState("brook"); // waiting in the queue is not playback
            Cycle();
            c.FinishedAt++;
            audio.Update([c], true);
            CheckState("brook"); // same timer, new deadline
            audio.StopAll();

            File.WriteAllText(path, "malformed");
            audio = Player(path);
            audio.Update([c], true);
            CheckState("brook");
            audio.StopAll();
            audio = Player(Path.Combine(home.FullName, "missing", "record.json"));
            audio.Update([c], true);
            CheckState("brook");
            Cycle();
            audio.Update([c], true);
            CheckState(null);
        }
        finally
        {
            audio.StopAll();
            File.Delete(path);
            home.Delete();
        }
    }
}
