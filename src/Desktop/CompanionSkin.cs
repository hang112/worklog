using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;
using Worklog.Core;

namespace Worklog.Desktop;

// A skin supplies artwork only. Its stable ID is the directory name, never a path read from JSON.
internal sealed record CompanionSkin
{
    [JsonIgnore] public string Id { get; init; } = "orange";
    [JsonRequired] public string Name { get; init; } = "暖橙";
    public string Antenna { get; init; } = "light";
    public double VisorRadius { get; init; } = 12;
    public double EyeRadius { get; init; } = 2.75;
    public string Highlight { get; init; } = "#FFBD65";
    public string Shell { get; init; } = "#FF8A38";
    public string Shadow { get; init; } = "#ED521D";
    public string Trim { get; init; } = "#DF5523";
    public string Outline { get; init; } = "#69331C";
    public string Eyes { get; init; } = "#FFEDB7";
    public string Shine { get; init; } = "#FFCF8B";
    public string Hands { get; init; } = "#FFD797";
    public string Cheeks { get; init; } = "#FF8457";
    [JsonIgnore] public Dictionary<string, BitmapSource> Layers { get; } = new();
    [JsonIgnore] public (int Width, int Height, int Overlap) Size { get; init; } = (90, 74, 2);
    [JsonIgnore] public Lazy<CompanionRig>? Rig { get; init; }

    public static readonly CompanionSkin Orange = new();
    static readonly CompanionSkin[] BuiltIn = [
        Orange,
        new() {
            Id = "ice", Name = "冰蓝", Antenna = "twin", VisorRadius = 7, EyeRadius = 1.2,
            Highlight = "#F6FAFF", Shell = "#ADC9FF", Shadow = "#657CF9", Trim = "#5065C2",
            Outline = "#2B4175", Eyes = "#96F5FF", Shine = "#FFFFFF", Hands = "#E7F2FF", Cheeks = "#7DB8FF"
        },
        new() {
            Id = "mint", Name = "薄荷", Antenna = "sprout", VisorRadius = 15,
            Highlight = "#DBF8BB", Shell = "#6EDDB4", Shadow = "#2F9D8C", Trim = "#26786E",
            Outline = "#21453E", Eyes = "#D1FFB5", Shine = "#F5FFBF", Hands = "#BAFDE3", Cheeks = "#FF9D73"
        },
        new() {
            Id = "furina", Name = "芙宁娜", Size = (124, 128, 3),
            Rig = new(() => new CompanionRig("furina"))
        }
    ];
    public static string Folder => Path.Combine(Store.Home, "skins");
    static string Preference => Path.Combine(Store.Home, "companion.txt");
    const string Hidden = "off";

    public static (string Id, bool IsHidden) ReadPreference()
    {
        try
        {
            if (File.Exists(Preference) && new FileInfo(Preference).Length <= 1024)
            {
                var lines = File.ReadAllLines(Preference);
                if (lines.Length > 0) return (lines[0], lines.Length > 1 && lines[1] == Hidden);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return (Orange.Id, false);
    }
    public static void SavePreference(CompanionSkin skin, bool hidden) =>
        File.WriteAllText(Preference, hidden ? skin.Id + "\n" + Hidden : skin.Id);

    public static CompanionSkin Resolve(string id) =>
        BuiltIn.FirstOrDefault(s => s.Id == id) ??
        Discover(out _, id).Find(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? Orange;

    bool Valid()
    {
        string[] colors = [Highlight, Shell, Shadow, Trim, Outline, Eyes, Shine, Hands, Cheeks];
        return !string.IsNullOrWhiteSpace(Name) && Name.Length <= 24 && !Name.Any(char.IsControl)
            && Antenna is "light" or "twin" or "sprout" or "none"
            && VisorRadius is >= 0 and <= 15 && EyeRadius is >= 0 and <= 3
            && colors.All(c => c is { Length: 7 } && c[0] == '#' && c.Skip(1).All(Uri.IsHexDigit));
    }

    static CompanionSkin Load(DirectoryInfo dir)
    {
        string path = Path.Combine(dir.FullName, "skin.json");
        using var file = File.OpenRead(path);
        if (file.Length > 16384) throw new InvalidDataException();
        var skin = JsonSerializer.Deserialize<CompanionSkin>(file, Store.Json);
        if (skin == null || !skin.Valid()) throw new InvalidDataException();
        foreach (string layer in new[] { "body", "head", "antenna", "left", "right" })
        {
            string png = Path.Combine(dir.FullName, layer + ".png");
            if (!File.Exists(png)) continue;
            using var image = File.OpenRead(png);
            if (image.Length > 1024 * 1024) throw new InvalidDataException();
            var decoder = new PngBitmapDecoder(image, BitmapCreateOptions.None, BitmapCacheOption.OnDemand);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth > 600 || frame.PixelWidth * 76L != frame.PixelHeight * 100L)
                throw new InvalidDataException();
            // Detach from the file so designers can overwrite the artwork while the app runs.
            var bitmap = new WriteableBitmap(frame);
            bitmap.Freeze();
            skin.Layers.Add(layer, bitmap);
        }
        return skin with { Id = dir.Name };
    }

    public static List<CompanionSkin> Discover(out int skipped, string? requested = null)
    {
        skipped = 0;
        var skins = new List<CompanionSkin>(BuiltIn);
        var ids = BuiltIn.Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ids.Add(Hidden);
        if (!Directory.Exists(Folder)) return skins;
        try
        {
            foreach (var dir in new DirectoryInfo(Folder).EnumerateDirectories().OrderBy(d => d.Name))
            {
                if (requested != null && !dir.Name.Equals(requested, StringComparison.OrdinalIgnoreCase)) continue;
                if (!File.Exists(Path.Combine(dir.FullName, "skin.json"))) continue;
                if (!ids.Add(dir.Name)) { skipped++; continue; }
                try { skins.Add(Load(dir)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
                    or JsonException or FormatException or NotSupportedException or ArgumentException
                    or System.Runtime.InteropServices.COMException) { skipped++; }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
        return skins;
    }
}
