using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Worklog.Desktop;

static class CompanionChecks
{
    [StructLayout(LayoutKind.Sequential)]
    struct Device
    {
        public ushort Page, Usage;
        public uint Flags;
        public nint Target;
    }

    [DllImport("user32.dll")]
    static extern uint GetRegisteredRawInputDevices([Out] Device[] items, ref uint count, uint size);

    public static void Registration(nint owner, bool enabled)
    {
        uint count = 32;
        var devices = new Device[count];
        if (GetRegisteredRawInputDevices(devices, ref count, (uint)Marshal.SizeOf<Device>()) == uint.MaxValue)
            throw new Exception("Could not check raw input registration");
        foreach (int usage in new[] { 2, 6 })
            if (devices.Any(d => d.Page == 1 && d.Usage == usage && (d.Flags & 0x100) != 0 && d.Target == owner) != enabled)
                throw new Exception($"Unexpected raw input registration for {usage}");
    }

    // Check actual rendered hands, independently of how the animation stores its bone transforms.
    static void CheckFurina(Func<FrameworkElement, string, RenderTargetBitmap> capture)
    {
        var skin = CompanionSkin.Resolve("furina");
        if (skin.Id != "furina" || skin.Name != "芙宁娜") throw new Exception("Missing Furina artwork");
        var view = new CompanionView(skin);
        if (view.Child is not CompanionRigView rig || view.IsHitTestVisible || view.Focusable)
            throw new Exception("Expected a noninteractive character rig");
        void Layout(Size size)
        {
            view.Measure(size);
            view.Arrange(new Rect(size));
        }
        Layout(new Size(124, 128));
        view.DrawFrame(3600);
        capture(view, "companion-furina-window");
        Layout(new Size(330, 342));
        (double Left, double Right, int[] Pixels) Frame(string name)
        {
            var bitmap = capture(view, "companion-furina-" + name);
            int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
            var pixels = new int[width * height];
            bitmap.CopyPixels(pixels, width * 4, 0);
            // Warm fingers against blue cuffs and keys, measured as a fraction of the canvas.
            double HandY(int start)
            {
                int sum = 0, count = 0;
                for (int y = height * 84 / 100; y < height * 98 / 100; y++)
                    for (int x = width * start / 100; x < width * (start + 18) / 100; x++)
                    {
                        int pixel = pixels[y * width + x];
                        int red = (pixel >> 16) & 255, blue = pixel & 255;
                        if (red > 190 && red > blue + 5) { sum += y; count++; }
                    }
                if (count < 100) throw new Exception("Missing hand in " + name);
                return (double)sum / count / height;
            }
            return (HandY(26), HandY(56), pixels);
        }
        var idle = Frame("idle");
        view.Tap(3600); view.DrawFrame(3652);
        var left = Frame("left");
        view.Tap(3750); view.DrawFrame(3802);
        var right = Frame("right-rebound");
        view.DrawFrame(7200);
        var settled = Frame("settled");
        if (Math.Abs(idle.Left - settled.Left) > .004 || Math.Abs(idle.Right - settled.Right) > .004)
            throw new Exception("Furina did not return to rest");
        if (SystemParameters.ClientAreaAnimation)
        {
            if (left.Left < idle.Left + .006 || Math.Abs(left.Right - idle.Right) > .004 ||
                right.Right < idle.Right + .006 || right.Left > idle.Left - .004)
                throw new Exception("Furina hands did not alternate through the rebound");
        }
        // Exercise the stationary key feedback even on machines with animations enabled.
        rig.Draw(1800, 52, 202, false);
        var dim = Frame("reduced-motion");
        rig.Draw(1830, 103, 253, false);
        var restored = Frame("reduced-rest");
        if (idle.Pixels.SequenceEqual(dim.Pixels) || !idle.Pixels.SequenceEqual(restored.Pixels) ||
            Math.Abs(dim.Left - idle.Left) > .003 || Math.Abs(dim.Right - idle.Right) > .003)
            throw new Exception("Reduced motion should give visible feedback without moving the hands");
    }

    public static void Artwork(Func<FrameworkElement, string, RenderTargetBitmap> capture)
    {
        // Only make/down events count. In particular, motion, wheel deltas and releases are silent.
        if (CompanionInput.CountTaps(1, 0, 0) != 1 || CompanionInput.CountTaps(1, 2, 0) != 1 ||
            CompanionInput.CountTaps(1, 3, 0) != 0 || CompanionInput.CountTaps(0, 0, 0) != 0 ||
            CompanionInput.CountTaps(0, 0, 0xEAA) != 0 || CompanionInput.CountTaps(0, 0, 0x155) != 5 ||
            CompanionInput.CountTaps(2, 0, 1) != 0) throw new Exception("Incorrect tap filtering");
        var view = new CompanionView(CompanionSkin.Orange);
        var size = new Size(200, 164);
        view.Measure(size); view.Arrange(new Rect(size));
        capture(view, "companion-orange");
        view.Tap(1000); view.DrawFrame(1028);
        if (SystemParameters.ClientAreaAnimation && (view.LeftHand.Y < 5 || view.RightHand.Y != 0))
            throw new Exception("First tap did not strike the left key");
        capture(view, "companion-tap");
        view.Tap(1100); view.DrawFrame(1128);
        if (SystemParameters.ClientAreaAnimation && (view.RightHand.Y < 5 || view.LeftHand.Y >= 0))
            throw new Exception("Hands did not alternate through the rebound");
        view.Tap(1200); view.Tap(1300);
        if (view.Happy.Visibility != Visibility.Visible) throw new Exception("Missing rapid tap expression");
        view.DrawFrame(10000);
        if (view.Sleepy.Visibility != Visibility.Visible || view.RightHand.Y != 0) throw new Exception("Did not sleep");
        view.Tap(10001);
        if (view.Awake.Visibility != Visibility.Visible) throw new Exception("Did not wake up immediately");
        CheckFurina(capture);

        string Add(string folder, string json)
        {
            var dir = Directory.CreateDirectory(Path.Combine(CompanionSkin.Folder, folder));
            File.WriteAllText(Path.Combine(dir.FullName, "skin.json"), json);
            return dir.FullName;
        }
        Add("ORANGE", """{"name":"blocked"}""");
        Add("FURINA", """{"name":"blocked"}""");
        Add("malformed", "{");
        Add("bad-color", """{"name":"wrong","shell":"bad"}""");
        Add("missing-name", "{}");
        string custom = Add("violet", """{"name":"紫罗兰","shell":"#BB88FF","antenna":"twin"}""");
        var img = new PngBitmapEncoder();
        var canvas = new RenderTargetBitmap(200, 152, 96, 96, PixelFormats.Pbgra32);
        img.Frames.Add(BitmapFrame.Create(canvas));
        string layer = Path.Combine(custom, "left.png");
        using (var stream = File.Create(layer)) img.Save(stream);
        var skins = CompanionSkin.Discover(out int skipped);
        if (skipped != 5 || skins.Count != 5 || skins.Last().Name != "紫罗兰" ||
            skins.Last().Layers["left"].PixelWidth != 200 || CompanionSkin.Resolve("missing").Id != "orange")
            throw new Exception("Skin discovery, layers or fallback failed");
        File.WriteAllText(layer, "bad PNG");
        if (CompanionSkin.Resolve("violet").Id != "orange") throw new Exception("Invalid artwork must be skipped");
        File.Delete(layer);
    }
}
