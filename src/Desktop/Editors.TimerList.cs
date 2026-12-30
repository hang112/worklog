using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Worklog.Core;

namespace Worklog.Desktop;

internal static partial class Editors
{
    // Both entry points use the same rows and their owner's existing clock.
    internal sealed class TimerPanel : Border
    {
        const int RowHeight = 43;
        readonly Window owner;
        readonly Store store;
        readonly Action<Action> run;
        readonly StackPanel rows = new();
        readonly ScrollViewer scroll = new()
        {
            MaxHeight = RowHeight * 4,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly,
            Focusable = false
        };
        readonly List<(TimerItem Item, TextBlock Time, TextBlock Day, TimerDial? Dial)> clocks = new();
        internal Popup Options { get; } = new() { AllowsTransparency = true, StaysOpen = false, Placement = PlacementMode.Top };

        internal TimerPanel(Window owner, Store store, Action<Action> run)
        {
            this.owner = owner;
            this.store = store;
            this.run = run;
            Background = Ui.B("#28292F");
            BorderBrush = Ui.B("#3C3E47");
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(10);
            Padding = new Thickness(5, 2, 5, 2);
            AutomationProperties.SetAutomationId(this, "TimerListPanel");
            AutomationProperties.SetName(this, "全部计时器");
            AutomationProperties.SetAutomationId(scroll, "TimerListScroll");
            scroll.Content = rows;
            var thumb = new Border
            {
                Background = Ui.B("#686C76"), Width = 2, CornerRadius = new CornerRadius(1),
                VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right,
                Visibility = Visibility.Collapsed, IsHitTestVisible = false
            };
            scroll.ScrollChanged += (_, e) =>
            {
                if (e.VerticalChange != 0) Options.IsOpen = false;
                if (e.ViewportHeight < 1 || scroll.ScrollableHeight < 1) { thumb.Visibility = Visibility.Collapsed; return; }
                thumb.Visibility = Visibility.Visible;
                thumb.Height = Math.Max(8, e.ViewportHeight * (e.ViewportHeight - 6) / e.ExtentHeight);
                double top = 3 + e.VerticalOffset / scroll.ScrollableHeight * (e.ViewportHeight - 6 - thumb.Height);
                thumb.Margin = new Thickness(0, top, -3, 0);
            };
            Child = new Grid { Children = { scroll, thumb } };
            IsVisibleChanged += (_, _) => { if (!IsVisible) Options.IsOpen = false; };
        }

