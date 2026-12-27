using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static MudiTray.Ui;

namespace MudiTray;

public sealed partial class MainWindow
{
    static double Secs(DateTime t) => (t - DateTime.UnixEpoch).TotalSeconds;
    static DateTime Local(double secs) => DateTime.UnixEpoch.AddSeconds(secs).ToLocalTime();

    static UIElement Dot(string color, string text) => H(6,
        new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center }.Res(System.Windows.Shapes.Shape.FillProperty, color),
        Text(text, size: 12.5));

    // ================ Overview ================

    bool showDetails;
    string? qrFor;
    readonly HashSet<string> busy = [];

    UIElement OverviewTab()
    {
        var s = store.Snap;
        var cards = V(10, store.Shows(Section.CellularCard) ? CellularCard(s) : null,
            store.Shows(Section.Throughput) ? ThroughputCard(s) : null,
            store.Shows(Section.Battery) && s.Battery != null ? BatteryCard(s) : null,
            store.Shows(Section.Wifi) ? WifiCard(s) : null,
            store.Shows(Section.NetworkCard) ? NetworkCard(s) : null,
            store.Shows(Section.SystemCard) ? SystemCard(s) : null);
        if (cards.Children.Count == 0) cards.Children.Add(Note("Everything is hidden. Choose what to show under Settings."));
        return cards;
    }

    UIElement CellularCard(Snapshot s)
    {
        var pills = new WrapPanel();
        void Add(string? t, string c) { if (t != null) pills.Children.Add(Pill(t, c).Margin(0, 3, 5)); }
        Add(s.NetType, "Accent");
        Add(s.Band, "Text2");
        Add(s.CaCount > 1 ? $"{s.CaCount}CA" : null, "Text2");
        Add(s.Bandwidth, "Text2");
        Add(s.CellConnected == false ? "Down" : null, "Bad");
        var top = new DockPanel { Children = { SignalBars(s.Bars, 42, 32).Margin(0, 0, 14), V(0, Text(s.Carrier ?? "No carrier", size: 16, bold: true), pills) } };

        static int? Grade(double? v, double good, double fair, double poor) => v is null ? null : v >= good ? 3 : v >= fair ? 2 : v >= poor ? 1 : 0;
        static UIElement Metric(string name, double? v, string unit, int? grade)
        {
            var (word, color) = grade switch { 3 => ("Excellent", "Good"), 2 => ("Good", "Good"), 1 => ("Fair", "Warn"), 0 => ("Poor", "Bad"), _ => ("", "Text2") };
            var stack = V(1, Text(name, "Text2", 11), Text(v is null ? "—" : $"{Fmt.Num(v)} {unit}", size: 13, bold: true), Text(word, color, 11));
            foreach (FrameworkElement c in stack.Children) c.HorizontalAlignment = HorizontalAlignment.Center;
            return new Border { CornerRadius = new(6), Padding = new(2, 6, 2, 6), Margin = new(2, 0, 2, 0), Child = stack }.Res(Border.BackgroundProperty, "Inset");
        }
        var metrics = new System.Windows.Controls.Primitives.UniformGrid
        {
            Rows = 1, Margin = new(-2, 0, -2, 0),
            Children =
            {
                Metric("RSRP", s.Rsrp, "dBm", Grade(s.Rsrp, -80, -90, -100)), Metric("RSRQ", s.Rsrq, "dB", Grade(s.Rsrq, -10, -15, -20)),
                Metric("SINR", s.Sinr, "dB", Grade(s.Sinr, 20, 13, 0)), Metric("RSSI", s.Rssi, "dBm", Grade(s.Rssi, -65, -75, -85)),
            },
        };

        var showing = s.Cells.Count > 1 ? Split(Text("Signal of " + s.ShownBand, bold: true),
            store.Settings.Band is { } wanted && wanted != s.ShownBand ? Text(wanted + " not connected right now", "Warn", 11.5) : null) : null;

        var expander = Flat(H(6, Icon(showDetails ? "\uE70D" : "\uE76C", size: 10), Text("SIM and modem details", "Text2", 12)),
            () => { showDetails = !showDetails; Rebuild(); }).Margin(-6);
        expander.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(expander, "SIM and modem details");
        return Card("Cellular", "\uEC3B", top, showing, metrics, s.Cells.Count > 1 ? CellList(s) : null, s.Sims.Count > 1 ? SimList(s) : null, expander, !showDetails ? null : V(4,
            Row("SIM", string.Join(" · ", new[] { s.ActiveSlot is { } a ? $"Slot {a}" : null, s.SimState }.Where(x => x != null))),
            Row("APN", s.Apn), Row("WAN IP", s.CellIP), Row("Cell ID", s.CellID),
            Row("PCI / TAC", string.Join(" / ", new[] { s.Pci, s.Tac }.Where(x => x != null))),
            Row("Modem", s.ModemModel), Row("ICCID", Fmt.Mask(s.Iccid)), Row("IMEI", Fmt.Mask(s.Imei))));
    }

    /// <summary>All radio connections; a click chooses the one shown large.</summary>
    UIElement CellList(Snapshot s)
    {
        static Grid Columns(UIElement first, params UIElement[] values)
        {
            var g = new Grid { Children = { first } };
            g.ColumnDefinitions.Add(new());
            foreach (var v in values)
            {
                g.ColumnDefinitions.Add(new() { Width = new(52) });
                Grid.SetColumn(v, g.ColumnDefinitions.Count - 1);
                ((FrameworkElement)v).HorizontalAlignment = HorizontalAlignment.Right;
                g.Children.Add(v);
            }
            return g;
        }
        var list = V(2, Columns(Text("All connections", "Text2", 11.5), Text("RSRP", "Text2", 11), Text("RSRQ", "Text2", 11), Text("SINR", "Text2", 11)).Margin(8, 0, 8));
        foreach (var c in s.Cells)
        {
            var on = c.Band == s.ShownBand;
            var name = H(8, SignalBars(c.Bars, 18, 12), Text(c.Band, bold: true), Text(string.Join(" · ", new[] { c.Width, c.Main ? "main" : null }.Where(x => x != null)), "Text2", 11.5));
            var row = Flat(Columns(name, Text(Fmt.Num(c.Rsrp), bold: on), Text(Fmt.Num(c.Rsrq), bold: on), Text(Fmt.Num(c.Sinr), bold: on)), () => store.ShowBand(c.Main ? null : c.Band));
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            row.Padding = new(7, 4, 7, 4);
            AutomationProperties.SetName(row, $"Show signal of {c.Band}{(on ? ", selected" : "")}");
            list.Children.Add(new Border { CornerRadius = new(5), Child = row, Margin = new(0, 2, 0, 0) }.Res(Border.BackgroundProperty, on ? "Inset" : "Card"));
        }
        list.Children.Add(Note(store.Shows(Section.Cellular)
            ? "Click a connection to show it above, in the taskbar icon, the signal finder and the history."
            : "Click a connection to show it above and in the taskbar icon.").Margin(8, 4, 8));
        return list;
    }

    UIElement SimList(Snapshot s)
    {
        var rows = V(6);
        foreach (var sim in s.Sims)
        {
            var wait = store.SwitchCooldownLeft;
            var button = sim.Active ? null : Btn("Switch", async () =>
            {
                if (await Ask($"Switch data to SIM {sim.Slot} ({sim.Carrier})?",
                    "Internet on the Mudi drops for about 30 seconds while the modem re-registers. Everyone connected is affected." +
                    (s.AutoFailover == true ? " Auto-failover stays on, with this SIM set as preferred." : ""), $"Switch to SIM {sim.Slot}"))
                    Do(() => store.SwitchSim(sim.Slot));
            }, store.SwitchingTo is null && wait == 0);
            if (button != null && wait > 0) { button.ToolTip = "Wait a minute between switches"; ToolTipService.SetShowOnDisabled(button, true); }
            rows.Children.Add(Split(
                H(8, Text($"SIM {sim.Slot}", "Text2"), Text(sim.Carrier), sim.Esim ? Pill("eSIM") : null, sim.Active ? Pill("Active", "Good") : null),
                H(8, Text(sim.Tech ?? "", "Text2", 12), SignalBars(sim.Strength, 18, 12), button)).Margin(0, rows.Children.Count > 0 ? 6 : 0));
        }
        if (store.SwitchMessage is { } m) rows.Children.Add(Note(m.Text, m.Failed ? "Bad" : "Text2").Margin(0, 6));
        return rows;
    }

    UIElement ThroughputCard(Snapshot s) => Card("Throughput", "\uE8CB",
        Split(Dot("Series1", "Down " + Fmt.Rate(s.DownRate)), Dot("Series2", "Up " + Fmt.Rate(s.UpRate))),
        store.History.Count < 2 ? Note("Collecting…") : new LineChart
        {
            Height = 78, FromZero = true, Unit = "Mbps",
            Data =
            [
                new("Down", "Series1", store.History.Select(p => (Secs(p.T), p.Down * 8 / 1e6)).ToList(), Fill: true),
                new("Up", "Series2", store.History.Select(p => (Secs(p.T), p.Up * 8 / 1e6)).ToList()),
            ],
        }, store.History.Count < 2 ? null : Note("Mbps, all devices together"));

    UIElement BatteryCard(Snapshot s)
    {
        var b = s.Battery!.Value;
        var left = store.BatteryTrend.MinutesRemaining();
        return Card("Battery", "\uE83F",
            Bar(b / 100.0, b <= 20 ? "Bad" : b <= 40 ? "Warn" : "Good"),
            Row("Level", $"{b}%"),
            s.Charging is { } c ? Row("State", c ? "Charging" : "On battery") : null,
            s.Charging is { } c2 ? Row(c2 ? "Full in" : "Time left", left is { } m ? Fmt.Duration(m * 60) : c2 && b >= 100 ? "Full" : "Estimating…") : null,
            s.BatteryTemp is { } t ? Row("Temperature", $"{t:0} °C") : null);
    }

    /// <summary>A switch that writes to the router; disabled until the write is done.</summary>
    CheckBox RemoteSwitch(string key, string name, bool on, Func<bool, Task> set) => Switch(name, on, v => Do(async () =>
    {
        busy.Add(key);
        dirty = true;
        try { await set(v); }
        finally { busy.Remove(key); dirty = true; }
    }), !busy.Contains(key));

    UIElement WifiCard(Snapshot s)
    {
        var list = V(8);
        void Add(UIElement e) { ((FrameworkElement)e).Margin(0, list.Children.Count > 0 ? 7 : 0); list.Children.Add(e); }
        foreach (var w in s.Wifi)
        {
            var qr = w.Enabled && w.Key.Length > 0
                ? Flat("\uED14", () => { qrFor = qrFor == w.Name ? null : w.Name; Rebuild(); }, $"Show join QR code for {w.Ssid} ({w.Band})") : null;
            Add(Split(H(10, Icon("\uE701", w.Enabled ? "Accent" : "Text2"), V(0, Text(w.Ssid), Text(w.Band + (w.Guest ? " · Guest" : ""), "Text2", 11.5))),
                H(4, qr, RemoteSwitch("wifi:" + w.Name, $"{w.Ssid} {w.Band}", w.Enabled, v => ToggleWifi(w, v)))));
            if (qrFor == w.Name && qr != null)
            {
                var hint = Note($"Scan with a phone camera to join {w.Ssid}");
                hint.HorizontalAlignment = HorizontalAlignment.Center;
                Add(V(4, QrImage(w), hint));
            }
        }
        if (list.Children.Count > 0 && (s.AdGuard ?? s.Tailscale) != null) Add(Divider());
        void Service(string key, string name, bool on, Func<bool, Task> set) =>
            Add(Split(H(10, Icon("\uEA18", on ? "Accent" : "Text2"), Text(name)), RemoteSwitch(key, name, on, set)));
        if (s.AdGuard is { } a) Service("adguard", "AdGuard Home", a, store.SetAdGuard);
        if (s.Tailscale is { } t) Service("tailscale", "Tailscale", t, store.SetTailscale);
        foreach (var tunnel in s.Tunnels) Service("vpn:" + tunnel.Id, tunnel.Name, tunnel.Enabled, v => store.SetTunnel(tunnel, v));
        if (list.Children.Count == 0) Add(Note("No Wi-Fi data yet."));
        return Card("Wi-Fi and services", "\uE701", list);
    }

    async Task ToggleWifi(WifiIface w, bool on)
    {
        // The PC running this app may itself be connected through the network being switched off.
        if (!on && !await Ask($"Turn off {w.Ssid} ({w.Band})?",
            "Every device on this network is disconnected. If this PC uses it too, you need another way to reach the Mudi to turn it back on.", "Turn off")) return;
        await store.SetWifi(w, on);
    }

    static UIElement QrImage(WifiIface w)
    {
        static string Esc(string v) => Regex.Replace(v, """([\\;,:"])""", "\\$1");
        var payload = $"WIFI:T:{(w.Encryption == "none" ? "nopass" : "WPA")};S:{Esc(w.Ssid)};P:{Esc(w.Key)};;";
        using var data = new QRCoder.QRCodeGenerator().CreateQrCode(payload, QRCoder.QRCodeGenerator.ECCLevel.M, forceUtf8: true);
        var modules = data.ModuleMatrix;   // includes the quiet zone
        var g = new StreamGeometry();
        using (var c = g.Open())
            for (var y = 0; y < modules.Count; y++)
                for (var x = 0; x < modules.Count; x++)
                    if (modules[y][x])
                    {
                        c.BeginFigure(new(x, y), true, true);
                        c.PolyLineTo([new(x + 1, y), new(x + 1, y + 1), new(x, y + 1)], false, false);
                    }
        var size = modules.Count * 4;
        var shape = new System.Windows.Shapes.Path { Data = g, Fill = Brushes.Black, LayoutTransform = new ScaleTransform(4, 4) };
        RenderOptions.SetEdgeMode(shape, EdgeMode.Aliased);
        return new Border { Background = Brushes.White, Width = size, Height = size, Child = shape, HorizontalAlignment = HorizontalAlignment.Center };
    }

    static UIElement NetworkCard(Snapshot s)
    {
        var links = new WrapPanel();
        foreach (var u in s.Uplinks) links.Children.Add(Pill(u.Pretty, u.Online ? "Good" : "Text2").Margin(0, 0, 5, 3));
        var online = s.Clients.Where(c => c.Online).ToList();
        return Card("Network", "\uE774", [links, Row("Devices", $"{online.Count} online · {online.Count(c => c.IsWireless)} wireless"),
            .. s.ActiveVpn.Select(v => Row(v, "Connected", "Good"))]);
    }

    static UIElement SystemCard(Snapshot s) => Card("System", "\uE950",
        Row("CPU temperature", s.CpuTemp is { } t ? $"{t:0} °C" : null, s.CpuTemp > 80 ? "Bad" : s.CpuTemp > 65 ? "Warn" : "Text"),
        Row("Load (1/5/15 min)", string.Join(" / ", s.Load.Select(l => l.ToString("0.00")))),
        Row("Memory used", s.MemUsedPct is { } m ? $"{m:0}%" : null),
        Row("Firmware", s.Firmware), Row("Uptime", s.Uptime is { } u ? Fmt.Duration(u) : null));

    // ================ Cellular ================

    string metric = "RSRP";
    int hours = 6;
    (DataUsage Usage, bool On, string Gb, int Day)? cap;
    BandConfig? bandDraft;

    UIElement CellularTab()
    {
        var s = store.Snap;
        UIElement? If(Section section, Func<UIElement?> card) => store.Shows(section) ? card() : null;
        var cards = V(10,
            If(Section.Connection, () => ConnectionCard(s)),
            If(Section.Finder, () => FinderCard(s)),
            If(Section.History, HistoryCard),
            If(Section.Usage, () => UsageCard(s)),
            If(Section.SpeedTest, SpeedCard),
            If(Section.Failover, () => FailoverCard(s)),
            If(Section.BandLock, () => BandCard(s)));
        if (cards.Children.Count == 0) cards.Children.Add(Note("Everything is hidden. Choose what to show under Settings."));
        return cards;
    }

    /// <summary>Chooses the connection for the signal finder and the history; the same choice as on the Overview tab.</summary>
    UIElement? ConnectionCard(Snapshot s)
    {
        var main = s.Cells.FirstOrDefault()?.Band;
        var cutoff = DateTime.UtcNow.AddHours(-hours);
        // Connections come and go, so those in the visible history can be chosen too.
        var logged = store.Log.Points.Where(p => p.T > cutoff && p.Cells != "").Select(p => p.Cells).Distinct()
            .SelectMany(c => c.Split('|')).Select(c => c.Split(':')[0]);
        var others = s.Cells.Skip(1).Select(c => c.Band).Concat(logged).Append(store.Settings.Band ?? "")
            .Where(b => b != "" && (b != main || b == store.Settings.Band)).Distinct().ToList();
        if (others.Count == 0) return null;

        List<(string, string)> options = [(main is null ? "Main" : $"Main ({main})", ""), .. others.Select(b => (b, b))];
        var current = store.Settings.Band ?? "";
        void Pick(string b) => store.ShowBand(b == "" ? null : b);
        var missing = store.Settings.Band is { } wanted && s.Cells.All(c => c.Band != wanted);
        return Card("Connection", "\uEC05",
            options.Count <= 5 ? Segments(options, current, Pick) : Combo("Connection", options, current, Pick),
            Note(missing ? $"{store.Settings.Band} is not connected right now." : "Used for the signal finder and the signal history.", missing ? "Warn" : "Text2"));
    }

    UIElement FinderCard(Snapshot s)
    {
        if (!store.FinderActive)
            return Card("Signal finder", "\uE81D",
                Note("Live reading once a second, with a tone that rises as the signal improves. Use it to find the best spot for the Mudi."),
                Btn("Start signal finder", () => store.SetFinder(true), store.Reachable && store.HasPassword));
        return Card("Signal finder", "\uE81D",
            Split(H(8, Text(Fmt.Num(s.Rsrp), size: 40, bold: true), Text("dBm RSRP" + (s.Cells.Count > 1 ? " · " + s.ShownBand : ""), "Text2")),
                V(0, Text($"SINR {Fmt.Num(s.Sinr)} dB"), Text(s.Band ?? "", "Text2", 11.5))),
            store.FinderSamples.Count < 2 ? null : new LineChart
            {
                Height = 66, Unit = "dBm", Data = [new("RSRP", "Series1", store.FinderSamples.Select((v, i) => ((double)i, v)).ToList())],
            },
            SwitchRow("Tone", store.FinderToneOn, store.SetFinderTone),
            Note("Move the Mudi slowly. A higher pitch means a better signal. It keeps running while this window is closed."),
            Btn("Stop", () => store.SetFinder(false)));
    }

    UIElement HistoryCard()
    {
        var cutoff = DateTime.UtcNow.AddHours(-hours);
        var points = store.Log.Points.Where(p => p.T > cutoff).ToList();
        var pickers = Split(
            Segments([("RSRP", "RSRP"), ("SINR", "SINR"), ("Speed", "Speed")], metric, m => { metric = m; Rebuild(); }),
            Combo("Time range", [("1 hour", 1), ("6 hours", 6), ("24 hours", 24), ("7 days", 168)], hours, h => { hours = h; dirty = true; }));
        if (points.Count < 2) return Card("Signal history", "\uE81C", pickers, Note("Collecting… one point every 30 seconds while MudiTray runs."));

        var band = store.Settings.Band;
        List<Series> data = metric == "Speed"
            ? [new("Down", "Series1", points.Select(p => (Secs(p.T), p.Down * 8 / 1e6)).ToList(), Fill: true)]
            : points.GroupBy(p => p.Slot).OrderBy(g => g.Key).Select(g => new Series($"SIM {g.Key}", g.Key == 2 ? "Series2" : "Series1",
                g.Select(p => (p.T, V: metric == "SINR" ? p.Signal(band).Sinr : p.Signal(band).Rsrp)).Where(p => p.V != null).Select(p => (Secs(p.T), p.V!.Value)).ToList())).ToList();
        if (data.Sum(d => d.Points.Count) < 2)
            return Card("Signal history", "\uE81C", pickers, Note($"No {metric} history for {band ?? "the main connection"} in this period yet. It fills up while MudiTray runs."));
        var unit = metric switch { "Speed" => "Mbps", "SINR" => "dB", _ => "dBm" };
        var switches = points.Zip(points.Skip(1)).Count(p => p.First.Slot != p.Second.Slot);
        var rsrp = points.Select(p => p.Signal(band).Rsrp).OfType<double>().ToList();
        var legend = H(14, [.. data.Select(d => Dot(d.Color, d.Name)), Text(metric == "Speed" ? unit : $"{unit} · {band ?? "main connection"}", "Text2", 11.5)]);
        return Card("Signal history", "\uE81C", pickers, legend,
            new LineChart
            {
                Height = 130, Data = data, FromZero = metric == "Speed", Unit = unit, MaxGap = 300,
                XLabel = x => Local(x).ToString(hours > 24 ? "d MMM HH:mm" : "HH:mm"),
            },
            Split(Note(rsrp.Count > 0 ? $"RSRP average {rsrp.Average():0} · worst {rsrp.Min():0} dBm" : ""),
                switches > 0 ? Text($"{switches} SIM switch{(switches == 1 ? "" : "es")}", "Text2", 11.5) : null));
    }

    UIElement UsageCard(Snapshot s)
    {
        var list = V(10);
        void Add(UIElement e) { ((FrameworkElement)e).Margin(0, list.Children.Count > 0 ? 8 : 0); list.Children.Add(e); }
        if (s.Usage.Count == 0) Add(Note("No usage data yet."));
        foreach (var u in s.Usage)
        {
            var carrier = s.Sims.FirstOrDefault(x => x.Slot == u.Slot)?.Carrier;
            var limit = u.CapEnabled && u.CapBytes is { } c ? " of " + Fmt.Bytes(c) : "";
            Add(Split(H(8, Text($"SIM {u.Slot}", "Text2"), carrier is null ? null : Text(carrier), u.Type == 1 ? Pill("eSIM") : null),
                H(4, Text(Fmt.Bytes(u.Total) + limit), Flat("\uE70F", () =>
                {
                    cap = (u, true, ((u.CapBytes ?? 50.0 * 1073741824) / 1073741824).ToString("0.##"), Math.Clamp(u.ResetDay ?? 1, 1, 28));
                    Rebuild();
                }, $"Set a monthly cap for SIM {u.Slot}"))));
            if (u.Fraction is { } f)
                Add(V(4, Bar(f, f >= 1 ? "Bad" : f >= 0.8 ? "Warn" : "Good"), Note($"{f * 100:0}% used. Resets on day {u.ResetDay ?? 1} of each month.")));
        }
        if (cap is { } e)
        {
            Add(Divider());
            Add(SwitchRow($"Monthly cap on SIM {e.Usage.Slot}", e.On, v => { cap = cap!.Value with { On = v }; Rebuild(); }));
            if (e.On)
            {
                Add(Split(Text("Cap in GB"), Input("Cap in GB", e.Gb, v => cap = cap!.Value with { Gb = v }, 90, SaveCap)));
                Add(Split(Text("Resets on day"), Combo("Resets on day", Enumerable.Range(1, 28).Select(d => (d.ToString(), d)), e.Day, d => cap = cap!.Value with { Day = d })));
            }
            Add(Note("The Mudi enforces this cap itself. MudiTray also notifies you at 80% and 100%."));
            Add(H(8, Btn("Save", SaveCap), Btn("Cancel", () => { cap = null; Rebuild(); })));
        }
        return Card("Data usage", "\uE9D2", list);
    }

    void SaveCap()
    {
        if (cap is not { } e) return;
        var ok = double.TryParse(e.Gb.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var gb) && gb is >= 0.01 and <= 100_000;
        if (e.On && !ok) { store.Say("Enter the cap as a number of GB, for example 50.", true); return; }
        cap = null;
        Rebuild();
        Do(() => store.SetDataCap(e.Usage, e.On, gb, e.Day));
    }

    UIElement SpeedCard()
    {
        var results = store.Settings.SpeedResults;
        static string Rates(SpeedResult r) => $"↓ {Fmt.Bps(r.Down)}   ↑ {Fmt.Bps(r.Up)}   {r.Ping:0} ms";
        return Card("Speed test", "\uEC4A", [
            store.SpeedStatus is { } st ? Note(st) : Btn("Run speed test", async () =>
            {
                if (await Ask("Run a speed test?", "Uses about 33 MB of data. It runs from this PC against Cloudflare's public speed test, so it measures the Mudi only while this PC is connected through it.", "Run test"))
                    Do(store.RunSpeedTest);
            }),
            results.Count > 0 ? Text(Rates(results[0]), size: 14, bold: true) : null,
            .. results.Skip(1).Take(4).Select(r => Split(Text($"{r.Date.ToLocalTime():d MMM HH:mm}  {r.Carrier}", "Text2", 11.5), Text(Rates(r), size: 11.5)))]);
    }

    UIElement FailoverCard(Snapshot s) => Card("SIM failover", "\uE8AB",
        Split(Text("Switch SIM when the active one loses internet", wrap: true),
            s.AutoFailover is { } on ? RemoteSwitch("failover", "Auto-failover", on, store.SetAutoFailover) : Text("Not available", "Text2", 11.5)),
        Note($"Preferred SIM: {(s.SelectedSlot is { } p ? $"SIM {p}" : "—")}. Change it with Switch on the Overview tab. You get a notification when the Mudi fails over on its own."));

    UIElement BandCard(Snapshot s)
    {
        var title = $"Band lock · SIM {s.ActiveSlot ?? 1}";
        const string glyph = "\uE72E";
        if (s.BandLock is not { } current) return Card(title, glyph, Note("Band settings not available yet."));

        static string Join(string label, string prefix, int[] b) => b.Length == 0 ? "" : $"{label} {string.Join(", ", b.Select(x => prefix + x))}";
        var mode = current.Mode switch { "NR5G" => "5G only", "LTE" => "4G only", _ => "Auto" };
        var summary = current.Enabled
            ? "Locked: " + string.Join(" · ", new[] { Join("LTE", "B", current.Lte), Join("SA", "n", current.Sa), Join("NSA", "n", current.Nsa) }.Where(x => x != ""))
            : $"All bands · {mode}";
        var top = Split(Text(summary, wrap: true), Btn(bandDraft is null ? "Edit" : "Close", () => { bandDraft = bandDraft is null ? current : null; Rebuild(); }));
        if (bandDraft is not { } d) return Card(title, glyph, top);

        void Edit(BandConfig x) { bandDraft = x; Rebuild(); }
        int[] All(string k) => s.SupportedBands.GetValueOrDefault(k, []);
        UIElement Group(string name, string prefix, int[] all, int[] on, Func<int[], BandConfig> with)
        {
            var wrap = new WrapPanel();
            foreach (var b in all) wrap.Children.Add(Chip(prefix + b, on.Contains(b), v => Edit(with(v ? [.. on.Append(b).Order()] : on.Where(x => x != b).ToArray()))));
            var allOn = on.Length == all.Length;
            return V(2, Split(Text(name, "Text2", 12, bold: true), Flat(Text(allOn ? "None" : "All", "Accent", 12), () => Edit(with(allOn ? [] : all)))), wrap);
        }
        var problem = d.Problem();
        return Card(title, glyph, top,
            Segments([("Auto", "AUTO"), ("5G", "NR5G"), ("4G", "LTE")], d.Mode, m => Edit(d with { Mode = m })),
            SwitchRow("Lock to selected bands", d.Enabled, v => Edit(v && d.Lte.Length + d.Nsa.Length + d.Sa.Length == 0
                ? d with { Enabled = true, Lte = All("LTE"), Nsa = All("NR-NSA"), Sa = All("NR-SA") } : d with { Enabled = v })),
            d.Enabled ? Group("LTE", "B", All("LTE"), d.Lte, b => d with { Lte = b }) : null,
            d.Enabled && d.Mode != "LTE" ? Group("5G NSA", "n", All("NR-NSA"), d.Nsa, b => d with { Nsa = b }) : null,
            d.Enabled && d.Mode != "LTE" ? Group("5G SA", "n", All("NR-SA"), d.Sa, b => d with { Sa = b }) : null,
            problem is null ? null : Note(problem, "Warn"),
            H(8, Btn("Apply…", async () =>
            {
                if (!await Ask($"Apply band settings to SIM {s.ActiveSlot ?? 1}?",
                    "The modem re-registers, so internet drops briefly. If the locked bands aren't available where you are, the Mudi won't connect until you set it back to Auto.", "Apply")) return;
                bandDraft = null;
                Rebuild();
                Do(() => store.ApplyBands(d));
            }, problem is null && !d.Same(current)), Btn("Revert", () => Edit(current), !d.Same(current))));
    }

    // ================ Devices ================

    StackPanel? devicesRoot, deviceList;
    TextBox? deviceSearch;
    string query = "", openDevice = "", newName = "";
    string? renaming;
    bool showOffline, sortByTotal;

    UIElement DevicesTab()
    {
        deviceSearch = Input("Search devices", query, q => { query = q; FillDevices(); });
        deviceSearch.ToolTip = "Search by name, IP or MAC address";
        deviceList = new();
        devicesRoot = V(10, Split(new DockPanel { Children = { Icon("\uE721").Margin(0, 0, 8), deviceSearch } },
                Segments([("Live", false), ("Total", true)], sortByTotal, v => { sortByTotal = v; FillDevices(); }).Tip("Sort by live speed or total data")),
            SwitchRow("Show offline devices", showOffline, v => { showOffline = v; FillDevices(); }), deviceList);
        FillDevices();
        return devicesRoot;
    }

    void FillDevices()
    {
        if (deviceList is null) return;
        var all = store.Snap.Clients;
        var list = all.Where(c => (showOffline || c.Online) && (query == "" || $"{c.Name} {c.Ip} {c.Mac}".Contains(query, StringComparison.OrdinalIgnoreCase)));
        if (sortByTotal) list = list.OrderByDescending(c => c.TotalRx + c.TotalTx);
        var focus = deviceList.IsKeyboardFocusWithin ? Focusables(deviceList).ToList().FindIndex(c => c.IsKeyboardFocusWithin) : -1;
        deviceList.Children.Clear();
        foreach (var c in list) deviceList.Children.Add(DeviceRow(c).Margin(0, 0, 0, 6));
        if (deviceList.Children.Count == 0) deviceList.Children.Add(Note(all.Count == 0 ? "No device data yet." : "No matching devices."));
        RestoreFocus(deviceList, focus);
    }

    static string DeviceGlyph(Client c)
    {
        var n = $"{c.Name} {c.Vendor}".ToLowerInvariant();
        bool Has(params string[] k) => k.Any(n.Contains);
        return Has("phone", "pixel", "android", "galaxy") ? "\uE8EA" : Has("ipad", "tablet", "kindle") ? "\uE70A" :
            Has("macbook", "laptop", "book", "surface") ? "\uE7F8" : Has("tv", "roku", "chromecast") ? "\uE7F4" : c.IsWireless ? "\uE701" : "\uE839";
    }

    FrameworkElement DeviceRow(Client c)
    {
        var open = openDevice == c.Mac;
        var blocked = store.Snap.Blocked.Contains(c.Mac.ToUpperInvariant());
        var speeds = !c.Online ? null : V(0, Text("↓ " + Fmt.Rate(c.Rx), size: 11.5), Text("↑ " + Fmt.Rate(c.Tx), size: 11.5));
        if (speeds != null) foreach (FrameworkElement t in speeds.Children) t.HorizontalAlignment = HorizontalAlignment.Right;
        var info = new DockPanel
        {
            Children =
            {
                Icon(DeviceGlyph(c), c.Online ? "Accent" : "Text2", 17).Margin(0, 0, 10),
                V(0, Text(c.Name, c.Online ? "Text" : "Text2", bold: true), Text($"{(c.Ip == "" ? "—" : c.Ip)} · {c.BandLabel}{(c.Online ? "" : " · offline")}", "Text2", 11.5)),
            },
        };
        var head = Flat(Split(info, H(8, blocked ? Pill("Blocked", "Bad") : null, speeds)), () => { openDevice = open ? "" : c.Mac; renaming = null; FillDevices(); });
        head.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        head.Padding = new(8, 6, 8, 6);
        AutomationProperties.SetName(head, c.Name);

        StackPanel? details = null;
        if (open)
        {
            void Save()
            {
                var n = newName.Trim();
                if (n == "") return;
                renaming = null;
                FillDevices();
                Do(() => store.Rename(c, n));
            }
            UIElement actions = renaming == c.Mac
                ? Split(Input("New name", newName, v => newName = v, enter: Save), H(6, Btn("Save", Save), Btn("Cancel", () => { renaming = null; FillDevices(); })))
                : H(8, Btn("Rename", () => { renaming = c.Mac; newName = c.Name; FillDevices(); }), Btn(blocked ? "Unblock" : "Block internet", async () =>
                {
                    if (blocked || await Ask($"Block {c.Name}?", "It stays connected to Wi-Fi but can't reach the internet until you unblock it.", "Block"))
                        Do(() => store.SetBlocked(c, !blocked));
                }));
            details = V(4, Row("MAC", c.Mac), c.Vendor is null ? null : Row("Vendor", c.Vendor), Row("Total down", Fmt.Bytes(c.TotalRx)), Row("Total up", Fmt.Bytes(c.TotalTx)),
                ((FrameworkElement)actions).Margin(0, 4)).Margin(10, 2, 10, 10);
        }
        return new Border { CornerRadius = new(8), BorderThickness = new(1), Child = V(0, head, details) }
            .Res(Border.BackgroundProperty, "Card").Res(Border.BorderBrushProperty, "Line");
    }

    // ================ SMS ================

    string? openSms;

    UIElement SmsTab()
    {
        var list = new StackPanel();
        foreach (var m in store.Snap.Sms)
        {
            var open = openSms == m.Id;
            var body = Text(m.Body, wrap: true);
            if (!open) { body.MaxHeight = 36; body.TextTrimming = TextTrimming.CharacterEllipsis; }
            var head = Flat(V(3, Split(H(8, Text((m.Incoming ? "" : "To ") + m.From, bold: true), Pill($"SIM {m.Slot}")), Text(m.Date, "Text2", 11.5)), body),
                () => { openSms = open ? null : m.Id; Rebuild(); });
            head.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            head.Padding = new(10, 8, 10, 8);
            AutomationProperties.SetName(head, $"Message from {m.From}: {m.Body}");
            var code = Regex.Match(m.Body, @"\b\d{4,8}\b");
            var actions = !open ? null : H(8, code.Success ? Btn("Copy code " + code.Value, () => { Copy(code.Value); store.Say("Code copied."); }) : null,
                Btn("Copy text", () => { Copy(m.Body); store.Say("Message copied."); }),
                Btn("Delete", async () =>
                {
                    if (await Ask("Delete this message?", "It's removed from the Mudi and can't be recovered.", "Delete")) Do(() => store.DeleteSms(m));
                })).Margin(10, 2, 10, 10);
            list.Children.Add(new Border { CornerRadius = new(8), BorderThickness = new(1), Margin = new(0, 0, 0, 6), Child = V(0, head, actions) }
                .Res(Border.BackgroundProperty, "Card").Res(Border.BorderBrushProperty, "Line"));
        }
        if (list.Children.Count == 0)
            list.Children.Add(Note(store.Supported.GetValueOrDefault("modem.get_sms_list", true) ? "No messages." : "SMS isn't supported on this firmware."));
        return list;
    }

    // ================ Settings ================

    UIElement SectionSwitch(string name, Section section, string? detail = null)
    {
        var row = SwitchRow(name, store.Shows(section), v => Do(async () =>
        {
            var done = store.ShowSection(section, v);
            BuildTabs();
            await done;
        }));
        return detail is null ? row : V(0, row, Note(detail));
    }

    string? hostDraft, userDraft;
    string passwordDraft = "";

    UIElement SettingsTab()
    {
        var set = store.Settings;
        void Changed() { set.Save(); dirty = true; }
        void Save()
        {
            var (h, u, p) = (hostDraft ?? set.Host, userDraft ?? set.Username, passwordDraft);
            if (p == "" && !store.HasPassword) { store.Say("Enter the Mudi's admin password.", true); return; }
            hostDraft = userDraft = null;
            passwordDraft = "";
            scroll.Focus();
            Rebuild();
            Do(() => store.Configure(h, u, p));
        }
        var password = new PasswordBox { Password = passwordDraft, Width = 190, FontSize = 13 };
        AutomationProperties.SetName(password, "Password");
        password.PasswordChanged += (_, _) => passwordDraft = password.Password;
        password.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Save(); } };

        var supported = store.Supported.Where(p => p.Value).Select(p => p.Key).Order().ToList();
        return V(10,
            Card("Router", "\uE839",
                Split(Text("Address"), Input("Address", hostDraft ?? set.Host, v => hostDraft = v, 190, Save)),
                Split(Text("Username"), Input("Username", userDraft ?? set.Username, v => userDraft = v, 190, Save)),
                Split(Text("Password"), password),
                Btn("Save and connect", Save),
                Note((store.HasPassword ? "A password is saved; leave the field empty to keep it. " : "Use the password of the Mudi's web admin page. ") + "It is stored in Windows Credential Manager.")),
            Card("Show in this window", "\uE890",
                SectionSwitch("Cellular", Section.CellularCard),
                SectionSwitch("Throughput", Section.Throughput),
                SectionSwitch("Battery details", Section.Battery),
                SectionSwitch("Wi-Fi and services", Section.Wifi),
                SectionSwitch("Network", Section.NetworkCard),
                SectionSwitch("System", Section.SystemCard),
                Divider(),
                store.Shows(Section.Cellular)
                    ? V(6, SectionSwitch("Cellular tab", Section.Cellular), V(6,
                        SectionSwitch("Connection", Section.Connection),
                        SectionSwitch("Signal finder", Section.Finder),
                        SectionSwitch("Signal history", Section.History),
                        SectionSwitch("Data usage", Section.Usage),
                        SectionSwitch("Speed test", Section.SpeedTest),
                        SectionSwitch("SIM failover", Section.Failover),
                        SectionSwitch("Band lock", Section.BandLock)).Margin(20))
                    : SectionSwitch("Cellular tab", Section.Cellular, "Signal finder, history, data usage and caps, speed test, SIM failover, band lock"),
                SectionSwitch("Devices tab", Section.Devices),
                SectionSwitch("SMS tab", Section.Sms),
                Note("Hidden parts are not read from the Mudi. That also turns off data cap alerts (Data usage) and message alerts (SMS tab).")),
            Card("Taskbar icon", "\uE90C",
                Split(Text("Icon shows"), Combo("Icon shows", [("Signal and battery", IconStyle.SignalAndBattery), ("Signal", IconStyle.Signal), ("Battery %", IconStyle.BatteryPercent)],
                    set.Icon, v => { set.Icon = v; Changed(); IconStyleChanged?.Invoke(); })),
                Split(Text("Refresh every"), Combo("Refresh every", new double[] { 2, 5, 10, 30, 60 }.Select(v => ($"{v:0} s", v)), set.Interval, v => { set.Interval = v; Changed(); })),
                Note("Windows hides new icons behind the ^ arrow. Drag it onto the taskbar, or turn it on under \"Other system tray icons\"."),
                Btn("Open taskbar settings", () => App.OpenUrl("ms-settings:taskbar"))),
            Card("Notifications", "\uEA8F",
                SwitchRow("Notifications", set.Notify, v => { set.Notify = v; Changed(); }),
                SwitchRow("New device joins", set.NotifyNewDevices, v => { set.NotifyNewDevices = v; Changed(); }, set.Notify),
                Note("Low or full battery, lost internet, SIM failover, data caps and new messages.")),
            Card("Windows", "\uE770",
                SwitchRow("Start with Windows", Autostart.Enabled, v => { Autostart.Enabled = v; dirty = true; }),
                SwitchRow("Ctrl+Alt+Shift+M opens MudiTray", set.Hotkey, v => { set.Hotkey = v; Changed(); RegisterHotkey(); })),
            Card("Diagnostics", "\uE9D9",
                Note(supported.Count == 0 ? "No router data yet." : "Supported calls: " + string.Join(", ", supported)),
                H(8, Btn("Copy raw data", () => { Copy(store.DumpText()); store.Say("Raw data copied."); }),
                    Btn("Show dump file", () => Do(() =>
                    {
                        Process.Start("explorer.exe", $"/select,\"{store.WriteDump()}\"").Dispose();
                        return Task.CompletedTask;
                    }))),
                Note("Passwords, keys, SIM numbers and message texts are removed.")));
    }
}
