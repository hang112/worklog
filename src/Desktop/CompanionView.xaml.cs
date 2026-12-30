using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Worklog.Desktop;

internal sealed partial class CompanionView : Viewbox
{
    readonly DispatcherTimer clock = new(DispatcherPriority.Render);
    readonly long[] pressed = [-1000, -1000];
    readonly CompanionRigView? character;
    int nextHand, burst;
    long awakeSince;

    public CompanionView(CompanionSkin skin)
    {
        clock.Tick += (_, _) => DrawFrame(Environment.TickCount64);
        if (skin.Rig != null)
        {
            IsHitTestVisible = false;
            Focusable = false;
            Child = character = new CompanionRigView(skin.Rig.Value);
            return;
        }
        InitializeComponent();
        static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        void ColorBrush(string key, string hex)
        {
            var brush = new SolidColorBrush(ColorOf(hex));
            brush.Freeze();
            Resources[key] = brush;
        }
        void Gradient(string key, double x, string start, string middle, double stop, string end)
        {
            var brush = new LinearGradientBrush(ColorOf(start), ColorOf(end), new Point(), new Point(x, 1));
            brush.GradientStops.Add(new GradientStop(ColorOf(middle), stop));
            brush.Freeze();
            Resources[key] = brush;
        }
        ColorBrush("Highlight", skin.Highlight);
        ColorBrush("Trim", skin.Trim);
        ColorBrush("Shell", skin.Shell);
        ColorBrush("Outline", skin.Outline);
        ColorBrush("Shine", skin.Shine);
        ColorBrush("Cheeks", skin.Cheeks);
        ColorBrush("Eyes", skin.Eyes);
        Gradient("Case", .56, skin.Highlight, skin.Shell, .47, skin.Shadow);
        Gradient("Palm", .17, "#FFFDF3", skin.Hands, .67, skin.Shell);
        Rim.RadiusX = Rim.RadiusY = Visor.RadiusX = Visor.RadiusY = skin.VisorRadius;
        LeftEye.RadiusX = LeftEye.RadiusY = RightEye.RadiusX = RightEye.RadiusY = skin.EyeRadius;
        Light.Visibility = Shown(skin.Antenna == "light");
        Twin.Visibility = Shown(skin.Antenna == "twin");
        Sprout.Visibility = Shown(skin.Antenna == "sprout");
        foreach (var (layer, image) in skin.Layers)
        {
            var art = layer switch
            {
                "body" => BodyArt, "antenna" => AntennaArt, "head" => HeadArt,
                "left" => LeftArt, "right" => RightArt, _ => throw new ArgumentException(layer)
            };
            art.Children.Clear();
            art.Children.Add(new Image { Source = image, Width = 100, Height = 76, Stretch = Stretch.Fill });
        }
    }

    static Visibility Shown(bool visible) => visible ? Visibility.Visible : Visibility.Hidden;

    public void Start()
    {
        awakeSince = Environment.TickCount64;
        DrawFrame(awakeSince);
        clock.Start();
    }

    public void Stop() => clock.Stop();

    // Restart just the striking hand. The other hand can still be rebounding.
    public void Tap(long now)
    {
        burst = now - pressed[1 - nextHand] < 260 ? Math.Min(burst + 1, 4) : 1;
        pressed[nextHand] = now;
        nextHand = 1 - nextHand;
        // A character's breathing loop continues through consecutive keystrokes.
        if (character == null) awakeSince = now;
        DrawFrame(now);
    }

    internal void DrawFrame(long now)
    {
        long idle = now - awakeSince;
        bool motion = SystemParameters.ClientAreaAnimation;
        if (character != null)
        {
            bool active = character.Draw(idle, now - pressed[0], now - pressed[1], motion);
            clock.Interval = TimeSpan.FromMilliseconds(active ? 16 : motion ? 66 : 250);
            return;
        }
        bool sleeping = idle >= 8500;
        bool happy = burst >= 4 && idle < 420;
        Awake.Visibility = Shown(!happy && !sleeping);
        Happy.Visibility = Shown(happy);
        Sleepy.Visibility = Shown(sleeping);
        Blink.ScaleY = motion && idle % 5000 is >= 2750 and < 2880 ? .09 : 1;

        double breath = motion ? .8 * (Math.Cos(idle * Math.Tau / (sleeping ? 5300 : 3600)) - 1) : 0;
        int sign = nextHand == 1 ? -1 : 1;
        double left = Strike(now - pressed[0], LeftHand, LeftKey, LeftImpact, motion);
        double right = Strike(now - pressed[1], RightHand, RightKey, RightImpact, motion);
        double nod = nextHand == 1 ? left : right;
        Nod.Y = breath + (sleeping ? 2.7 : nod * 2.8);
        Tilt.Angle = sign * nod * 3.5;
        Wiggle.Angle = sleeping ? -14 : -sign * nod * 16;
        // Only the short downstroke and rebound need a high refresh rate.
        clock.Interval = TimeSpan.FromMilliseconds(idle < 200 ? 16 : sleeping ? 220 : 100);
    }

    double Strike(long age, TranslateTransform hand, TranslateTransform key, UIElement impact, bool motion)
    {
        double t = Math.Clamp((age + 12) / (burst >= 3 ? 148.0 : 194.0), 0, 1);
        double stroke = t < .21 ? 1 - Math.Pow(1 - t / .21, 2) :
            t < .63 ? .1 + .9 * Math.Cos((t - .21) * Math.PI / .42) :
            -.4 * (1 + Math.Cos((t - .63) * Math.PI / .37));
        if (!motion) stroke = 0;
        hand.Y = 6.3 * stroke;
        key.Y = 3.8 * Math.Max(0, stroke);
        impact.Opacity = Math.Clamp((.95 - t) * 2, 0, 1);
        return stroke;
    }
}
