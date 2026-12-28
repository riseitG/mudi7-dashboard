using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MudiTray;

/// <summary>Polls the router and holds everything the UI shows. All members run on the UI thread.</summary>
public sealed class RouterStore
{
    /// <summary>Read calls polled every cycle. Unsupported ones are dropped after the first "method not found".</summary>
    static readonly string[] Probes =
    [
        "system.get_status", "modem.get_status", "modem.get_cell_info", "modem.get_network_info", "modem.get_sim_status",
        "modem.get_slot_failover_config", "clients.get_list", "vpn-client.get_status",
        "mcu.get_status", "mcu.get_info", "battery.get_status", "power.get_status", "system.get_battery",
    ];

    /// <summary>Calls whose answers rarely change: every 10th cycle, and after each write.</summary>
    static readonly string[] SlowProbes =
    [
        "system.get_info", "modem.get_info", "modem.get_sim_info", "modem.get_cellular_info", "modem.get_band_config",
        "modem.get_traffic_config", "modem.get_sms_list", "wifi.get_config", "adguardhome.get_config",
        "tailscale.get_config", "black_white_list.get_config",
    ];

    /// <summary>Calls that only serve certain sections; they are skipped unless all of these are shown.</summary>
    static readonly Dictionary<string, Section[]> OnlyFor = new()
    {
        ["wifi.get_config"] = [Section.Wifi],
        ["adguardhome.get_config"] = [Section.Wifi],
        ["tailscale.get_config"] = [Section.Wifi],
        ["vpn-client.get_status"] = [Section.Wifi],
        ["modem.get_band_config"] = [Section.Cellular, Section.BandLock],
        ["modem.get_traffic_config"] = [Section.Cellular, Section.Usage],
        ["black_white_list.get_config"] = [Section.Devices],
        ["modem.get_sms_list"] = [Section.Sms],
    };

    public bool Shows(Section s) => Settings.Shows(s);

    bool Needed(string call) => !OnlyFor.TryGetValue(call, out var sections) || sections.All(Shows);

    public async Task ShowSection(Section s, bool on)
    {
        Settings.Show(s, on);
        if (!demo) foreach (var key in OnlyFor.Keys) if (!Needed(key)) { Raw.Remove(key); lastGood.Remove(key); }
        if (!on && s == Section.Sms) Settings.SeenSms = null;   // no burst of old messages when it is shown again
        if (!on && s is Section.Cellular or Section.Finder && FinderActive) SetFinder(false);
        Settings.Save();
        Snap = Snapshot.Parse(Raw, Settings.Band);
        RaiseChanged();
        if (on) await RefreshNow();
    }

    /// <summary>What a usable answer contains. The modem sometimes answers successfully but without its data.</summary>
    static readonly Dictionary<string, string> Essential = new()
    {
        ["modem.get_cell_info"] = "signal.0",
        ["modem.get_network_info"] = "networks.0",
        ["modem.get_sim_status"] = "sims.0",
        ["modem.get_cellular_info"] = "modems.0",
        ["modem.get_traffic_config"] = "traffic.0",
        ["modem.get_slot_failover_config"] = "current_sim",
    };

    /// <summary>How long the last good answer stands in for empty ones, before the UI shows "No carrier".</summary>
    static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(90);
    readonly Dictionary<string, DateTime> lastGood = [];

    /// <summary>Stores an answer, unless it is an empty one that a recent good answer can bridge.</summary>
    bool Accept(string key, JsonNode? value)
    {
        if (Essential.TryGetValue(key, out var path) && J.Path(value, path) is null)
        {
            if (lastGood.TryGetValue(key, out var t) && DateTime.UtcNow - t < HoldTime) return false;
        }
        else lastGood[key] = DateTime.UtcNow;
        Raw[key] = value;
        return true;
    }

    const int SwitchCooldown = 60;

    public Settings Settings { get; }
    public string DataDir { get; }
    readonly string credentialName;

    public Snapshot Snap { get; private set; } = new();
    public Dictionary<string, JsonNode?> Raw { get; } = [];
    public Dictionary<string, bool> Supported { get; } = [];
    readonly Dictionary<string, string> errors = [];
    public List<Sample> History { get; } = [];
    public SignalLog Log { get; private set; }
    public BatteryEstimator BatteryTrend { get; } = new();

    public bool HasPassword { get; private set; }
    public bool Reachable { get; private set; }
    public bool Loading { get; private set; }
    public string? Error { get; private set; }
    public DateTime? LastUpdate { get; private set; }
    public string? SpeedStatus { get; private set; }

