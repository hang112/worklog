using System;
using System.Windows;
using System.Windows.Media;
using Worklog.Core;

namespace Worklog.Desktop;

// The hands show the alarm time. Only the outer ring advances.
internal sealed class TimerDial : FrameworkElement
{
    readonly TimerItem item;
    readonly Pen stroke;
    double progress;

    public TimerDial(TimerItem item, double size, string color)
    {
        this.item = item;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        stroke = new Pen(Ui.B(color), size * 2.1 / 24)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        stroke.Freeze();
        Refresh();
    }

    public void Refresh()
    {
        // Reuse the host's heartbeat. Long alarms rarely need another visible frame.
        double fraction = 1 - (item.EndAt - Store.Now) / (double)Math.Max(1, item.Duration);
        double next = Math.Round(Math.Clamp(fraction, 0, 1) * 720) / 720;
        if (progress == next) return;
        progress = next;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double unit = Math.Min(ActualWidth, ActualHeight) / 24;
        double radius = 10 * unit;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        Point At(double turns, double distance) => new(
            center.X + distance * Math.Sin(turns * Math.Tau),
            center.Y - distance * Math.Cos(turns * Math.Tau));

        dc.PushOpacity(progress == 1 ? 1 : .29);
        dc.DrawEllipse(null, stroke, center, radius, radius);
        dc.Pop();
        if (progress is > 0 and < 1)
        {
            var arc = new StreamGeometry();
            using (var path = arc.Open())
            {
                path.BeginFigure(At(0, radius), false, false);
                path.ArcTo(At(progress, radius), new Size(radius, radius), 0,
                    progress > .5, SweepDirection.Clockwise, true, false);
            }
            arc.Freeze();
            dc.DrawGeometry(null, stroke, arc);
        }

        var target = DateTimeOffset.FromUnixTimeMilliseconds(item.EndAt).LocalDateTime;
        dc.DrawLine(stroke, center, At((target.Hour % 12 + target.Minute / 60d) / 12, unit * 4));
        dc.DrawLine(stroke, center, At(target.Minute / 60d, unit * 6.4));
        dc.DrawEllipse(stroke.Brush, null, center, unit * 1.3, unit * 1.3);
    }
}
