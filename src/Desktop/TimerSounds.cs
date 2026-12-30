using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;
using Worklog.Core;

namespace Worklog.Desktop;

// A single dispatcher owns all transitions. The audio device loops a lone alarm
// continuously; the dispatcher only switches owners when another item is due.
internal sealed class AlarmPlayback(Func<string, bool, Action, bool> play, Action stop,
    string? playedPath = null) : DispatcherObject
{
    sealed record Request(string Tone, bool Loop, string? Owner, long FinishedAt, Action? Stopped = null);

    readonly List<Request> waiting = new();
    readonly Dictionary<string, long> played = ReadPlayed(playedPath);
    Request[] seen = [];
    Request? current;

    static Dictionary<string, long> ReadPlayed(string? path)
    {
        if (path == null || !File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(path)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    void SavePlayed()
    {
        if (playedPath == null) return;
        try
        {
            if (played.Count == 0) { File.Delete(playedPath); return; }
            string temp = playedPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(played));
            File.Move(temp, playedPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep in-memory deduplication even if the local directory is read-only.
        }
    }

    public void Update(IReadOnlyList<TimerItem> visible, bool enabled, IReadOnlyList<TimerItem>? pending = null)
    {
        VerifyAccess();
        // An item can temporarily fall below the screen limit without being dismissed.
        if (played.Count != 0)
        {
            int before = played.Count;
            foreach (var (id, at) in played)
                if (!(pending ?? visible).Any(t => !t.Loops && t.Id == id && t.FinishedAt == at)) played.Remove(id);
            if (before != played.Count) SavePlayed();
        }
        if (visible.Count == 0 && seen.Length == 0) return;
        // Unlinking a task changes the record version, not the occurrence of this alarm.
        var active = visible.Select(t => new Request(t.Tone, t.Loops, t.Id, t.FinishedAt)).ToArray();
        waiting.RemoveAll(request => !enabled || !active.Contains(request));
        foreach (var request in active)
        {
            if (!enabled || request.Tone == "none" || seen.Contains(request)) continue;
            if (!request.Loop && played.TryGetValue(request.Owner!, out long at) && at == request.FinishedAt) continue;
            waiting.Add(request);
        }
        // Remember muted or unplayable items so they don't replay on unmute or failure.
        seen = active;

        if (current != null && (current.Owner == null ? waiting.Count > 0 : !enabled || !active.Contains(current)))
            StopCurrent();
        Advance();
    }

    public void Preview(string tone, bool loop, Action stopped)
    {
        VerifyAccess();
        if (current?.Owner != null || tone == "none") { stopped(); return; }
        StopPreview();
        current = new Request(tone, loop, null, 0, stopped);
        if (!play(tone, loop, Boundary)) StopCurrent();
    }

    public void StopPreview()
    {
        VerifyAccess();
        if (current is { Owner: null }) StopCurrent();
    }

    public void StopAll()
    {
        VerifyAccess();
        waiting.Clear();
        seen = [];
        StopCurrent();
    }

    void Boundary()
    {
        VerifyAccess();
        if (current == null) return;
        if (current.Loop)
        {
            if (waiting.Count == 0) return;
            waiting.Add(current);
        }
        StopCurrent();
        Advance();
    }

    void StopCurrent()
    {
        if (current == null) return;
        var notify = current.Stopped;
        current = null;
        stop();
        notify?.Invoke();
    }

    void Advance()
    {
        while (current == null && waiting.Count != 0)
        {
            current = waiting[0];
            waiting.RemoveAt(0);
            if (!play(current.Tone, current.Loop, Boundary)) current = null;
            else if (!current.Loop)
            {
                // Record a successful start, never an item still waiting behind another sound.
                played[current.Owner!] = current.FinishedAt;
                SavePlayed();
            }
        }
    }
}

internal static class TimerSounds
{
    static readonly AlarmPlayback playback = new(Play, Stop, Path.Combine(Store.Home, "countdown-played.json"));
    static DispatcherTimer? timer;
    static GCHandle buffer;

    public static void Update(IReadOnlyList<TimerItem> visible, bool enabled, IReadOnlyList<TimerItem> pending)
        => playback.Update(visible, enabled, pending);
    public static void Preview(string tone, bool loop, Action stopped) => playback.Preview(tone, loop, stopped);
    public static void StopPreview() => playback.StopPreview();
    public static void StopAll() => playback.StopAll();

    [DllImport("winmm.dll", ExactSpelling = true)]
    static extern bool PlaySoundW(IntPtr sound, IntPtr module, uint flags);

    // The embedded files are PCM WAVs with the standard 44-byte header.
    internal static TimeSpan Duration(ReadOnlySpan<byte> wav)
    {
        if (wav.Length < 44 || !wav[..4].SequenceEqual("RIFF"u8) ||
            !wav.Slice(8, 8).SequenceEqual("WAVEfmt "u8) || !wav.Slice(36, 4).SequenceEqual("data"u8))
            return TimeSpan.Zero;
        uint rate = BinaryPrimitives.ReadUInt32LittleEndian(wav[28..]);
        uint bytes = BinaryPrimitives.ReadUInt32LittleEndian(wav[40..]);
        if (rate == 0 || bytes > wav.Length - 44) return TimeSpan.Zero;
        return TimeSpan.FromSeconds((double)bytes / rate);
    }

    static bool Play(string tone, bool loop, Action boundary)
    {
        const uint SND_ASYNC = 1, SND_NODEFAULT = 2, SND_MEMORY = 4, SND_LOOP = 8;
        try
        {
            using var stream = typeof(TimerSounds).Assembly.GetManifestResourceStream($"Worklog.TimerSounds.{tone}.wav");
            if (stream == null) return false;
            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            var duration = Duration(data);
            if (duration < TimeSpan.FromMilliseconds(100)) return false;

            // SND_MEMORY needs the same address until playback is explicitly stopped.
            buffer = GCHandle.Alloc(data, GCHandleType.Pinned);
            if (!PlaySoundW(buffer.AddrOfPinnedObject(), IntPtr.Zero,
                SND_ASYNC | SND_NODEFAULT | SND_MEMORY | (loop ? SND_LOOP : 0)))
            {
                buffer.Free();
                return false;
            }
            timer = new DispatcherTimer { Interval = duration };
            timer.Tick += (sender, _) => { if (sender == timer) boundary(); };
            timer.Start();
            return true;
        }
        catch (Exception ex) when (ex is IOException or DllNotFoundException or EntryPointNotFoundException)
        {
            if (buffer.IsAllocated) buffer.Free();
            return false;
        }
    }

    static void Stop()
    {
        timer?.Stop();
        timer = null;
        if (!buffer.IsAllocated) return;
        PlaySoundW(IntPtr.Zero, IntPtr.Zero, 0);
        buffer.Free();
    }
}