    /// <summary>Result of the last action, for the banner.</summary>
    public (string Text, bool Failed)? Message { get; private set; }

    public int? SwitchingTo { get; private set; }
    public (string Text, bool Failed)? SwitchMessage { get; private set; }
    DateTime lastSwitch = DateTime.MinValue;
    public int SwitchCooldownLeft => Math.Max(0, (int)Math.Ceiling(SwitchCooldown - (DateTime.UtcNow - lastSwitch).TotalSeconds));

    public bool FinderActive { get; private set; }
    public bool FinderToneOn { get; private set; } = true;
    public List<double> FinderSamples { get; } = [];
    readonly SignalTone tone = new();
    int finderRun;

    /// <summary>Something the UI shows has changed.</summary>
    public event Action? Changed;
    /// <summary>A desktop notification: title and text.</summary>
    public event Action<string, string>? Notification;

    GLClient client;
    bool pendingFull;
    bool demo;
    DateTime noLoginBefore = DateTime.MinValue;
    int unreachableCount;
    bool? lastOnline;
    bool lowBatteryNotified, fullNotified;
    int? lastActiveSlot;
    readonly Dictionary<string, int> capAlerted = [];

    public RouterStore(Settings settings, string dataDir, string credentialName)
    {
        Settings = settings;
        DataDir = dataDir;
        this.credentialName = credentialName;
        Log = new(Path.Combine(dataDir, "signal-log.csv"));
        client = NewClient();
    }

    /// <summary>A store filled with sample data that never contacts a router.</summary>
    public static RouterStore Demo()
    {
        var s = new RouterStore(new Settings(), Path.GetTempPath(), "MudiTray-demo") { demo = true, HasPassword = true, Reachable = true, LastUpdate = DateTime.UtcNow };
        foreach (var section in Enum.GetValues<Section>()) s.Settings.Show(section, true);
        DemoData.Fill(s);
        s.Snap = Snapshot.Parse(s.Raw, s.Settings.Band);
        return s;
    }

    internal void SetDemoLog(SignalLog log) => Log = log;

    GLClient NewClient()
    {
        var pw = demo ? "" : Credentials.Get(credentialName) ?? "";
        HasPassword = pw.Length > 0;
        return new(Settings.Host, Settings.Username, pw);
    }

    /// <summary>False without a password, and for a while after the router rejected it.</summary>
    public bool CanSignIn => !demo && HasPassword && DateTime.UtcNow >= noLoginBefore;

    /// <summary>A session for the admin page, separate from the app's own so that logging out there doesn't end this one.</summary>
    public async Task<string?> NewWebsiteSession() => CanSignIn ? await NewClient().NewSession() : null;

    void RaiseChanged() => Changed?.Invoke();

    public void Say(string text, bool failed = false) { Message = (text, failed); RaiseChanged(); }
    public void ClearMessage() { Message = null; RaiseChanged(); }

    void Post(string title, string body) { if (Settings.Notify) Notification?.Invoke(title, body); }

    /// <summary>Chooses the connection whose signal is shown everywhere; null for the main one.</summary>
    public void ShowBand(string? band)
    {
        Settings.Band = band;
        Settings.Save();
        FinderSamples.Clear();
        Snap = Snapshot.Parse(Raw, band);
        RaiseChanged();
    }

    // ---- Connection ----

    /// <summary>Saves the router address and login, then reconnects. An empty password keeps the saved one.</summary>
    public async Task Configure(string host, string username, string password)
    {
        if (demo) return;
        host = host.Trim();
        if (!GLClient.IsValidHost(host)) { Say("That address isn't valid.", true); return; }
        Settings.Host = host;
        Settings.Username = username.Trim();
        Settings.Save();
        try { if (password.Length > 0) Credentials.Set(credentialName, Settings.Username, password); }
        catch (System.ComponentModel.Win32Exception e) { Say("Couldn't save the password: " + e.Message, true); return; }

        client = NewClient();
        Raw.Clear(); lastGood.Clear(); Supported.Clear(); errors.Clear(); History.Clear();
        Snap = new();
        lastOnline = null; lastActiveSlot = null;
        await RefreshNow();
        if (Error is null) Say("Connected to the Mudi.");
    }

