using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Worklog.Core;

namespace Worklog.Desktop;

internal static partial class Editors
{
    private static SolidColorBrush Paint(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static readonly Brush PanelBg = Paint("#1C1D21"), Surface = Paint("#282A30"),
        Edge = Paint("#393B43"), Ink = Paint("#ECEEF3"), Muted = Paint("#A4A8B3"),
        Accent = Paint("#FF895E"), Active = Paint("#432F2A"), Danger = Paint("#FF8885");

    private static TextBlock Label(string text, Brush? color = null, double size = 12) => new()
    {
        Text = text,
        Foreground = color ?? Ink,
        FontSize = size,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static ControlTemplate MakeButtonTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,
            new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        foreach (var (property, opacity) in new[] { (UIElement.IsMouseOverProperty, .80), (ButtonBase.IsPressedProperty, .63) })
        {
            var trigger = new Trigger { Property = property, Value = true };
            trigger.Setters.Add(new Setter(UIElement.OpacityProperty, opacity));
            template.Triggers.Add(trigger);
        }
        return template;
    }

    private static readonly ControlTemplate ButtonTemplate = MakeButtonTemplate();

    private static Button Btn(string text, Action? action, bool primary = false, Brush? color = null)
    {
        var button = new Button
        {
            Content = text,
            MinHeight = 27,
            Padding = new Thickness(8, 3, 8, 3),
            Template = ButtonTemplate,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            FontSize = 12,
            Cursor = Cursors.Hand,
            Background = primary ? Accent : Surface,
            Foreground = color ?? (primary ? PanelBg : Ink),
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal
        };
        if (action != null) button.Click += (_, _) => action();
        return button;
    }

    // Let the first element fill the row. Give the controls on its right their natural widths.
    private static DockPanel Row(UIElement first, params FrameworkElement[] rest)
    {
        var panel = new DockPanel();
        foreach (var child in rest.Reverse())
        {
            DockPanel.SetDock(child, Dock.Right);
            child.Margin = new Thickness(6, 0, 0, 0);
            panel.Children.Add(child);
        }
        panel.Children.Add(first);
        return panel;
    }

    private sealed class Field : Border
    {
        public TextBox Box { get; }
        public string Value { get => Box.Text.Trim(); set => Box.Text = value; }
        public Field(string label, string? text = null, int height = 31, string? hint = null)
        {
            bool multi = height > 48;
            Background = Surface;
            BorderThickness = new Thickness(1);
            BorderBrush = Edge;
            CornerRadius = new CornerRadius(6);
            Height = height;
            Padding = new Thickness(7, multi ? 5 : 0, 7, multi ? 5 : 0);
            Box = new TextBox
            {
                Text = text ?? "",
                Foreground = Ink,
                CaretBrush = Ink,
                SelectionBrush = Accent,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                VerticalContentAlignment = multi ? VerticalAlignment.Top : VerticalAlignment.Center,
                TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap,
                AcceptsReturn = multi,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden
            };
            AutomationProperties.SetName(Box, label);
            Box.GotKeyboardFocus += (_, _) => BorderBrush = Accent;
            Box.LostKeyboardFocus += (_, _) => BorderBrush = Edge;
            var hintLabel = Label(hint ?? label, Muted);
            hintLabel.Margin = new Thickness(2, 0, 0, 0);
            hintLabel.IsHitTestVisible = false;
            if (multi) hintLabel.VerticalAlignment = VerticalAlignment.Top;
            void Hint() => hintLabel.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            Box.TextChanged += (_, _) => Hint();
            Hint();
            Child = new Grid { Children = { Box, hintLabel } };
        }
    }

    private sealed class Segments : UniformGrid
    {
        public string Value { get; private set; } = "";
        public Action? Changed { get; set; }

        public Segments(string initial, params (string Key, string Text)[] choices)
        {
            Rows = 1;
            Columns = choices.Length;
            foreach (var (key, text) in choices)
            {
                var b = Btn(text, () => Choose(key));
                b.Tag = key;
                b.Margin = new Thickness(1, 0, 1, 0);
                b.Padding = new Thickness(2, 2, 2, 2);
                Children.Add(b);
            }
            Choose(initial);
        }

        public void Choose(string key)
        {
            if (key == Value) return;
            Value = key;
            foreach (Button b in Children)
            {
                bool on = (string)b.Tag == key;
                b.Background = on ? Active : Surface;
                b.Foreground = on ? Accent : Muted;
                b.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            }
            Changed?.Invoke();
        }
    }

    private sealed class Dialog : Window
    {
        private readonly StackPanel body = new();
        private readonly StackPanel bottom = new();
        private readonly TextBlock error = Label("", Danger);
        private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal };
        private readonly Button commit;
        public string ActionText { set => commit.Content = value; }

        public Dialog(Window owner, string title, double width = 328)
        {
            Title = title;
            Owner = owner;
            Width = width;
            MaxHeight = Math.Min(SystemParameters.WorkArea.Height - 16, 684);
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            ShowInTaskbar = false;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Foreground = Ink;
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
            FontSize = 12.5;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var heading = Label(title, Ink, 14);
            heading.FontWeight = FontWeights.SemiBold;
            var close = Btn("×", Close);
            close.FontSize = 17;
            close.Background = Brushes.Transparent;
            close.ToolTip = "关闭 · Esc";
            AutomationProperties.SetName(close, "关闭");
            var header = Row(heading, close);
            header.Background = Brushes.Transparent;
            header.Margin = new Thickness(0, 0, 0, 3);
            header.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); };
            DockPanel.SetDock(header, Dock.Top);

