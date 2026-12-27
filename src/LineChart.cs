using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MudiTray;

/// <summary>One line; X is any increasing number (seconds here).</summary>
record Series(string Name, string Color, List<(double X, double Y)> Points, bool Fill = false);

/// <summary>Small line chart with a value axis, optional time labels, and a crosshair readout.</summary>
sealed class LineChart : FrameworkElement
{
    public required List<Series> Data { get; init; }
    public bool FromZero { get; init; }
    public string Unit { get; init; } = "";
    /// <summary>A pause longer than this breaks the line.</summary>
    public double MaxGap { get; init; } = double.PositiveInfinity;
    /// <summary>Text for an X value, on the axis and in the readout. Null hides the axis labels.</summary>
    public Func<double, string>? XLabel { get; init; }

    const double Right = 40;
    double? hoverX;

    public LineChart()
    {
        MouseMove += (_, e) => { hoverX = e.GetPosition(this).X; InvalidateVisual(); };
        MouseLeave += (_, _) => { hoverX = null; InvalidateVisual(); };
    }

    Brush B(string key) => (Brush)FindResource("M." + key);

    FormattedText T(string s, string color = "Text2", double size = 10.5) => new(s, CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, B(color), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    static double NiceStep(double raw)
    {
        var p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var m = raw / p;
        return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * p;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new(RenderSize));   // makes the whole area hoverable
        var all = Data.SelectMany(s => s.Points).ToList();
        double w = ActualWidth - Right, h = ActualHeight - (XLabel is null ? 6 : 20);
        if (all.Count < 2 || w < 20 || h < 20) return;

        double x0 = all.Min(p => p.X), x1 = all.Max(p => p.X), y0 = all.Min(p => p.Y), y1 = all.Max(p => p.Y);
        if (FromZero) y0 = 0;
        if (x1 <= x0) x1 = x0 + 1;
        if (y1 - y0 < 1e-9) y1 = y0 + 1;
        var step = NiceStep((y1 - y0) / 3);
        y0 = Math.Floor(y0 / step) * step;
        y1 = Math.Ceiling(y1 / step) * step;
        double X(double v) => (v - x0) / (x1 - x0) * w;
        double Y(double v) => 5 + (y1 - v) / (y1 - y0) * (h - 5);

        var grid = new Pen(B("Line"), 1);
        for (var i = 0; y0 + i * step <= y1 + step / 2; i++)
        {
            var v = y0 + i * step;
            dc.DrawLine(grid, new(0, Y(v)), new(w, Y(v)));
            var t = T(v.ToString("0.##", CultureInfo.InvariantCulture));
            dc.DrawText(t, new(w + 6, Y(v) - t.Height / 2));
        }
        if (XLabel != null)
            for (var i = 0; i < 4; i++)
            {
                var t = T(XLabel(x0 + (x1 - x0) * i / 3));
                dc.DrawText(t, new(Math.Clamp(w * i / 3 - t.Width / 2, 0, w - t.Width), h + 4));
            }

        foreach (var s in Data)
            foreach (var run in Runs(s.Points, (x1 - x0) / w))
            {
                var pts = run.Select(p => new Point(X(p.X), Y(p.Y))).ToList();
                if (s.Fill)
                {
                    var area = new StreamGeometry();
                    using (var g = area.Open())
                    {
                        g.BeginFigure(new(pts[0].X, h), true, true);
                        g.PolyLineTo(pts, false, false);
                        g.LineTo(new(pts[^1].X, h), false, false);
                    }
                    dc.PushOpacity(0.15);
                    dc.DrawGeometry(B(s.Color), null, area);
                    dc.Pop();
                }
                var line = new StreamGeometry();
                using (var g = line.Open()) { g.BeginFigure(pts[0], false, false); g.PolyLineTo(pts.Skip(1).ToList(), true, true); }
                dc.DrawGeometry(null, new(B(s.Color), 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);
            }

        if (hoverX is { } hx && hx >= 0 && hx <= w) DrawReadout(dc, x0 + hx / w * (x1 - x0), X, Y, w, h, (x1 - x0) / w * 12);
    }

    void DrawReadout(DrawingContext dc, double at, Func<double, double> X, Func<double, double> Y, double w, double h, double reach)
    {
        var hits = Data.Where(s => s.Points.Count > 0)
            .Select(s => (s, p: s.Points.MinBy(p => Math.Abs(p.X - at)))).Where(v => Math.Abs(v.p.X - at) <= reach).ToList();
        if (hits.Count == 0) return;
        var x = X(hits.MinBy(v => Math.Abs(v.p.X - at)).p.X);
        dc.DrawLine(new(B("Text2"), 1), new(x, 5), new(x, h));
        foreach (var (s, p) in hits) dc.DrawEllipse(B(s.Color), new(B("Card"), 2), new(X(p.X), Y(p.Y)), 5, 5);

        var rows = hits.Select(v => (v.s.Color, Text: T($"{v.s.Name}  {v.p.Y.ToString("0.#", CultureInfo.InvariantCulture)} {Unit}", "Text", 11))).ToList();
        if (XLabel != null) rows.Insert(0, ("", T(XLabel(hits[0].p.X), "Text2", 11)));
        double bw = rows.Max(r => r.Text.Width) + 28, bh = rows.Sum(r => r.Text.Height) + 8;
        var bx = x + 10 + bw > ActualWidth ? Math.Max(0, x - 10 - bw) : x + 10;
        dc.DrawRoundedRectangle(B("Card"), new(B("Track"), 1), new(bx, 0, bw, bh), 4, 4);
        var y = 4.0;
        foreach (var (color, t) in rows)
        {
            if (color != "") dc.DrawEllipse(B(color), null, new(bx + 11, y + t.Height / 2), 4, 4);
            dc.DrawText(t, new(bx + 20, y));
            y += t.Height;
        }
    }

    /// <summary>Averages points that share a pixel and splits the line at gaps.</summary>
    List<List<(double X, double Y)>> Runs(List<(double X, double Y)> points, double pixel)
    {
        var runs = new List<List<(double, double)>>();
        double bucket = double.NaN, last = double.NegativeInfinity, sx = 0, sy = 0;
        var n = 0;
        void Flush() { if (n > 0) runs[^1].Add((sx / n, sy / n)); n = 0; sx = sy = 0; }
        foreach (var (x, y) in points)
        {
            if (runs.Count == 0 || x - last > MaxGap) { Flush(); runs.Add([]); bucket = double.NaN; }
            var b = Math.Floor(x / pixel);
            if (b != bucket) { Flush(); bucket = b; }
            sx += x; sy += y; n++;
            last = x;
        }
        Flush();
        return runs;
    }
}
