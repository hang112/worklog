using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Worklog.Desktop;

// Only the bundled illustrations use this subset of the rig format: rigid PNG regions,
// a parent-first bone list, and linear rotation/translation tracks. No external code or SDK.
internal sealed class CompanionRig
{
    internal record struct Pose(Vector Offset, double Degrees);
    internal sealed record Part(int Bone, BitmapSource Source, Rect Bounds, string Slot);
    readonly record struct Key(double Time, Vector Value);
    sealed record Track(int Bone, bool Rotation, Key[] Keys)
    {
        public Vector Sample(double time)
        {
            int i = 1;
            while (i < Keys.Length && time > Keys[i].Time) i++;
            if (i == Keys.Length) return Keys[^1].Value;
            var a = Keys[i - 1];
            var b = Keys[i];
            return a.Value + (b.Value - a.Value) * ((time - a.Time) / (b.Time - a.Time));
        }
    }

    sealed class Clip(Track[] tracks)
    {
        public double Duration { get; } = tracks.Max(t => t.Keys[^1].Time);

        public void Add(Pose[] pose, double time)
        {
            if (time < 0 || time >= Duration) return;
            foreach (var track in tracks)
            {
                var value = track.Sample(time);
                ref var joint = ref pose[track.Bone];
                if (track.Rotation) joint.Degrees += value.X;
                else joint.Offset += value;
            }
        }
    }

    readonly Pose[] rest;
    readonly int[] parents;
    readonly Clip idle, left, right;
    public Size CanvasSize { get; }
    public Part[] Parts { get; }
    public int BoneCount => rest.Length;
    public double TapDuration => Math.Max(left.Duration, right.Duration);

    public CompanionRig(string id)
    {
        Stream Resource(string file) => typeof(CompanionRig).Assembly
            .GetManifestResourceStream($"Worklog.Companions.{id}.{file}") ?? throw new FileNotFoundException(file);
        using var stream = Resource("rig.json");
        using var document = JsonDocument.Parse(stream);
        var data = document.RootElement;
        var skeleton = data.GetProperty("skeleton");
        // Leave room around the art for the moving curl and sleeves, as in the preview.
        CanvasSize = new Size(skeleton.GetProperty("width").GetDouble() + 100,
            skeleton.GetProperty("height").GetDouble() + 20);
        var bones = data.GetProperty("bones");
        rest = new Pose[bones.GetArrayLength()];
        parents = new int[rest.Length];
        var indices = new Dictionary<string, int>();
        foreach (var bone in bones.EnumerateArray())
        {
            int i = indices.Count;
            parents[i] = i == 0 ? -1 : indices[bone.GetProperty("parent").GetString()!];
            rest[i].Offset = i == 0 ? new Vector(CanvasSize.Width / 2, CanvasSize.Height - 10) : Offset(bone);
            indices.Add(bone.GetProperty("name").GetString()!, i);
        }

        // Keep draw order independent of bone order. The hands must cover the moving keys.
        var attachments = data.GetProperty("skins")[0].GetProperty("attachments");
        var parts = new List<Part>();
        foreach (var slot in data.GetProperty("slots").EnumerateArray())
        {
            string name = slot.GetProperty("name").GetString()!;
            var region = attachments.GetProperty(name).GetProperty(slot.GetProperty("attachment").GetString()!);
            using var png = Resource(region.GetProperty("path").GetString() + ".png");
            var image = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            image.Freeze();
            var center = Offset(region);
            double w = region.GetProperty("width").GetDouble(), h = region.GetProperty("height").GetDouble();
            var bounds = new Rect(center.X - w / 2, center.Y - h / 2, w, h);
            parts.Add(new Part(indices[slot.GetProperty("bone").GetString()!], image, bounds, name));
        }
        Parts = parts.ToArray();
        idle = ReadClip("idle");
        left = ReadClip("tap_l");
        right = ReadClip("tap_r");

        Clip ReadClip(string name)
        {
            var tracks = new List<Track>();
            var animated = data.GetProperty("animations").GetProperty(name).GetProperty("bones");
            foreach (var joint in animated.EnumerateObject())
            foreach (var channel in joint.Value.EnumerateObject())
            {
                bool rotation = channel.Name == "rotate";
                var frames = channel.Value.EnumerateArray().Select(frame => new Key(
                    frame.GetProperty("time").GetDouble() * 1000,
                    rotation ? new Vector(-frame.GetProperty("value").GetDouble(), 0) : Offset(frame))).ToArray();
                tracks.Add(new Track(indices[joint.Name], rotation, frames));
            }
            return new Clip(tracks.ToArray());
        }
    }

    // Convert the illustration's upward Y axis to WPF's downward Y axis on load.
    static Vector Offset(JsonElement node) => new(node.GetProperty("x").GetDouble(), -node.GetProperty("y").GetDouble());

    public void Evaluate(Pose[] pose, Matrix[] world, long elapsed, long leftAge, long rightAge)
    {
        rest.CopyTo(pose, 0);
        idle.Add(pose, elapsed % idle.Duration);
        left.Add(pose, leftAge);
        right.Add(pose, rightAge);
        for (int i = 0; i < pose.Length; i++)
        {
            var matrix = Matrix.Identity;
            var joint = pose[i];
            if (joint.Degrees != 0) matrix.Rotate(joint.Degrees);
            matrix.Translate(joint.Offset.X, joint.Offset.Y);
            if (parents[i] >= 0) matrix.Append(world[parents[i]]);
            world[i] = matrix;
        }
    }
}

// The picker and overlay share immutable art, but each owns its own pose and transforms.
internal sealed class CompanionRigView : Canvas
{
    readonly CompanionRig rig;
    readonly CompanionRig.Pose[] pose;
    readonly Matrix[] world;
    readonly MatrixTransform[] transforms;
    readonly Image?[] keys = new Image?[2];

    public CompanionRigView(CompanionRig rig)
    {
        this.rig = rig;
        Width = rig.CanvasSize.Width;
        Height = rig.CanvasSize.Height;
        pose = new CompanionRig.Pose[rig.BoneCount];
        world = new Matrix[rig.BoneCount];
        transforms = new MatrixTransform[rig.Parts.Length];
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        for (int i = 0; i < rig.Parts.Length; i++)
        {
            var part = rig.Parts[i];
            transforms[i] = new MatrixTransform();
            var image = new Image
            {
                Width = part.Bounds.Width, Height = part.Bounds.Height, Source = part.Source,
                RenderTransform = transforms[i], Stretch = Stretch.Fill
            };
            if (part.Slot == "key_l") keys[0] = image;
            if (part.Slot == "key_r") keys[1] = image;
            Children.Add(image);
        }
        Draw(0, -1, -1, false);
    }

    public bool Draw(long elapsed, long leftAge, long rightAge, bool motion)
    {
        rig.Evaluate(pose, world, motion ? elapsed : 0, motion ? leftAge : -1, motion ? rightAge : -1);
        for (int i = 0; i < transforms.Length; i++)
        {
            var part = rig.Parts[i];
            var matrix = world[part.Bone];
            matrix.TranslatePrepend(part.Bounds.X, part.Bounds.Y);
            if (matrix != transforms[i].Matrix) transforms[i].Matrix = matrix;
        }
        // With Windows animations off, keep an immediate, stationary key response.
        if (keys[0] is { } l) l.Opacity = !motion && leftAge is >= 0 and < 100 ? .35 : 1;
        if (keys[1] is { } r) r.Opacity = !motion && rightAge is >= 0 and < 100 ? .35 : 1;
        return Math.Min(leftAge, rightAge) < (motion ? rig.TapDuration : 100);
    }
}
