using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace MudiTray;

/// <summary>Small building blocks for the settings window.</summary>
static class Ui
{
    static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static T Res<T>(this T e, DependencyProperty p, string key) where T : FrameworkElement
    {
        e.SetResourceReference(p, "M." + key);
        return e;
    }

    public static TextBlock Text(string s, string color = "Text", double size = 13, bool bold = false, bool wrap = false) =>
        new TextBlock
        {
            Text = s, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        }.Res(TextBlock.ForegroundProperty, color);

    public static TextBlock Note(string s) => Text(s, "Text2", 11.5, wrap: true);

    static TextBlock Icon(string glyph) =>
        new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 13, VerticalAlignment = VerticalAlignment.Center }
            .Res(TextBlock.ForegroundProperty, "Text2");

    public static StackPanel V(double gap, params UIElement[] items) => Stack(Orientation.Vertical, gap, items);
    static StackPanel H(double gap, params UIElement[] items) => Stack(Orientation.Horizontal, gap, items);

    static StackPanel Stack(Orientation o, double gap, UIElement[] items)
    {
        var p = new StackPanel { Orientation = o };
        foreach (var i in items)
        {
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
    public static DockPanel Split(FrameworkElement left, FrameworkElement right)
    {
        right.Margin = new(8, 0, 0, 0);
        left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(right, Dock.Right);
        return new() { Children = { right, left } };
    }

    public static Border Card(string title, string glyph, params UIElement[] content) =>
        new Border
        {
            CornerRadius = new(8), Padding = new(12, 10, 12, 12), BorderThickness = new(1),
            Child = V(8, [H(8, Icon(glyph), Text(title, "Text2", 12, bold: true)), .. content]),
        }.Res(Border.BackgroundProperty, "Card").Res(Border.BorderBrushProperty, "Line");

    public static Button Btn(string text, Action click)
    {
        var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left, Padding = new(10, 4, 10, 5), FontSize = 13 };
        b.Click += (_, _) => click();
        return b;
    }

    public static DockPanel SwitchRow(string text, bool on, Action<bool> set)
    {
        var c = new CheckBox { IsChecked = on, Style = (Style)Application.Current.FindResource("S.Switch") };
        AutomationProperties.SetName(c, text);
        c.Click += (_, _) => set(c.IsChecked == true);
        return Split(Text(text, wrap: true), c);
    }

    public static ComboBox Combo<T>(string name, IEnumerable<(string Label, T Value)> options, T current, Action<T> pick)
    {
        var list = options.ToList();
        var c = new ComboBox { ItemsSource = list.Select(o => o.Label).ToList(), SelectedIndex = list.FindIndex(o => Equals(o.Value, current)), FontSize = 13 };
        AutomationProperties.SetName(c, name);
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) pick(list[c.SelectedIndex].Value); };
        return c;
    }

    public static TextBox Input(string name, string value)
    {
        var t = new TextBox { Text = value, Width = 190, FontSize = 13 };
        AutomationProperties.SetName(t, name);
        return t;
    }
}
