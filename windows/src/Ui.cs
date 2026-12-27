using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MudiTray;

/// <summary>Small building blocks for the flyout.</summary>
static class Ui
{
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static T Res<T>(this T e, DependencyProperty p, string key) where T : FrameworkElement
    {
        e.SetResourceReference(p, "M." + key);
        return e;
    }

    public static T Margin<T>(this T e, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement
    {
        e.Margin = new(l, t, r, b);
        return e;
    }

    public static T Tip<T>(this T e, string tip) where T : FrameworkElement
    {
        e.ToolTip = tip;
        AutomationProperties.SetName(e, tip);
        return e;
    }

    public static TextBlock Text(string? s, string color = "Text", double size = 13, bool bold = false, bool wrap = false) =>
        new TextBlock
        {
            Text = s ?? "—", FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        }.Res(TextBlock.ForegroundProperty, color);

    public static TextBlock Note(string s, string color = "Text2") => Text(s, color, 11.5, wrap: true);

    public static TextBlock Icon(string glyph, string color = "Text2", double size = 15) =>
        new TextBlock { Text = glyph, FontFamily = Icons, FontSize = size, VerticalAlignment = VerticalAlignment.Center }
            .Res(TextBlock.ForegroundProperty, color);

    public static StackPanel V(double gap, params UIElement?[] items) => Stack(Orientation.Vertical, gap, items);
    public static StackPanel H(double gap, params UIElement?[] items) => Stack(Orientation.Horizontal, gap, items);

    static StackPanel Stack(Orientation o, double gap, UIElement?[] items)
    {
        var p = new StackPanel { Orientation = o };
        foreach (var i in items)
        {
            if (i is null) continue;
            if (p.Children.Count > 0 && i is FrameworkElement f)
            {
                var m = f.Margin;
                if (o == Orientation.Vertical) m.Top += gap; else m.Left += gap;
                f.Margin = m;
            }
            p.Children.Add(i);
        }
        return p;
    }

    /// <summary>The left part takes the free width and the right part keeps its size.</summary>
    public static DockPanel Split(UIElement left, UIElement? right)
    {
        var d = new DockPanel();
        if (right != null)
        {
            if (right is FrameworkElement f) { f.Margin = new(f.Margin.Left + 8, f.Margin.Top, f.Margin.Right, f.Margin.Bottom); f.VerticalAlignment = VerticalAlignment.Center; }
            DockPanel.SetDock(right, Dock.Right);
            d.Children.Add(right);
        }
        if (left is FrameworkElement l) l.VerticalAlignment = VerticalAlignment.Center;
        d.Children.Add(left);
        return d;
    }

    public static UIElement Row(string label, string? value, string color = "Text")
    {
        value = string.IsNullOrEmpty(value) ? null : value;
        var v = Text(value, value is null ? "Text2" : color);
        if (value != null)
        {
            var copy = new MenuItem { Header = "Copy" };
            copy.Click += (_, _) => Copy(value);
            v.ContextMenu = new() { Items = { copy } };
            v.ToolTip = value.Length > 34 ? value : null;
            v.MaxWidth = 250;
        }
        return Split(Text(label, "Text2"), v);
    }

    public static Border Card(string title, string glyph, params UIElement?[] content) =>
        new Border
        {
            CornerRadius = new(8), Padding = new(12, 10, 12, 12), BorderThickness = new(1),
            Child = V(8, [H(8, Icon(glyph, size: 13), Text(title, "Text2", 12, bold: true)), .. content]),
        }.Res(Border.BackgroundProperty, "Card").Res(Border.BorderBrushProperty, "Line");

    public static Border Pill(string text, string color = "Text2")
    {
        var fill = new Border { CornerRadius = new(8), Opacity = 0.15 }.Res(Border.BackgroundProperty, color);
        var label = Text(text, color, 11, bold: true).Margin(7, 1, 7, 2);
        return new() { Child = new Grid { Children = { fill, label } }, VerticalAlignment = VerticalAlignment.Center };
    }

    public static UIElement Divider() => new Border { Height = 1 }.Res(Border.BackgroundProperty, "Line");

    public static Button Btn(string text, Action click, bool enabled = true)
    {
        var b = new Button { Content = text, IsEnabled = enabled, HorizontalAlignment = HorizontalAlignment.Left, Padding = new(10, 4, 10, 5), FontSize = 13 };
        b.Click += (_, _) => click();
        return b;
    }

    public static Button Flat(object content, Action click, string? tip = null, bool enabled = true)
    {
        var b = new Button { Content = content is string s ? Icon(s) : content, IsEnabled = enabled, Style = (Style)Application.Current.FindResource("S.Flat") };
        b.Click += (_, _) => click();
        return tip is null ? b : b.Tip(tip);
    }

    public static CheckBox Switch(string name, bool on, Action<bool> set, bool enabled = true)
    {
        var c = new CheckBox { IsChecked = on, IsEnabled = enabled, Style = (Style)Application.Current.FindResource("S.Switch") };
        AutomationProperties.SetName(c, name);
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }

    public static UIElement SwitchRow(string text, bool on, Action<bool> set, bool enabled = true) =>
        Split(Text(text, wrap: true), Switch(text, on, set, enabled));

    public static CheckBox Chip(string text, bool on, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = on, FontSize = 12, Style = (Style)Application.Current.FindResource("S.Chip") };
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }

