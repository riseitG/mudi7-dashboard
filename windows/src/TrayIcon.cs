using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace MudiTray;

/// <summary>The icon in the notification area: signal bars and battery, drawn live.</summary>
public sealed class TrayIcon : IDisposable
{
    readonly Forms.NotifyIcon icon = new();
    readonly RouterStore store;
    IntPtr handle;
    string drawn = "";

    public event Action? Clicked;

    public TrayIcon(RouterStore store, Action open, Action quit)
    {
        this.store = store;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(new Forms.ToolStripMenuItem("Open MudiTray", null, (_, _) => open()) { Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add("Refresh now", null, async (_, _) => await store.RefreshNow());
        menu.Items.Add("Open Mudi admin page", null, (_, _) => App.OpenUrl(GLClient.BaseUrl(store.Settings.Host)));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => quit());
        icon.ContextMenuStrip = menu;
        icon.MouseUp += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Clicked?.Invoke(); };
        icon.BalloonTipClicked += (_, _) => open();
        Update();
        icon.Visible = true;
    }

    public void Notify(string title, string body) => icon.ShowBalloonTip(5000, title, body, Forms.ToolTipIcon.None);

    public void Update()
    {
        var tip = Tooltip(store);
        if (icon.Text != tip) icon.Text = tip;

        var size = Forms.SystemInformation.SmallIconSize.Width;
        var dark = Theme.TaskbarDark;
        var s = store.Snap;
        var key = $"{size} {dark} {store.Settings.Icon} {store.Reachable} {store.Error is null} {s.Bars} {s.Battery} {s.Charging} {s.Online}";
        if (key == drawn) return;
        drawn = key;
        using var bmp = Draw(store, size, dark);
        var h = bmp.GetHicon();
        icon.Icon = Icon.FromHandle(h);
        if (handle != IntPtr.Zero) DestroyIcon(handle);
        handle = h;
    }

    /// <summary>Windows shows no text next to tray icons, so the tooltip carries it. The limit is 127 characters.</summary>
    static string Tooltip(RouterStore store)
    {
        var s = store.Snap;
        if (store.Error is { } e) return Cut("Mudi: " + e);
        if (store.LastUpdate is null) return "MudiTray: connecting…";
        var line1 = string.Join(" · ", new[] { s.Carrier, s.NetType, s.Rsrp is { } r ? $"{(s.Cells.Count > 1 ? s.ShownBand + " " : "")}{r:0} dBm" : null }.Where(x => x != null));
        var line2 = $"↓ {Fmt.Rate(s.DownRate)}  ↑ {Fmt.Rate(s.UpRate)}";
        var line3 = s.Battery is { } b ? $"Battery {b}%{(s.Charging == true ? ", charging" : "")}" : null;
        return Cut(string.Join("\n", new[] { s.Online ? null : "No internet", line1, line2, line3 }.Where(x => !string.IsNullOrEmpty(x))));
    }

    static string Cut(string s) => s.Length <= 127 ? s : s[..126] + "…";

    public static Bitmap Draw(RouterStore store, int size, bool dark)
    {
        var s = store.Snap;
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var ink = dark ? Color.White : Color.FromArgb(25, 25, 25);
        var faint = Color.FromArgb(90, ink);
        Color red = Color.FromArgb(240, 80, 80), orange = Color.FromArgb(245, 150, 30), green = Color.FromArgb(40, 180, 70);
        float u = size / 16f;
        void Box(Color c, float x, float y, float w, float h)
        {
            using var b = new SolidBrush(c);
            g.SmoothingMode = SmoothingMode.None;   // crisp edges at 16 px
            float top = MathF.Round(y), bottom = MathF.Round(y + h);   // round the edges, so that all bars share a baseline
            g.FillRectangle(b, MathF.Round(x), top, MathF.Max(1, MathF.Round(w)), MathF.Max(1, bottom - top));
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }

        var ok = store.Reachable && store.Error is null;
        var battery = ok ? s.Battery : null;
        var batteryColor = s.Charging == true ? green : battery <= 20 ? red : battery <= 40 ? orange : ink;

        if (battery is { } pct && store.Settings.Icon == IconStyle.BatteryPercent)
        {
            using var font = new Font("Segoe UI", (pct >= 100 ? 8.5f : 11.5f) * u, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(batteryColor);
            using var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
            g.DrawString(pct.ToString(), font, brush, new RectangleF(-size, 0, size * 3, size), fmt);
            return bmp;
        }

        var strip = battery != null && store.Settings.Icon == IconStyle.SignalAndBattery;
        var baseline = strip ? 12 * u : 15 * u;
        for (var i = 0; i < 4; i++)
        {
            var h = (baseline - u) * (i + 1) / 4;
            Box(ok && i < (s.Bars ?? 0) ? ink : faint, (0.5f + i * 4) * u, baseline - h, 3 * u, h);
        }
        if (strip)
        {
            Box(faint, 0.5f * u, 13.5f * u, 15 * u, 2 * u);
            Box(batteryColor, 0.5f * u, 13.5f * u, 15 * u * battery!.Value / 100f, 2 * u);
        }
        if (!ok || !s.Online)
        {
            // Red cross: no answer from the router. Orange mark: answers, but needs attention or has no internet.
            var c = store.Reachable ? orange : red;
            using var pen = new Pen(c, 2 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (store.Reachable)
            {
                g.DrawLine(pen, 3 * u, 1.5f * u, 3 * u, 5 * u);
                g.DrawLine(pen, 3 * u, 8 * u, 3 * u, 8.1f * u);
            }
            else
            {
                g.DrawLine(pen, 1.5f * u, 1.5f * u, 6.5f * u, 6.5f * u);
                g.DrawLine(pen, 6.5f * u, 1.5f * u, 1.5f * u, 6.5f * u);
            }
        }
        return bmp;
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        if (handle != IntPtr.Zero) DestroyIcon(handle);
    }

    [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
}