    public async Task Run(CancellationToken stop)
    {
        if (demo) return;
        for (var n = 0; !stop.IsCancellationRequested; n++)
        {
            // A wrong password must not hammer the router: it locks logins after repeated failures.
            if (DateTime.UtcNow >= noLoginBefore)
            {
                var full = n % 10 == 0 || pendingFull;
                pendingFull = false;
                await Refresh(full);
            }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(Settings.Interval, 2, 600)), stop); }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>Full refresh that also covers changes made while another refresh was in flight.</summary>
    public async Task RefreshNow()
    {
        while (Loading) await Task.Delay(100);
        await Refresh(true);
    }

    async Task Refresh(bool full)
    {
        if (demo) return;
        if (Loading) { pendingFull |= full; return; }
        Loading = true;
        RaiseChanged();
        try { await Poll(client, full); }
        catch (Exception e) { Error = "Couldn't read the router's answer: " + e.Message; }
        finally { Loading = false; RaiseChanged(); }
    }

    string Bus => J.Str(J.Path(Raw.GetValueOrDefault("system.get_info"), "hardware_feature.build_in_modem"))
        ?? J.Str(J.Find(Raw.GetValueOrDefault("modem.get_sim_info"), "bus")) ?? "cpu";

    async Task Poll(GLClient c, bool full)
    {
        if (!HasPassword)
        {
            var ok = await c.Ping();
            if (c != client) return;
            Reachable = ok;
            Error = ok ? "Add your Mudi admin password in Settings." : $"Mudi not reachable at {Settings.Host}.";
            return;
        }

        // One call up front, so that the parallel ones share its login.
        JsonNode? first;
        try { first = await c.Call("system", "get_status"); }
        catch (GLException e)
        {
            if (c != client) return;
            Reachable = e.Kind != GLErrorKind.Unreachable;
            Error = e.Message;
            if (e.Kind == GLErrorKind.BadLogin) noLoginBefore = DateTime.UtcNow.AddMinutes(5);
            // A single timeout is not an outage.
            if (!Reachable && ++unreachableCount == 2 && lastOnline != null)
            {
                Post("Mudi not reachable", $"No answer from {Settings.Host}.");
                lastOnline = null;
            }
            return;
        }

        var keys = Probes.Concat(SlowProbes.Where(k => full || !Raw.ContainsKey(k)))
            .Where(Needed)
            .Where(k => k != "system.get_status" && Supported.GetValueOrDefault(k, true))
            .Where(k => !(FinderActive && k.StartsWith("modem."))).ToList();   // the signal finder needs the modem every second
        var bus = Bus;
        var slot = Snap.ActiveSlot ?? 1;
        var results = await Task.WhenAll(keys.Select(async key =>
        {
            var parts = key.Split('.');
            var args = new JsonObject();
            if (parts[0] == "modem" && parts[1] != "get_sim_info") args["bus"] = bus;
            if (parts[1] == "get_band_config") args["slot"] = slot;
            try { return (key, value: await c.Call(parts[0], parts[1], args), error: (GLException?)null); }
            catch (GLException e) { return (key, value: null, error: e); }
        }));
        if (c != client) return;   // the connection settings changed meanwhile

        noLoginBefore = DateTime.MinValue;
        unreachableCount = 0;
        Reachable = true;
        Raw["system.get_status"] = first;
        Supported["system.get_status"] = true;
        var freshSignal = false;
        foreach (var (key, value, error) in results)
        {
            if (!Needed(key)) continue;   // hidden meanwhile
            if (error is null) { freshSignal |= Accept(key, value) && key == "modem.get_cell_info"; Supported[key] = true; errors.Remove(key); continue; }
            errors[key] = error.Message;
            if (error.IsMethodMissing) { Supported[key] = false; Raw.Remove(key); }
        }

        Snap = Snapshot.Parse(Raw, Settings.Band);
        Error = null;
        LastUpdate = DateTime.UtcNow;
        AfterRefresh(freshSignal);
    }

    /// <summary>History, battery trend and notifications.</summary>
    void AfterRefresh(bool freshSignal)
    {
        var s = Snap;
        var now = DateTime.UtcNow;
        History.Add(new(now, s.DownRate, s.UpRate));
        if (History.Count > 120) History.RemoveAt(0);
        if (freshSignal) Log.Append(new(now, s.ActiveSlot ?? 0, s.NetType ?? "", s.Band ?? "",
            s.Cells.Count > 0 ? s.Cells[0].Rsrp : s.Rsrp, s.Cells.Count > 0 ? s.Cells[0].Sinr : s.Sinr, s.DownRate, s.UpRate, LogPoint.Join(s.Cells)));
        BatteryTrend.Add(s.Battery, s.Charging);

        if (SwitchingTo is { } target && s.ActiveSlot == target && s.CellConnected == true)
        {
            SwitchingTo = null;
            SwitchMessage = ($"Now on SIM {target}.", false);
        }

        if (lastOnline is { } was && was != s.Online)
            Post(s.Online ? "Mudi back online" : "Mudi lost internet",
                s.Online ? $"Connected via {s.ActiveUplink!.Pretty}." : "No uplink is online.");
        lastOnline = s.Online;

        if (s.Battery is { } b)
        {
            var low = b <= 20 && s.Charging != true;
            if (low && !lowBatteryNotified) Post("Mudi battery low", $"{b}% remaining.");
            lowBatteryNotified = low;
            var isFull = b >= 100 && s.Charging == true;
            if (isFull && !fullNotified) Post("Mudi fully charged", "Battery is at 100%.");
            fullNotified = isFull;
        }

        if (s.ActiveSlot is { } slot)
        {
            if (lastActiveSlot is { } prev && prev != slot && SwitchingTo is null && (now - lastSwitch).TotalSeconds > 180)
                Post("Mudi switched SIMs", $"Now using SIM {slot}{(s.Carrier is { } c ? $" ({c})" : "")}. It failed over automatically.");
            lastActiveSlot = slot;
        }

        foreach (var u in s.Usage)
        {
            if (u.Fraction is not { } f) continue;
            var level = f >= 1 ? 100 : f >= 0.8 ? 80 : 0;
            if (level > capAlerted.GetValueOrDefault(u.Id))
                Post(level == 100 ? $"SIM {u.Slot} data cap reached" : $"SIM {u.Slot} data at 80%",
                    $"{Fmt.Bytes(u.Total)} of {Fmt.Bytes(u.CapBytes ?? 0)} used.");
            capAlerted[u.Id] = level;
        }

        var save = false;
        if (Raw.ContainsKey("clients.get_list"))
        {
            var known = Settings.KnownMacs;
            if (known != null && Settings.NotifyNewDevices)
                foreach (var c in s.Clients.Where(c => c.Online && !known.Contains(c.Mac)))
                    Post("New device on your Mudi", $"{c.Name} joined ({c.Ip}).");
            Settings.KnownMacs ??= [];
            foreach (var c in s.Clients) save |= Settings.KnownMacs.Add(c.Mac);
        }
        if (Raw.ContainsKey("modem.get_sms_list"))
        {
            var incoming = s.Sms.Where(m => m.Incoming).ToList();
            if (Settings.SeenSms is { } seen)
                foreach (var m in incoming.Where(m => !seen.Contains(m.Id)).Take(3))
                    Post($"SMS on SIM {m.Slot} from {m.From}", m.Body.Length > 140 ? m.Body[..140] + "…" : m.Body);
            var ids = incoming.Select(m => m.Id).ToHashSet();
            if (Settings.SeenSms?.SetEquals(ids) != true) { Settings.SeenSms = ids; save = true; }
        }
        if (save) Settings.Save();
    }

    // ---- Writes. Each payload matches what GL's own admin UI sends. ----

    async Task<bool> Write(string module, string function, JsonObject args, string success)
    {
        if (demo) { Say("Sample data: nothing was sent."); return false; }
        try
        {
            await client.Call(module, function, args, 30);
            Message = (success, false);
            await RefreshNow();
            return true;
        }
        catch (GLException e)
        {
            Say("Failed: " + e.Message, true);
            return false;
        }
    }

    static string OnOff(bool on) => on ? "on" : "off";

    public Task SetWifi(WifiIface w, bool on) =>
        Write("wifi", "set_config", new() { ["iface_name"] = w.Name, ["enabled"] = on }, $"{w.Ssid} ({w.Band}) {OnOff(on)}.");

    public Task SetBlocked(Client c, bool block) =>
        Write("black_white_list", "set_single_mac",
            new() { ["mode"] = Snap.AccessMode, ["operate"] = block ? "add" : "del", ["mac"] = c.Mac.ToUpperInvariant() },
            $"{c.Name} {(block ? "blocked" : "unblocked")}.");

    public Task Rename(Client c, string alias) =>
        Write("clients", "set_info", new() { ["mac"] = c.Mac, ["alias"] = alias, ["class"] = "" }, $"Renamed to {alias}.");

    public Task SetAdGuard(bool on)
    {
        var p = new JsonObject { ["enabled"] = on };
        if (on) p["dns_enabled"] = Snap.AdGuardDns;
        return Write("adguardhome", "set_config", p, $"AdGuard Home {OnOff(on)}.");
    }

    public async Task SetTailscale(bool on)
    {
        if (await ReadForWrite("tailscale", "get_config", new()) is not { } cfg) return;
        cfg["enabled"] = on;
        await Write("tailscale", "set_config", cfg, $"Tailscale {OnOff(on)}.");
    }

    public Task SetTunnel(VpnTunnel t, bool on) =>
        Write("vpn-client", "set_tunnel", new() { ["enabled"] = on, ["tunnel_id"] = t.Id }, $"{t.Name} {OnOff(on)}.");

    public Task DeleteSms(SmsMessage m) =>
        Write("modem", "remove_sms", new() { ["bus"] = Bus, ["name"] = m.Name, ["scope"] = 10 }, "Message deleted.");

    /// <summary>Echoes the traffic entry and sends a month-based limit, like GL's traffic dialog.</summary>
    public Task SetDataCap(DataUsage u, bool enabled, double gigabytes, int resetDay)
    {
        var limit = new JsonObject { ["enable"] = enabled, ["slot"] = u.Slot, ["type"] = u.Type };
        if (u.RawLimit?["save_to_flash"] is { } flash) limit["save_to_flash"] = flash.DeepClone();
        if (enabled)
        {
            limit["threshold"] = ((long)(gigabytes * 1073741824)).ToString();
            limit["unit"] = "GB";
            limit["reset_period"] = "month";
            limit["hour"] = "0";
            limit["day"] = resetDay.ToString();
        }
        return Write("modem", "set_traffic_config",
            new() { ["bus"] = Bus, ["slot"] = u.Slot, ["type"] = u.Type, ["traffic"] = u.Raw.DeepClone(), ["limit"] = limit },
            enabled ? $"Cap set to {gigabytes:0.##} GB on SIM {u.Slot}." : $"Cap removed on SIM {u.Slot}.");
    }

    public Task ApplyBands(BandConfig c)
    {
        var p = new JsonObject
        {
            ["bus"] = Bus, ["slot"] = Snap.ActiveSlot ?? 1, ["band_enable"] = c.Enabled, ["network_mode"] = c.Mode,
        };
        static JsonArray Arr(IEnumerable<int> v) => new(v.Select(x => (JsonNode)x).ToArray());
        if (c.Enabled)
            p["band_list"] = new JsonObject
            {
                ["LTE"] = Arr(c.Lte), ["NR-NSA"] = Arr(c.Mode == "LTE" ? [] : c.Nsa), ["NR-SA"] = Arr(c.Mode == "LTE" ? [] : c.Sa),
            };
        return Write("modem", "set_band_config", p, c.Enabled ? "Band lock applied." : "Band lock off.");
    }

    async Task<JsonObject?> ReadForWrite(string module, string function, JsonObject args)
    {
        if (demo) { Say("Sample data: nothing was sent."); return null; }
        try
        {
            if (await client.Call(module, function, args, 30) is JsonObject o) return (JsonObject)o.DeepClone();
            Say("Failed: unexpected response from the router.", true);
        }
        catch (GLException e) { Say("Failed: " + e.Message, true); }
        return null;
    }

    static JsonArray Priority(int slot) => new(slot, slot == 1 ? 2 : 1);

    public async Task SetAutoFailover(bool on)
    {
        if (await ReadForWrite("modem", "get_slot_failover_config", new() { ["bus"] = Bus }) is not { } cfg) return;
        var current = J.Int(cfg["current_sim"]) ?? Snap.ActiveSlot ?? 1;
        cfg["bus"] = Bus;
        cfg["enable_switch"] = on;
        cfg["current_sim"] = current;
        cfg["slot_priority"] = Priority(current);
        await Write("modem", "set_slot_failover_config", cfg, $"Auto-failover {OnOff(on)}.");
    }

    /// <summary>Read-modify-write of the slot failover config with current_sim set, like GL's admin UI.</summary>
    public async Task SwitchSim(int slot)
    {
        if (SwitchingTo != null || SwitchCooldownLeft > 0) return;
        if (demo) { Say("Sample data: nothing was sent."); return; }
        SwitchingTo = slot;
        SwitchMessage = ($"Switching to SIM {slot}…", false);
        lastSwitch = DateTime.UtcNow;
        var started = lastSwitch;
        RaiseChanged();

        if (await ReadForWrite("modem", "get_slot_failover_config", new() { ["bus"] = Bus }) is not { } cfg)
        {
            SwitchingTo = null;
            SwitchMessage = ("Switch failed: couldn't read the SIM settings.", true);
            lastSwitch = DateTime.MinValue;
            RaiseChanged();
            return;
        }
        cfg["bus"] = Bus;
        cfg["current_sim"] = slot;
        if (J.Bool(cfg["enable_switch"]) == true) cfg["slot_priority"] = Priority(slot);
        try { await client.Call("modem", "set_slot_failover_config", cfg, 30); }
        catch (GLException e) when (e.Kind == GLErrorKind.Unreachable) { /* can time out while the modem re-registers */ }
        catch (GLException e)
        {
            SwitchingTo = null;
            SwitchMessage = ("Switch failed: " + e.Message, true);
            RaiseChanged();
            return;
        }
        pendingFull = true;

        // The poll loop clears SwitchingTo on success; give up after two minutes.
        await Task.Delay(TimeSpan.FromMinutes(2));
        if (SwitchingTo != slot || lastSwitch != started) return;
        SwitchingTo = null;
        SwitchMessage = ($"SIM {slot} hasn't connected yet. Check the Mudi.", true);
        RaiseChanged();
    }

    public async Task Reboot()
    {
        if (demo) { Say("Sample data: nothing was sent."); return; }
        try { await client.Call("system", "reboot", new() { ["delay"] = 0 }); }
        catch (GLException e) when (e.Kind == GLErrorKind.Unreachable) { /* it may go down before answering */ }
        catch (GLException e) { Say("Reboot failed: " + e.Message, true); return; }
        Say("The Mudi is rebooting…");
    }

    // ---- Speed test and signal finder ----

    public async Task RunSpeedTest()
    {
        if (SpeedStatus != null) return;
        try
        {
            var (down, up, ping) = await SpeedTest.Run(m => { SpeedStatus = m; RaiseChanged(); });
            Settings.SpeedResults.Insert(0, new(DateTime.UtcNow, down, up, ping, Snap.Carrier));
            if (Settings.SpeedResults.Count > 20) Settings.SpeedResults.RemoveRange(20, Settings.SpeedResults.Count - 20);
            Settings.Save();
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or IOException)
        {
            Message = ("Speed test failed: " + e.Message, true);
        }
        SpeedStatus = null;
        RaiseChanged();
    }

    public async void SetFinder(bool on)
    {
        var run = ++finderRun;
        FinderActive = on;
        FinderSamples.Clear();
        UpdateTone();
        RaiseChanged();
        while (run == finderRun && on && !demo)
        {
            try
            {
                var c = client;
                var cell = await c.Call("modem", "get_cell_info", new() { ["bus"] = Bus }, 4);
                if (run != finderRun) return;
                if (c == client)
                {
                    var fresh = Accept("modem.get_cell_info", cell);
                    Snap = Snapshot.Parse(Raw, Settings.Band);
                    // A chosen connection can drop out for a moment; don't mix in readings of another one.
                    var chosen = Settings.Band is null || Snap.ShownBand == Settings.Band;
                    if (fresh && chosen && Snap.Rsrp is { } r) FinderSamples.Add(r);
                    if (FinderSamples.Count > 90) FinderSamples.RemoveAt(0);
                    if (chosen) tone.Set(Snap.Rsrp);
                    RaiseChanged();
                }
            }
            catch (GLException e) when (e.Kind == GLErrorKind.BadLogin) { SetFinder(false); return; }
            catch (Exception) { /* skip this reading */ }
            await Task.Delay(1000);
        }
    }

    public void SetFinderTone(bool on) { FinderToneOn = on; UpdateTone(); }

    void UpdateTone() { if (FinderActive && FinderToneOn && !demo) tone.Start(); else tone.Stop(); }

    // ---- Diagnostics ----

    /// <summary>Every raw response with passwords, keys, numbers and message texts removed.</summary>
    public string DumpText()
    {
        var o = new JsonObject
        {
            ["_time"] = DateTime.UtcNow.ToString("O"),
            ["_supported"] = JsonSerializer.SerializeToNode(Supported),
            ["_errors"] = JsonSerializer.SerializeToNode(errors),
        };
        foreach (var (k, v) in Raw.OrderBy(p => p.Key, StringComparer.Ordinal)) o[k] = J.Redact(v);
        return o.ToJsonString(new() { WriteIndented = true });
    }

    public string WriteDump()
    {
        Directory.CreateDirectory(DataDir);
        var path = Path.Combine(DataDir, "rpc-dump.json");
        File.WriteAllText(path, DumpText());
        return path;
    }
}