    static int groups;

    public static Border Segments<T>(IEnumerable<(string Label, T Value)> options, T current, Action<T> pick)
    {
        var grid = new UniformGrid { Rows = 1 };
        var group = "g" + groups++;
        foreach (var (label, value) in options)
        {
            var r = new RadioButton
            {
                Content = label, GroupName = group, FontSize = 12.5, IsChecked = Equals(value, current),
                Style = (Style)Application.Current.FindResource("S.Segment"),
            };
            r.Checked += (_, _) => pick(value);
            grid.Children.Add(r);
        }
        return new Border { CornerRadius = new(7), Padding = new(2), Child = grid }.Res(Border.BackgroundProperty, "Line");
    }

    public static ComboBox Combo<T>(string name, IEnumerable<(string Label, T Value)> options, T current, Action<T> pick)
    {
        var list = options.ToList();
        var c = new ComboBox { ItemsSource = list.Select(o => o.Label).ToList(), SelectedIndex = list.FindIndex(o => Equals(o.Value, current)), FontSize = 13 };
        AutomationProperties.SetName(c, name);
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) pick(list[c.SelectedIndex].Value); };
        return c;
    }

    public static TextBox Input(string name, string value, Action<string> changed, double width = double.NaN, Action? enter = null)
    {
        var t = new TextBox { Text = value, Width = width, FontSize = 13 };
        AutomationProperties.SetName(t, name);
        t.TextChanged += (_, _) => changed(t.Text);
        if (enter != null) t.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; enter(); } };
        return t;
    }

    public static Grid Bar(double fraction, string color)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        var fill = new Border { CornerRadius = new(3) }.Res(Border.BackgroundProperty, color);
        var g = new Grid { Height = 6 };
        g.ColumnDefinitions.Add(new() { Width = new(fraction, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new() { Width = new(1 - fraction, GridUnitType.Star) });
        var track = new Border { CornerRadius = new(3) }.Res(Border.BackgroundProperty, "Track");
        Grid.SetColumnSpan(track, 2);
        g.Children.Add(track);
        g.Children.Add(fill);
        return g;
    }

    public static Grid SignalBars(int? bars, double w, double h)
    {
        var g = new Grid { Width = w, Height = h, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(g, $"Signal {bars ?? 0} of 4");
        var color = bars switch { >= 3 => "Good", 2 => "Warn", _ => "Bad" };
        for (var i = 0; i < 4; i++)
        {
            var r = new Rectangle
            {
                Width = w * 0.19, Height = h * (i + 1) / 4, RadiusX = w / 22, RadiusY = w / 22,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(i * w * 0.27, 0, 0, 0),
            }.Res(Shape.FillProperty, i < (bars ?? 0) ? color : "Track");
            g.Children.Add(r);
        }
        return g;
    }

    public static void Copy(string s)
    {
        try { Clipboard.SetDataObject(s, true); }
        catch (System.Runtime.InteropServices.ExternalException) { /* another program holds the clipboard */ }
    }
}