        // Reserve space above the footer. The pointer stays attached to the count button.
        internal Grid WithPointer()
        {
            Margin = new Thickness(0, 0, 0, 9);
            var pointer = new Path
            {
                Data = Geometry.Parse("M0,0 L6,6 L12,0"), Fill = Background, Stroke = BorderBrush,
                StrokeThickness = 1, StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(23, 0, 0, 3), IsHitTestVisible = false
            };
            var card = new Grid { Margin = new Thickness(8, 6, 8, 0), Children = { this, pointer } };
            card.IsVisibleChanged += (_, _) =>
            {
                if (!card.IsVisible || !SystemParameters.ClientAreaAnimation) return;
                var offset = new TranslateTransform();
                card.RenderTransform = offset;
                offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(140))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
                });
            };
            return card;
        }

        internal static StackPanel Controls(int count, Action close, Action create)
        {
            var toggle = Ui.Btn(Ui.Row(Ui.Glyph("timer", Ui.Accent, 15),
                Ui.Gap(Ui.Text(count.ToString(Invariant), 12, Ui.Accent, true), 5, 5),
                Ui.Glyph("down", Ui.Accent, 13)), "收起计时器", close, height: 26);
            toggle.Background = Ui.B("#49332B");
            toggle.Padding = new Thickness(7, 0, 7, 0);
            AutomationProperties.SetAutomationId(toggle, "FooterTimer");
            AutomationProperties.SetItemStatus(toggle, $"已展开，共 {count} 项");
            var add = Ui.Btn(Ui.Glyph("plus", Ui.Accent, 18), "新建计时器", create, 26, 26);
            AutomationProperties.SetAutomationId(add, "NewTimer");
            return Ui.Row(toggle, Ui.Gap(add, 6));
        }

        internal static string Countdown(TimerItem item, long now)
        {
            long left = item.Status == "paused" ? item.Remaining : item.EndAt - now;
            long seconds = Math.Max(0, (left + 999) / 1000);
            return (seconds >= 3600 ? $"{seconds / 3600:00}:" : "") + $"{seconds / 60 % 60:00}:{seconds % 60:00}";
        }

        internal void Refresh()
        {
            long now = Store.Now;
            foreach (var (item, time, day, dial) in clocks)
            {
                if (dial == null) time.Text = Countdown(item, now);
                else
                {
                    dial.Refresh();
                    var at = DateTimeOffset.FromUnixTimeMilliseconds(item.EndAt).LocalDateTime;
                    day.Text = DayName(at);
                    time.Text = at.ToString("HH:mm", Invariant);
                }
            }
        }

        internal void Populate(IReadOnlyList<TimerItem> timers)
        {
            // Unrelated task and quota edits should leave the current row and its menu alone.
            if (clocks.Count == timers.Count && clocks.Select(c => (c.Item.Id, c.Item.Version))
                    .SequenceEqual(timers.Select(t => (t.Id, t.Version)))) return;
            Options.IsOpen = false;
            rows.Children.Clear();
            clocks.Clear();
            bool reservePause = timers.Any(t => t.Mode == "countdown");
            foreach (var item in timers) AddRow(item, reservePause);
            Refresh();
        }

        internal void ResetScroll() => scroll.ScrollToTop();

        void AddRow(TimerItem item, bool reservePause)
        {
            void Change(string operation) => run(() => store.Execute("timer " + operation, item.Id,
                operation == "delete" ? new() { ["yes"] = "true" } : new(), ifVersion: item.Version));
            void Edit() => run(() => ShowTimer(owner, store, item.TaskId, item));

            bool paused = item.Status == "paused", first = clocks.Count == 0;
            bool highlight = first && !paused;
            string color = highlight ? Ui.Accent : Ui.Muted;
            var dial = item.Mode == "alarm" ? new TimerDial(item, 18, color) : null;
            var time = Ui.Text("", 15, highlight ? Ui.Accent : paused ? Ui.Muted : "#D8DBE4", true);
            var day = Ui.Text("", 11, Ui.Muted);
            clocks.Add((item, time, day, dial));

            var info = Ui.GridOf(27, -1, 0);
            info.ColumnDefinitions[2].Width = GridLength.Auto;
            Ui.Place(info, 0, Ui.Gap(dial ?? Ui.Glyph("timer", color, 18), r: 9));
            Ui.Place(info, 1, Ui.Gap(Ui.Text(item.Title, 12.5, paused ? Ui.Muted : Ui.Ink), r: 5));
            Ui.Place(info, 2, dial == null ? time : Ui.Row(Ui.Gap(day, r: 7, t: 2), time));
            var edit = Ui.Btn(info, "编辑 " + item.Title, Edit, height: 37);
            edit.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            edit.Padding = new Thickness(5, 0, 7, 0);
            AutomationProperties.SetAutomationId(edit, "EditTimer_" + item.Id);
            var row = Ui.GridOf(-1, reservePause ? 26 : 0, 26);
            row.Height = RowHeight;
            if (!first)
            {
                var line = new Border { Background = Ui.B("#393A41"), Height = 1,
                    VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(33, 0, 4, 0) };
                Grid.SetColumnSpan(line, 3);
                row.Children.Add(line);
            }
            Ui.Place(row, 0, edit);
            if (dial == null)
            {
                var icon = new Border
                {
                    CornerRadius = new CornerRadius(12), Width = 24, Height = 24,
                    Background = Ui.B(paused ? "#3C3E47" : "#4A342C"),
                    Child = Ui.Glyph(paused ? "play" : "pause", paused ? "#C9CDD6" : "#F4B298", 13)
                };
                var toggle = Ui.Btn(icon, (paused ? "继续 " : "暂停 ") + item.Title,
                    () => Change(paused ? "resume" : "pause"), 26, 30);
                AutomationProperties.SetAutomationId(toggle, "PauseTimer_" + item.Id);
                Ui.Place(row, 1, toggle);
            }
            var more = Ui.Btn(Ui.Glyph("more", size: 16), "更多操作 · " + item.Title, null, 26, 30);
            AutomationProperties.SetAutomationId(more, "MoreTimer_" + item.Id);
            more.Click += (_, _) => OpenMenu(more, item.Id, Edit, () => Change("delete"));
            Ui.Place(row, 2, more);
            rows.Children.Add(row);
        }

        void OpenMenu(Button anchor, string id, Action edit, Action remove)
        {
            Options.IsOpen = false;
            Button Entry(string text, string icon, string key, string color, Action action)
            {
                var b = Ui.Btn(Ui.Row(Ui.Glyph(icon, color, 14), Ui.Gap(Ui.Text(text, 12, color), 9)), text, () =>
                {
                    Options.IsOpen = false;
                    action();
                }, height: 29);
                b.HorizontalContentAlignment = HorizontalAlignment.Left;
                b.Padding = new Thickness(9, 0, 0, 0);
                AutomationProperties.SetAutomationId(b, key + id);
                return b;
            }
            var change = Entry("编辑", "edit", "MenuEditTimer_", Ui.Ink, edit);
            var delete = Entry("删除", "trash", "RemoveTimer_", "#FF947F", remove);
            var menu = new Border
            {
                Background = Ui.B("#32333B"), BorderBrush = Ui.B("#4C4E58"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(4),
                Width = 98, Child = new StackPanel { Children = { change, delete } }
            };
            KeyboardNavigation.SetTabNavigation(menu, KeyboardNavigationMode.Cycle);
            menu.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { Options.IsOpen = false; anchor.Focus(); e.Handled = true; }
                else if (e.Key == Key.Down || e.Key == Key.Up)
                {
                    (change.IsKeyboardFocused ? delete : change).Focus();
                    e.Handled = true;
                }
            };
            Options.PlacementTarget = anchor;
            Options.HorizontalOffset = anchor.ActualWidth - menu.Width;
            Options.VerticalOffset = -2;
            Options.Child = menu;
            Options.IsOpen = true;
            change.Focus();
        }
    }
}
