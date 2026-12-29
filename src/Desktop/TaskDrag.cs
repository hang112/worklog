using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

internal sealed partial class MainWindow
{
    const int TaskRowHeight = 32;
    readonly DispatcherTimer dragScroll = new() { Interval = TimeSpan.FromMilliseconds(65) };
    readonly Border insertLine = new()
    {
        Height = 2, Background = B(Accent), CornerRadius = new CornerRadius(1),
        IsHitTestVisible = false
    };
    Grid? pendingRow;
    Point rowPress;
    bool draggingTask;
    long dragRevision;
    int dragFrom, dragTo = -1;

    void ConfigureTaskDrag()
    {
        Grid.SetColumnSpan(insertLine, 5);
        Panel.SetZIndex(insertLine, 1);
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
        dragScroll.Tick += (_, _) =>
        {
            var point = Mouse.GetPosition(scroll);
            if (Mouse.LeftButton != MouseButtonState.Pressed) { EndTaskDrag(false); return; }
            int direction = ScrollDirection(point);
            if (direction != 0)
            {
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + direction * TaskRowHeight / 2);
                scroll.UpdateLayout();
            }
            AimTaskDrag(point);
        };
    }

    void PrepareTaskDrag(Grid line, Point point)
    {
        if (rows.Children.Count < 2 || draggingTask) return;
        pendingRow = line;
        rowPress = point;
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
        dragFrom = rows.Children.IndexOf(pendingRow!);
        scroll.Cursor = Cursors.SizeNS;
        scroll.ForceCursor = true;
        pendingRow!.Background = B("#49322B");
    }

    int ScrollDirection(Point point)
    {
        if (point.X < 0 || point.X > scroll.ActualWidth) return 0;
        if (point.Y < 18 && scroll.VerticalOffset > 0) return -1;
        if (point.Y > scroll.ActualHeight - 18 && scroll.VerticalOffset < scroll.ScrollableHeight) return 1;
        return 0;
    }

    void AimTaskDrag(Point point)
    {
        dragScroll.IsEnabled = ScrollDirection(point) != 0;
        int target = new Rect(scroll.RenderSize).Contains(point)
            ? Math.Min(rows.Children.Count - 1, (int)((scroll.VerticalOffset + point.Y) / TaskRowHeight))
            : -1;
        if (target == dragTo) return;
        if (insertLine.Parent is Grid previous) previous.Children.Remove(insertLine);
        dragTo = target;
        if (target < 0 || target == dragFrom) return;
        insertLine.VerticalAlignment = target < dragFrom ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        ((Grid)rows.Children[target]).Children.Add(insertLine);
    }

    void EndTaskDrag(bool commit)
    {
        pendingRow = null;
        if (!draggingTask) return;
        draggingTask = false;
        dragScroll.Stop();
        if (insertLine.Parent is Grid previous) previous.Children.Remove(insertLine);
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