            error.TextWrapping = TextWrapping.Wrap;
            error.Margin = new Thickness(0, 7, 0, 0);
            error.Visibility = Visibility.Collapsed;
            bottom.Children.Add(error);
            DockPanel.SetDock(bottom, Dock.Bottom);
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = body,
                PanningMode = PanningMode.VerticalOnly,
                Focusable = false
            };
            Content = new Border
            {
                Background = PanelBg,
                BorderBrush = Edge,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(14, 10, 14, 14),
                Child = new DockPanel { Children = { header, bottom, scroll } }
            };
            commit = Btn("保存", null, true);
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
                else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && commit.IsVisible)
                {
                    e.Handled = true;
                    commit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
            };
        }

        public void Add(FrameworkElement item, string? label = null)
        {
            if (label != null)
            {
                var caption = Label(label, Muted);
                caption.Margin = new Thickness(0, 9, 0, 0);
                body.Children.Add(caption);
            }
            item.Margin = new Thickness(0, label == null ? 9 : 4, 0, 0);
            body.Children.Add(item);
        }

        public void Run(Action action)
        {
            error.Visibility = Visibility.Collapsed;
            try { action(); }
            catch (Exception ex) when (ex is WorklogException or ArgumentException or IOException or UnauthorizedAccessException or System.Data.Common.DbException)
            {
                error.Text = ex.Message;
                error.Visibility = Visibility.Visible;
            }
        }

        public void Extra(string text, Action action, Brush? color = null)
        {
            var button = Btn(text, () => Run(action), false, color);
            button.Margin = new Thickness(0, 0, 5, 0);
            actions.Children.Add(button);
        }

        public void Remove(Action remove, string prompt)
        {
            Extra("删除", () =>
            {
                var confirm = new Dialog(this, "确认删除", 286);
                var message = Label(prompt);
                message.TextWrapping = TextWrapping.Wrap;
                confirm.Add(message);
                if (confirm.ShowEditor(null, "删除", () => { }))
                {
                    remove();
                    Close();
                }
            }, Danger);
        }

        public bool ShowEditor(Control? initial, string action, Action save)
        {
            commit.Content = action;
            commit.IsDefault = true;
            commit.ToolTip = "Ctrl + Enter";
            commit.Click += (_, _) => Run(() => { save(); DialogResult = true; });
            var cancel = Btn("取消", Close);
            var footer = Row(actions, cancel, commit);
            footer.Margin = new Thickness(0, 14, 0, 0);
            bottom.Children.Add(footer);
            if (initial != null) Loaded += (_, _) => initial.Focus();
            return ShowDialog() == true;
        }
    }
}
