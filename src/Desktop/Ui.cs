using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;
using Path = System.Windows.Shapes.Path;

namespace Worklog.Desktop;

internal static class Ui
{
    private static readonly Dictionary<string, Brush> Palette = new();
    public static Brush B(string hex)
    {
        if (Palette.TryGetValue(hex, out var brush)) return brush;
        var color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); color.Freeze();
        Palette[hex] = color;
        return color;
    }
    public const string Ink = "#E6E7EE", Muted = "#A3A7B3", Bg = "#1C1D21", Bar = "#212227", Accent = "#FF895E",
        Line = "#33343A", Hover = "#303239", Red = "#FF7E7D", Blue = "#81ABFF", Green = "#64C5AC", Amber = "#E6B16A";
    public static string Tone(string status) => status switch
    {
        "doing" => Blue,
        "done" => Green,
        _ => "#898D99"
    };
    public static TextBlock Text(string value, double size = 12, string color = Ink, bool bold = false) => new()
    {
        Text = value,
        Foreground = B(color),
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap
    };
    public static StackPanel Row(params FrameworkElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }
    public static T Gap<T>(T item, double l = 0, double r = 0, double t = 0, double b = 0) where T : FrameworkElement
    {
        item.Margin = new Thickness(l, t, r, b); return item;
    }
    public static Grid GridOf(params double[] widths)
    {
        var grid = new Grid();
        foreach (var w in widths) grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w)
        });
        return grid;
    }
    public static void Place(Grid grid, int col, UIElement item)
    {
        Grid.SetColumn(item, col); grid.Children.Add(item);
    }
    public static Border Pill(string caption, string fg, string background, double width = 23, int height = 16)
    {
        var text = Text(caption, 10.5, fg, true);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = B(background),
            Child = text,
            Height = height,
            Width = width,
            VerticalAlignment = VerticalAlignment.Center
        };
    }
    public static Border PriorityPill(string level)
    {
        var (f, b) = level switch
        {
            "P0" => ("#FF8983", "#4B292F"),
            "P1" => ("#FFAE73", "#483326"),
            "P2" => ("#90B7FA", "#29364C"),
            _ => ("#B1B4BC", "#34353B")
        };
        return Pill(level, f, b);
    }
    // WPF shows a focus visual on keyboard navigation only. A modal window
    // can restore keyboard focus to its opener even after a mouse click.
    public static readonly Style KeyboardFocus = BuildKeyboardFocus();
    private static Style BuildKeyboardFocus()
    {
        var ring = new FrameworkElementFactory(typeof(Border));
        ring.SetValue(Border.BorderBrushProperty, B("#FFCCB7"));
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        ring.SetValue(UIElement.IsHitTestVisibleProperty, false);
        var style = new Style(typeof(Control));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = ring }));
        return style;
    }
    private static ControlTemplate BuildButton()
    {
        var root = new FrameworkElementFactory(typeof(Border), "ButtonSurface");
        root.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        root.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        root.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        root.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = root };
        foreach (var (property, shade) in new[] {
            (UIElement.IsMouseOverProperty, Hover),
            (ButtonBase.IsPressedProperty, "#554038")
        })
        {
            var trigger = new Trigger { Property = property, Value = true };
            trigger.Setters.Add(new Setter(Border.BackgroundProperty, B(shade), "ButtonSurface"));
            if (property == ButtonBase.IsPressedProperty)
                trigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.8, "ButtonSurface"));
            template.Triggers.Add(trigger);
        }
        return template;
    }
    private static readonly ControlTemplate ButtonSkin = BuildButton();
    public static Button Btn(FrameworkElement content, string label, Action? action, double? width = null, double height = 25)
    {
        var btn = new Button
        {
            Content = content,
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            Template = ButtonSkin,
            FocusVisualStyle = KeyboardFocus,
            Height = height,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0)
        };
        if (width.HasValue) btn.Width = width.Value;
        AutomationProperties.SetName(btn, label);
        if (action != null) btn.Click += (_, e) => { e.Handled = true; action(); };
        return btn;
    }
    public static FrameworkElement Glyph(string key, string color = Muted, double size = 15)
    {
        const string circle = "M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 ";
        string shape = key switch
        {
            "search" => "M18,10.5 A7.5,7.5 0 1 1 3,10.5 A7.5,7.5 0 1 1 18,10.5 M16,16 L21,21",
            "notes" => "M5,3 L19,3 Q21,3 21,5 L21,14 14,21 5,21 Q3,21 3,19 L3,5 Q3,3 5,3 M14,21 V16 Q14,14 16,14 H21",
            "plus" => "M12,5 V19 M5,12 H19",
            "pin" => "M7,3 H17 M8,3 V9 L5,13 V15 H19 V13 L16,9 V3 M12,15 V22",
            "close" => "M5,5 L19,19 M5,19 L19,5",
            "more" => "M4,12 h0.2 M12,12 h0.2 M20,12 h0.2",
            "down" => "M6,9 L12,15 18,9",
            "download" => "M12,3 V15 M7,10 L12,15 17,10 M4,15 V20 H20 V15",
            "refresh" => "M20.3,10 A8.5,8.5 0 1 0 19,16.8 M20.3,4.5 V10 H14.8",
            "edit" => "M15,5 L19,9 M4,20 L8,19 21,6 18,3 5,16 Z",
            "trash" => "M3,6 H21 M9,6 V3 H15 V6 M19,6 L18,21 H6 L5,6 M10,10 V17 M14,10 V17",
            "timer" => "M20,14 A8,8 0 1 1 4,14 A8,8 0 1 1 20,14 M10,2 H14 M12,14 L15,11 M18,8 L20,6",
            "list" => "M8,5 H21 M8,12 H21 M8,19 H21 M3,5 h.2 M3,12 h.2 M3,19 h.2",
            "calendar" => "M5,5 H19 Q21,5 21,7 V19 Q21,21 19,21 H5 Q3,21 3,19 V7 Q3,5 5,5 M8,3 V7 M16,3 V7 M3,10 H21 M8,14 h.1 M12,14 h.1 M16,14 h.1 M8,17 h.1 M12,17 h.1",
            "tag" => "M3,3 H12 L21,12 Q22,13 21,14 L14,21 Q13,22 12,21 L3,12 Z M8,7 A1,1 0 1 1 6,7 A1,1 0 1 1 8,7",
            "link" => "M9,7 H7 A5,5 0 0 0 7,17 H9 M15,7 H17 A5,5 0 0 1 17,17 H15 M8,12 H16",
            "bell" => "M3,17 Q6,13 6,9 A6,6 0 1 1 18,9 Q18,13 21,17 Z M10,20 Q12,23 14,20",
            "left" => "M15,6 L9,12 15,18",
            "right" => "M9,6 L15,12 9,18",
            "preview" => circle + "M10,8 L16,12 10,16 Z",
            "stopPreview" => circle + "M9,9 H15 V15 H9 Z",
            "pause" => "M8,5 V19 M16,5 V19",
            "play" => "M6,4 L19,12 6,20 Z",
            "doing" => "M10,2.4 A10,10 0 1 0 21.6,14 H10 Z M14,2.4 V10 H21.6 A10,10 0 0 0 14,2.4 Z",
            "done" => circle + "M7,12 L10,15 17,8",
            "check" => "M5,12 L10,17 19,7",
            _ => circle
        };
        var path = new Path
        {
            Data = Geometry.Parse(shape),
            Stroke = B(color),
            StrokeThickness = key switch
            {
                "more" => 3.3,
                "pause" or "check" => 2.6,
                _ => 1.95
            },
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        if (key == "todo") path.StrokeDashArray = new DoubleCollection { 2.2, 1.75 };
        var canvas = new Canvas { Width = 24, Height = 24 }; canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center };
    }
    // Both official favicons are single-path vector drawings. Cache the geometry
    // from the embedded SVGs and use ChatGPT's dark-mode foreground.
    private static readonly Dictionary<string, Geometry> Marks = new();
    public static FrameworkElement ProviderIcon(string brand)
    {
        if (!Marks.TryGetValue(brand, out var shape))
        {
            using var data = typeof(Ui).Assembly.GetManifestResourceStream($"Worklog.{brand}.svg")!;
            var svg = XElement.Load(data);
            string path = svg.Element(svg.Name.Namespace + "path")!.Attribute("d")!.Value;
            shape = Geometry.Parse("F1 " + path);
            shape.Freeze();
            Marks.Add(brand, shape);
        }
        var mark = new Path
        {
            Data = shape, Stretch = Stretch.Uniform, Width = 15, Height = 15,
            Fill = brand == "Claude" ? B("#D97757") : Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(mark, brand);
        return mark;
    }

    public static FrameworkElement UsageRing(double used, string color)
    {
        const double r = 4.5, center = 5.5;
        var ring = new Grid { Width = 11, Height = 11 };
        ring.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Stroke = B(used >= 100 ? color : "#535764"),
            StrokeThickness = 2
        });
        if (used > 0 && used < 100)
        {
            double angle = used * Math.PI / 50;
            var end = new Point(center + r * Math.Sin(angle), center - r * Math.Cos(angle));
            var arc = new PathFigure { StartPoint = new Point(center, center - r), IsClosed = false };
            arc.Segments.Add(new ArcSegment(end, new Size(r, r), 0, used > 50, SweepDirection.Clockwise, true));
            ring.Children.Add(new Path { Stroke = B(color), StrokeThickness = 2, Data = new PathGeometry([arc]) });
        }
        return ring;
    }
    public static Border Mark(string key, string background, int size) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(6),
        Background = B(background),
        Child = Glyph(key, "#FFFFFF", size - 1),
        VerticalAlignment = VerticalAlignment.Center
    };
}
