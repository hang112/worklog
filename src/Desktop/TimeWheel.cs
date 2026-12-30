using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

// Alarm values are seconds since local midnight, countdown values are durations.
internal sealed class TimeWheel : Grid
{
    readonly Column[] columns;
    public event Action? Changed;

    public TimeWheel(bool alarm)
    {
        Height = 136;
        ClipToBounds = true;
        OpacityMask = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Transparent, 0), new(Colors.Black, .16),
            new(Colors.Black, .84), new(Colors.Transparent, 1)
        }, new Point(.5, 0), new Point(.5, 1));
        Children.Add(new Border { Height = 34, Background = B(Hover), CornerRadius = new CornerRadius(8) });
        var strip = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        columns = new Column[alarm ? 2 : 3];
        for (int i = 0; i < columns.Length; i++)
        {
            if (alarm && i == 1)
            {
                var colon = Text(":", 23, "#C3C7D0", true);
                colon.Width = 10;
                colon.TextAlignment = TextAlignment.Center;
                colon.Margin = new Thickness(0, 0, 0, 4);
                strip.Children.Add(colon);
            }
            columns[i] = new Column(this, i, alarm);
            strip.Children.Add(columns[i]);
        }
        Children.Add(strip);
    }

    public int Value
    {
        get => columns[0].Number * 3600 + columns[1].Number * 60 + (columns.Length == 3 ? columns[2].Number : 0);
        set
        {
            int old = Value;
            value = Math.Clamp(value, 0, columns.Length == 2 ? 86399 : 359999);
            columns[0].Reset(value / 3600);
            columns[1].Reset(value / 60 % 60);
            if (columns.Length == 3) columns[2].Reset(value % 60);
            if (Value != old) Changed?.Invoke();
        }
    }

    public void Commit()
    {
        foreach (var column in columns) column.Commit();
    }

    sealed class Column : Grid
    {
        readonly TimeWheel owner;
        readonly int index, max;
        readonly bool wraps;
        readonly TextBox input;
        readonly Border frame;
        readonly TextBlock[] digits = new TextBlock[7];
        bool writing, dragging;
        int wheelDelta;
        double pointerY;
        public int Number { get; private set; }

        public Column(TimeWheel owner, int index, bool alarm)
        {
            this.owner = owner;
            this.index = index;
            max = index == 0 ? alarm ? 23 : 99 : 59;
            wraps = alarm || index != 0;
            Width = alarm ? 86 : 88;
            Focusable = true;
            KeyboardNavigation.SetIsTabStop(this, false);
            FocusVisualStyle = null;
            Cursor = Cursors.SizeNS;
            Background = Brushes.Transparent;
            string unit = "时分秒"[index].ToString();
            var margin = new Thickness(0, 0, alarm ? 0 : 20, 0);
            for (int i = 0; i < digits.Length; i++)
            {
                var digit = Text("", 26, "#F6F7FC");
                digit.HorizontalAlignment = HorizontalAlignment.Center;
                digit.Margin = margin;
                digit.IsHitTestVisible = false;
                digit.RenderTransformOrigin = new Point(.5, .5);
                digit.RenderTransform = new MatrixTransform();
                digits[i] = digit;
                Children.Add(digit);
            }
            if (!alarm)
            {
                var suffix = Text(unit, 12, "#D2D5DE");
                suffix.Margin = new Thickness(58, 3, 0, 0);
                suffix.IsHitTestVisible = false;
                Children.Add(suffix);
            }
            input = new TextBox
            {
                FontSize = 26, MaxLength = 2, Text = "00", TextAlignment = TextAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0),
                BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Brushes.White,
                CaretBrush = B(Accent), SelectionBrush = B(Accent), SelectionOpacity = .35,
                Cursor = Cursors.IBeam, AllowDrop = false, IsUndoEnabled = false
            };
            InputMethod.SetIsInputMethodEnabled(input, false);
            AutomationProperties.SetName(input, unit);
            AutomationProperties.SetAutomationId(input, index switch { 0 => "WheelHours", 1 => "WheelMinutes", _ => "WheelSeconds" });
            AutomationProperties.SetHelpText(input, $"输入 00 至 {max}，或用滚轮、拖动和方向键调整");
            frame = new Border
            {
                Width = 48, Height = 34, Margin = margin, Background = B("#48342E"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = input
            };
            Children.Add(frame);
            input.GotKeyboardFocus += (_, _) => { Stop(); input.SelectAll(); };
            input.LostKeyboardFocus += (_, _) => { if (Valid) Format(); Draw(); };
            input.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
            DataObject.AddPastingHandler(input, (_, e) =>
            {
                if (e.DataObject.GetData(DataFormats.UnicodeText) is not string text ||
                    text.Length > 2 || !text.All(char.IsAsciiDigit)) e.CancelCommand();
            });
            input.TextChanged += (_, _) =>
            {
                if (writing) return;
                if (Read(out int number)) SetNumber(number);
                Draw();
                if (!input.IsKeyboardFocused || input.Text.Length < 2) return;
                if (Valid && index + 1 < owner.columns.Length) owner.columns[index + 1].input.Focus();
                else input.SelectAll();
            };
            Draw();
        }

        bool Read(out int number) => int.TryParse(input.Text, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number <= max;
        bool Valid => input.Text.Length == 0 || Read(out _);

        public void Commit()
        {
            if (!Valid)
            {
                input.Focus();
                input.SelectAll();
                throw new ArgumentException($"请将{AutomationProperties.GetName(input)}设置在 00 至 {max} 之间。");
            }
            Format();
        }

        void Format()
        {
            writing = true;
            input.Text = Number.ToString("00", CultureInfo.InvariantCulture);
            if (input.IsKeyboardFocused) input.SelectAll();
            writing = false;
        }

        public void Reset(int number)
        {
            Number = number;
            Format();
            Stop();
        }

        void SetNumber(int number)
        {
            if (number == Number) return;
            Number = number;
            owner.Changed?.Invoke();
        }

        int Limit(int n) => wraps ? ((n % (max + 1)) + max + 1) % (max + 1) : Math.Clamp(n, 0, max);

        // The model changes immediately. Only the fractional visual offset animates.
        static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
            "Offset", typeof(double), typeof(Column), new PropertyMetadata(0d, (o, _) => ((Column)o).Draw()));
        double Offset { get => (double)GetValue(OffsetProperty); set => SetValue(OffsetProperty, value); }

        void Draw()
        {
            bool editing = input.IsKeyboardFocused || !Valid;
            frame.Opacity = editing ? 1 : 0;
            frame.BorderBrush = B(Valid ? Accent : Red);
            double position = Number + Offset;
            int center = (int)Math.Round(position);
            for (int i = 0; i < digits.Length; i++)
            {
                var digit = digits[i];
                int n = center + i - 3;
                double delta = n - position, distance = Math.Abs(delta);
                if ((!wraps && (n < 0 || n > max)) || (editing && distance < .5))
                {
                    digit.Opacity = 0;
                    continue;
                }
                digit.Text = Limit(n).ToString("00", CultureInfo.InvariantCulture);
                digit.Opacity = Math.Clamp(1 - .46 * Math.Min(distance, 1) - .23 * Math.Max(distance - 1, 0), 0, 1);
                double scale = Math.Max(.48, 1 - .22 * Math.Min(distance, 1) - .12 * Math.Max(distance - 1, 0));
                ((MatrixTransform)digit.RenderTransform).Matrix = new Matrix(scale, 0, 0, scale, 0, delta * (34 - 3.1 * distance));
            }
        }

        void Stop()
        {
            BeginAnimation(OffsetProperty, null);
            Offset = 0;
            Draw();
        }

        void Snap(double from)
        {
            if (!SystemParameters.ClientAreaAnimation || Math.Abs(from) < .01) { Stop(); return; }
            Offset = 0;
            BeginAnimation(OffsetProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(145))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
        }

        void Step(int delta)
        {
            int old = Number;
            SetNumber(Limit(old + delta));
            Format();
            if (input.IsKeyboardFocused) Stop();
            else Snap(Offset - (wraps ? delta : Number - old));
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key is Key.Up or Key.Down)
            {
                e.Handled = true;
                Step(e.Key == Key.Up ? 1 : -1);
            }
            else if (e.Key == Key.Enter && input.IsKeyboardFocused && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                Focus();
            }
            else base.OnPreviewKeyDown(e);
        }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            e.Handled = true;
            if (IsMouseCaptured) return;
            wheelDelta += e.Delta;
            int steps = wheelDelta / Mouse.MouseWheelDeltaForOneLine;
            wheelDelta %= Mouse.MouseWheelDeltaForOneLine;
            if (steps == 0) return;
            Focus();
            Step(-steps);
        }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            Focus();
            Stop();
            pointerY = e.GetPosition(this).Y;
            dragging = false;
            CaptureMouse();
        }

        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            if (!IsMouseCaptured) return;
            e.Handled = true;
            if (e.LeftButton != MouseButtonState.Pressed) { ReleaseMouseCapture(); return; }
            double y = e.GetPosition(this).Y;
            double dy = pointerY - y;
            if (!dragging && Math.Abs(dy) < SystemParameters.MinimumVerticalDragDistance) return;
            dragging = true;
            pointerY = y;
            // Moving away from the hour limit should scroll immediately, even after a long drag.
            double position = Number + Offset + dy / 30;
            if (!wraps) position = Math.Clamp(position, 0, max);
            int n = (int)Math.Round(position);
            if (Limit(n) != Number || !Valid)
            {
                SetNumber(Limit(n));
                Format();
            }
            if (Offset == position - n) Draw();
            else Offset = position - n;
        }

        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            e.Handled = true;
            ReleaseMouseCapture();
            if (dragging) return;
            double y = pointerY - ActualHeight / 2;
            if (Math.Abs(y) <= 17) { input.Focus(); input.SelectAll(); }
            else Step(Math.Sign(y) * (Math.Abs(y) < 44 ? 1 : 2));
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (e.OriginalSource == this && dragging) Snap(Offset);
        }
    }
}
