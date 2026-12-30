using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Worklog.Desktop;

static class TimeWheelChecks
{
    static IEnumerable<TextBox> Fields(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox box && box.IsVisible) yield return box;
            else foreach (var field in Fields(child)) yield return field;
        }
    }

    public static void Check(TimeWheel wheel, Action pump)
    {
        pump();
        var fields = Fields(wheel).ToArray();
        string[] ids = ["WheelHours", "WheelMinutes", "WheelSeconds"];
        if (fields.Length is not (2 or 3) || !fields.Select(AutomationProperties.GetAutomationId).SequenceEqual(ids.Take(fields.Length)))
            throw new Exception("Expected a visible hour/minute wheel with optional seconds");
        bool alarm = fields.Length == 2;
        var originalFocus = Keyboard.FocusedElement;
        int original = wheel.Value;
        void Type(string digits)
        {
            // Exercise the real WPF selection, input and focus transfer without sending system keystrokes.
            foreach (char digit in digits)
            {
                if (Keyboard.FocusedElement is not TextBox box || !fields.Contains(box))
                    throw new Exception("Typing left the wheel");
                TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, box, digit.ToString()));
                pump();
            }
        }
        void Scroll(TextBox field, int delta)
        {
            var e = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
            field.RaiseEvent(e);
            pump();
            if (!e.Handled) throw new Exception("Mouse wheel leaked to the dialog scroll viewer");
        }
        void Reject(TextBox field, string bad)
        {
            field.Focus();
            field.SelectAll();
            Type(bad);
            try { wheel.Commit(); }
            catch (ArgumentException) when (field.IsKeyboardFocused && field.SelectionLength == bad.Length) { return; }
            throw new Exception("Out-of-range wheel input must block save and select the invalid field");
        }
        try
        {
            wheel.Value = 0;
            fields[0].Focus();
            fields[0].SelectAll();
            Type(alarm ? "1742" : "025721");
            if (wheel.Value != (alarm ? 17 * 3600 + 42 * 60 : 2 * 3600 + 57 * 60 + 21) ||
                !fields[^1].IsKeyboardFocused || fields[^1].SelectionLength != 2)
                throw new Exception("Typing two digits must advance to the next wheel column and select its value");

            var arrow = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(fields[^1])!,
                Environment.TickCount, Key.Up) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            int before = wheel.Value;
            fields[^1].RaiseEvent(arrow);
            if (!arrow.Handled || wheel.Value != before + (alarm ? 60 : 1))
                throw new Exception("Arrow key should adjust only the selected wheel column");

            fields[0].Focus();
            Type("4");
            fields[1].Focus();
            if (fields[0].Text != "04") throw new Exception("Single digits must be padded on blur");
            if (alarm)
            {
                Reject(fields[0], "24");
                Type("23");
            }
            Reject(fields[1], "60");
            Type("38");
            wheel.Commit();
            if (fields[1].Text != "38") throw new Exception("Could not correct an invalid wheel value");

            wheel.Value = alarm ? 23 * 3600 + 59 * 60 : 359999;
            Scroll(fields[0], -120);
            if (wheel.Value != (alarm ? 59 * 60 : 359999))
                throw new Exception("Alarm hours should wrap at 24 and countdown hours should stop at 99");
            Scroll(fields[1], -120);
            if (wheel.Value != (alarm ? 0 : 99 * 3600 + 59))
                throw new Exception("Scrolling minutes should wrap independently");
            Scroll(fields[1], 120);
            if (fields[1].Text != "59") throw new Exception("Reverse scrolling must wrap minutes back to 59");
        }
        finally
        {
            wheel.Value = original;
            if (originalFocus is UIElement element && Window.GetWindow(element) == Window.GetWindow(wheel)) element.Focus();
            pump();
        }
    }
}
