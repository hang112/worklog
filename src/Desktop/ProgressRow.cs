using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Worklog.Core;
using static Worklog.Desktop.Ui;

namespace Worklog.Desktop;

// Each handwritten entry can be edited and completed independently of the task.
internal static class ProgressRow
{
    public const int Height = 20;

    public static void SetCompleted(Store store, LogEntry entry, bool completed) =>
        store.Execute("log update", entry.Id, new() { ["completed"] = completed.ToString() },
            ifVersion: entry.Version);

    // The dialog's Esc and Ctrl+Enter handlers must leave these keys to the inline field.
    internal sealed class Editor : TextBox { }

    public static Grid Create(LogEntry entry, Store store, Action<Action> run, Action toggle,
        FrameworkElement? trailing = null, bool compact = false, Action<bool>? editingChanged = null)
    {
        var row = GridOf(22, -1, 0);
        row.ColumnDefinitions[2].Width = GridLength.Auto;
        string Caption() => compact ? entry.Text.ReplaceLineEndings(" ") : entry.Text;
        var text = Text(Caption(), compact ? 11.5 : 12.5, entry.Completed ? Muted : compact ? "#BDC1CD" : Ink);
        if (entry.Completed) text.TextDecorations = TextDecorations.Strikethrough;
        if (!compact)
        {
            text.TextWrapping = TextWrapping.Wrap;
            text.LineHeight = 19;
            text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        }
        Editor? editor = null;
        var select = Btn(text, entry.Text, null, height: compact ? Height : double.NaN);
        select.Cursor = Cursors.IBeam;
        select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        select.Padding = compact ? new Thickness(0, 0, 4, 0) : new Thickness(2, 3, 4, 3);
        AutomationProperties.SetAutomationId(select, "SelectProgress_" + entry.Id);
        AutomationProperties.SetItemStatus(select, entry.Completed ? "已完成" : "未完成");
        AutomationProperties.SetHelpText(select, "点击编辑进展，回车保存，Esc 取消");
        Place(row, 1, select);

        var dot = new Border
        {
            Width = 4, Height = 4, CornerRadius = new CornerRadius(2),
            Background = B("#777E8C"), IsHitTestVisible = false
        };
        var mark = new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(4),
            Background = B(Green),
            Child = Glyph("check", "#103A30", 13)
        };
        string CheckLabel() => (entry.Completed ? "恢复进展 · " : "完成进展 · ") + entry.Text;
        var check = Btn(mark, CheckLabel(), null, 22, compact ? Height : 24);
        select.Click += (_, e) => { e.Handled = true; BeginEdit(); };
        check.Click += (_, e) =>
        {
            e.Handled = true;
            if (Finish(true)) toggle();
        };
        check.VerticalAlignment = VerticalAlignment.Top;
        dot.VerticalAlignment = VerticalAlignment.Top;
        dot.Margin = new Thickness(0, compact ? 8 : 10, 0, 0);
        AutomationProperties.SetAutomationId(check, (entry.Completed ? "RestoreProgress_" : "ToggleProgress_") + entry.Id);
        Place(row, 0, dot);
        Place(row, 0, check);
        if (trailing != null) Place(row, 2, trailing);

        void Highlight(bool hovered)
        {
            bool showCheck = hovered || (!compact && entry.Completed);
            dot.Visibility = !hovered && !entry.Completed ? Visibility.Visible : Visibility.Hidden;
            check.Visibility = showCheck ? Visibility.Visible : Visibility.Hidden;
            row.Background = hovered ? B("#303239") : Brushes.Transparent;
        }
        row.MouseEnter += (_, _) => Highlight(true);
        row.MouseLeave += (_, _) => Highlight(false);
        Highlight(row.IsMouseOver);
        return row;

        void BeginEdit()
        {
            if (editor != null) return;
            bool atPointer = select.IsMouseOver;
            var input = new Editor
            {
                Text = entry.Text, FontSize = text.FontSize, Foreground = B(Ink),
                Background = Brushes.Transparent, CaretBrush = B(Ink), SelectionBrush = B(Accent),
                BorderThickness = new Thickness(0), MaxHeight = 104,
                VerticalContentAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Padding = new Thickness(0)
            };
            AutomationProperties.SetAutomationId(input, "EditProgress_" + entry.Id);
            AutomationProperties.SetName(input, "编辑进展");
            AutomationProperties.SetHelpText(input, "回车保存，Shift+回车换行，Esc 取消");
            editor = input;
            editingChanged?.Invoke(true);
            select.Visibility = Visibility.Collapsed;
            Place(row, 1, new Border
            {
                Child = input, MinHeight = compact ? Height : 25, Background = B("#282A30"),
                BorderBrush = B(Accent), BorderThickness = new Thickness(0, 0, 0, 1)
            });
            input.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape && (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))) return;
                e.Handled = true;
                Finish(e.Key == Key.Enter);
            };
            input.LostKeyboardFocus += (_, _) => Finish(true);
            input.Focus();
            input.UpdateLayout();
            int hit = atPointer ? input.GetCharacterIndexFromPoint(Mouse.GetPosition(input), true) : -1;
            input.CaretIndex = hit < 0 ? input.Text.Length : hit;
        }

        bool Finish(bool save)
        {
            if (editor is not { } input) return true;
            bool success = true;
            // Detach first: taking the field out of the tree also moves keyboard focus.
            editor = null;
            string value = input.Text.Trim();
            if (save && value.Length > 0 && value.ReplaceLineEndings() != entry.Text.ReplaceLineEndings())
            {
                success = false;
                run(() =>
                {
                    var updated = (LogEntry)store.Execute("log update", entry.Id, new() { ["text"] = value },
                        ifVersion: entry.Version);
                    // The next click may be on this row's check, before a full list refresh.
                    entry.Text = updated.Text;
                    entry.Version = updated.Version;
                    entry.UpdatedAt = updated.UpdatedAt;
                    text.Text = Caption();
                    AutomationProperties.SetName(select, entry.Text);
                    AutomationProperties.SetName(check, CheckLabel());
                    success = true;
                });
            }
            select.Visibility = Visibility.Visible;
            if (input.IsKeyboardFocused) select.Focus();
            row.Children.Remove((Border)input.Parent);
            editingChanged?.Invoke(false);
            return success;
        }
    }
}
