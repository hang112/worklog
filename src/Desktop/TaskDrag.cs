using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

internal sealed partial class MainWindow
{
    const int TaskRowHeight = 32;
    readonly DispatcherTimer dragScroll = new() { Interval = TimeSpan.FromMilliseconds(20) };
    readonly Border dragSurface = new()
    {
        Background = B("#343740"), BorderBrush = B("#555966"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6), Margin = new Thickness(-3, 0, -3, 0),
        Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Direction = 270, Opacity = .35 },
        IsHitTestVisible = false
    };
    Grid? pendingRow;
    Point rowPress;
    double grabOffset, dragOrigin, dragHeight, dragLimit;
    double[] dragMidpoints = [];
    bool draggingTask;
    long dragRevision;
    int dragFrom, dragTo = -1;

    void ConfigureTaskDrag()
    {
        Panel.SetZIndex(dragSurface, -1);
        scroll.PreviewMouseMove += (_, e) =>
        {
            if (pendingRow == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { EndTaskDrag(false); return; }
            ContinueTaskDrag(e.GetPosition(scroll));
            if (draggingTask) e.Handled = true;
        };
        scroll.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!draggingTask) { pendingRow = null; return; }
            e.Handled = true;
            AimTaskDrag(e.GetPosition(scroll));
            EndTaskDrag(true);
        };
        scroll.LostMouseCapture += (_, e) =>
        {
            if (draggingTask && e.OriginalSource == scroll) EndTaskDrag(false);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (!draggingTask) return;
            if (e.Key == Key.Escape) EndTaskDrag(false);
            e.Handled = true;
        };
        Deactivated += (_, _) => EndTaskDrag(false);
        scroll.ScrollChanged += (_, e) =>
        {
            if (draggingTask && e.VerticalChange != 0) AimTaskDrag(Mouse.GetPosition(scroll));
        };
        dragScroll.Tick += (_, _) =>
        {
            if (Mouse.LeftButton != MouseButtonState.Pressed) { EndTaskDrag(false); return; }
            int direction = ScrollDirection(Mouse.GetPosition(scroll));
            if (direction == 0) dragScroll.Stop();
            else scroll.ScrollToVerticalOffset(scroll.VerticalOffset + direction * 5);
        };
    }

    void PrepareTaskDrag(Grid line, Point point)
    {
        if (rows.Children.Count < 2 || draggingTask) return;
        pendingRow = line;
        rowPress = point;
        dragFrom = rows.Children.IndexOf(line);
        grabOffset = point.Y + scroll.VerticalOffset;
        dragRevision = state.Revision;
    }

    void ContinueTaskDrag(Point point)
    {
        if (pendingRow == null) return;
        if (!draggingTask)
        {
            if (Math.Abs(point.Y - rowPress.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            // Capture can synchronously send a new MouseMove. Ignore it during
            // the transfer, otherwise it can cancel or start this drag twice.
            var row = pendingRow;
            pendingRow = null;
            if (!scroll.CaptureMouse()) return;
            if (row.Parent != rows || !scroll.IsMouseCaptured)
            {
                if (scroll.IsMouseCaptured) scroll.ReleaseMouseCapture();
                return;
            }
            pendingRow = row;
            StartTaskDrag();
        }
        AimTaskDrag(point);
    }

    void StartTaskDrag()
    {
        draggingTask = true;
        dragTo = dragFrom;
        rows.IsHitTestVisible = false;
        scroll.Cursor = Cursors.SizeNS;
        scroll.ForceCursor = true;
        var row = pendingRow!;

        // The source can occupy any gap in the remaining list. Cache the halfway
        // points between those gaps before any of the rows start moving.
        dragMidpoints = new double[rows.Children.Count - 1];
        dragLimit = 0;
        int slot = 0;
        foreach (Grid item in rows.Children)
        {
            double height = item.ActualHeight > 0 ? item.ActualHeight : item.Height;
            if (item == row)
            {
                dragOrigin = dragLimit;
                dragHeight = height;
                grabOffset -= dragOrigin;
                continue;
            }
            dragMidpoints[slot++] = dragLimit + height / 2;
            dragLimit += height;
        }
        Panel.SetZIndex(row, 1);
        Grid.SetColumnSpan(dragSurface, row.ColumnDefinitions.Count);
        Grid.SetRowSpan(dragSurface, Math.Max(1, row.RowDefinitions.Count));
        row.Children.Add(dragSurface);
        row.RenderTransform = new TranslateTransform();
    }

    int ScrollDirection(Point point)
    {
        if (!new Rect(scroll.RenderSize).Contains(point)) return 0;
        if (point.Y < 18 && scroll.VerticalOffset > 0) return -1;
        if (point.Y > scroll.ActualHeight - 18 && scroll.VerticalOffset < scroll.ScrollableHeight) return 1;
        return 0;
    }

    void AimTaskDrag(Point point)
    {
        dragScroll.IsEnabled = ScrollDirection(point) != 0;
        bool inside = new Rect(scroll.RenderSize).Contains(point);
        scroll.Cursor = inside ? Cursors.SizeNS : Cursors.No;
        dragSurface.Visibility = inside ? Visibility.Visible : Visibility.Hidden;

        // Keep the original grab point under the pointer and the entire row in view.
        double last = Math.Min(dragLimit, scroll.VerticalOffset + scroll.ActualHeight - dragHeight);
        double top = inside ? Math.Clamp(scroll.VerticalOffset + point.Y - grabOffset,
            scroll.VerticalOffset, Math.Max(scroll.VerticalOffset, last)) : dragOrigin;
        ((TranslateTransform)pendingRow!.RenderTransform).Y = top - dragOrigin;

        // Only the rows crossed since the last midpoint move. The underlying
        // collection stays in its original order until the drop is committed.
        int target = -1;
        if (inside)
        {
            int index = Array.BinarySearch(dragMidpoints, top);
            target = index < 0 ? ~index : index + 1;
        }
        if (target == dragTo) return;
        int previous = dragTo < 0 ? dragFrom : dragTo;
        int next = target < 0 ? dragFrom : target;
        dragTo = target;
        for (int i = Math.Min(previous, next); i <= Math.Max(previous, next); i++)
        {
            if (i == dragFrom) continue;
            int shift = i < dragFrom && i >= next ? 1 : i > dragFrom && i <= next ? -1 : 0;
            SlideRow((Grid)rows.Children[i], shift);
        }
    }

    void SlideRow(Grid row, int shift)
    {
        double offset = shift * dragHeight;
        if (row.RenderTransform is not TranslateTransform move)
            row.RenderTransform = move = new TranslateTransform();
        if ((double)move.GetAnimationBaseValue(TranslateTransform.YProperty) == offset) return;
        double from = move.Y;
        move.BeginAnimation(TranslateTransform.YProperty, null);
        move.Y = offset;
        if (!row.IsLoaded || !SystemParameters.ClientAreaAnimation) return;
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, offset, TimeSpan.FromMilliseconds(115))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    void EndTaskDrag(bool commit)
    {
        var row = pendingRow;
        pendingRow = null;
        if (!draggingTask) return;
        draggingTask = false;
        dragMidpoints = [];
        dragScroll.Stop();
        row!.Children.Remove(dragSurface);
        rows.IsHitTestVisible = true;
        scroll.ForceCursor = false;
        scroll.ClearValue(CursorProperty);
        if (scroll.IsMouseCaptured) scroll.ReleaseMouseCapture();
        int target = dragTo;
        dragTo = -1;
        if (commit && target >= 0 && target != dragFrom)
        {
            long before = state.Revision;
            var ids = rows.Children.Cast<Grid>().Select(row => (string)row.Tag).ToArray();
            ActionSafe(() => store.Execute("task move", ids[dragFrom], new()
            {
                [target < dragFrom ? "before" : "after"] = ids[target],
                ["visible"] = string.Join(',', ids)
            }, ifVersion: dragRevision));
            if (state.Revision != before) return;
        }
        // A reload may have been deferred while the pointer owned the list.
        DrawRows();
    }
}
