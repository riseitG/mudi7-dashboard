using System.IO;
using System.Text.Json.Nodes;

namespace MudiTray;

/// <summary>Polls the router for the icon and the notifications. All members run on the UI thread.</summary>
public sealed class RouterStore
{
    /// <summary>Read calls polled every cycle. Unsupported ones are dropped after the first "method not found".</summary>
    static readonly string[] Probes =
    [
        "modem.get_status", "modem.get_cell_info", "modem.get_network_info", "modem.get_sim_status", "clients.get_list",
        "mcu.get_status", "mcu.get_info", "battery.get_status", "power.get_status", "system.get_battery",
    ];

    /// <summary>Calls whose answers rarely change: every 10th cycle.</summary>
    static readonly string[] SlowProbes = ["system.get_info", "modem.get_info", "modem.get_sim_info"];

    /// <summary>What a usable answer contains. The modem sometimes answers successfully but without its data.</summary>
    static readonly Dictionary<string, string> Essential = new()
    {
        ["modem.get_cell_info"] = "signal.0",
        ["modem.get_network_info"] = "networks.0",
        ["modem.get_sim_status"] = "sims.0",
    };

    /// <summary>How long the last good answer stands in for empty ones.</summary>
    static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(90);
    readonly Dictionary<string, DateTime> lastGood = [];
    readonly Dictionary<string, JsonNode?> raw = [];
    readonly HashSet<string> unsupported = [];

    /// <summary>Stores an answer, unless it is an empty one that a recent good answer can bridge.</summary>
    void Accept(string key, JsonNode? value)
    {
        if (Essential.TryGetValue(key, out var path) && J.Path(value, path) is null)
        {
            if (lastGood.TryGetValue(key, out var t) && DateTime.UtcNow - t < HoldTime) return;
        }
        else lastGood[key] = DateTime.UtcNow;
        raw[key] = value;
    }

    public Settings Settings { get; }
    readonly string credentialName;

    public Snapshot Snap { get; private set; } = new();
    public bool HasPassword { get; private set; }
    public bool Reachable { get; private set; }
    public bool Loading { get; private set; }
    public string? Error { get; private set; }
    public DateTime? LastUpdate { get; private set; }

    /// <summary>Something the UI shows has changed.</summary>
    public event Action? Changed;
    /// <summary>A desktop notification: title and text.</summary>
    public event Action<string, string>? Notification;

    GLClient client;
    bool pendingFull;
    DateTime noLoginBefore = DateTime.MinValue;
    int unreachableCount;
    bool? lastOnline;
    bool lowBatteryNotified, fullNotified;
    int? lastActiveSlot;

    public RouterStore(Settings settings, string credentialName)
    {
        Settings = settings;
        this.credentialName = credentialName;
        client = NewClient();
    }

    GLClient NewClient()
    {
        var pw = Credentials.Get(credentialName) ?? "";
        HasPassword = pw.Length > 0;
        return new(Settings.Host, Settings.Username, pw);
    }

    /// <summary>False without a password, and for a while after the router rejected it.</summary>
    public bool CanSignIn => HasPassword && DateTime.UtcNow >= noLoginBefore;

    /// <summary>A session for the admin page, separate from the app's own so that logging out there doesn't end this one.</summary>
    public async Task<string?> NewWebsiteSession() => CanSignIn ? await NewClient().NewSession() : null;

    void Post(string title, string body) { if (Settings.Notify) Notification?.Invoke(title, body); }

    /// <summary>Chooses the connection whose signal is shown; null for the main one.</summary>
    public void ShowBand(string? band)
    {
        Settings.Band = band;
        Settings.Save();
        Snap = Snapshot.Parse(raw, band);
        Changed?.Invoke();
    }

    /// <summary>
    /// Saves the router address and login, then reconnects. An empty password keeps the saved one.
    /// Returns what went wrong, or null.
    /// </summary>
    public async Task<string?> Configure(string host, string username, string password)
    {
        host = host.Trim();
        if (!GLClient.IsValidHost(host)) return "That address isn't valid.";
        try { if (password.Length > 0) Credentials.Set(credentialName, username.Trim(), password); }
        catch (System.ComponentModel.Win32Exception e) { return "Couldn't save the password: " + e.Message; }
        Settings.Host = host;
        Settings.Username = username.Trim();
        Settings.Save();

        client = NewClient();
        raw.Clear(); lastGood.Clear(); unsupported.Clear();
        Snap = new();
        lastOnline = null; lastActiveSlot = null;
        await RefreshNow();
        return Error;
    }

    public async Task Run(CancellationToken stop)
    {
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
        if (Loading) { pendingFull |= full; return; }
        Loading = true;
        try { await Poll(client, full); }
        catch (Exception e) { Error = "Couldn't read the router's answer: " + e.Message; }
        finally { Loading = false; Changed?.Invoke(); }
    }

    string Bus => J.Str(J.Path(raw.GetValueOrDefault("system.get_info"), "hardware_feature.build_in_modem"))
        ?? J.Str(J.Find(raw.GetValueOrDefault("modem.get_sim_info"), "bus")) ?? "cpu";

    async Task Poll(GLClient c, bool full)
    {
        if (!HasPassword)
        {
            var ok = await c.Ping();
            if (c != client) return;
            Reachable = ok;
            Error = ok ? "Add your Mudi admin password in the settings." : $"Mudi not reachable at {Settings.Host}.";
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

        var keys = Probes.Concat(SlowProbes.Where(k => full || !raw.ContainsKey(k))).Where(k => !unsupported.Contains(k)).ToList();
        var bus = Bus;
        var results = await Task.WhenAll(keys.Select(async key =>
        {
            var parts = key.Split('.');
            var args = new JsonObject();
            if (parts[0] == "modem" && parts[1] != "get_sim_info") args["bus"] = bus;
            try { return (key, value: await c.Call(parts[0], parts[1], args), error: (GLException?)null); }
            catch (GLException e) { return (key, value: null, error: e); }
        }));
        if (c != client) return;   // the connection settings changed meanwhile

        noLoginBefore = DateTime.MinValue;
        unreachableCount = 0;
        Reachable = true;
        raw["system.get_status"] = first;
        foreach (var (key, value, error) in results)
        {
            if (error is null) Accept(key, value);
            else if (error.IsMethodMissing) { unsupported.Add(key); raw.Remove(key); }
        }

        Snap = Snapshot.Parse(raw, Settings.Band);
        Error = null;
        LastUpdate = DateTime.UtcNow;
        Notify();
    }

    void Notify()
    {
        var s = Snap;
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
            if (lastActiveSlot is { } prev && prev != slot)
                Post("Mudi switched SIMs", $"Now using SIM {slot}{(s.Carrier is { } c ? $" ({c})" : "")}.");
            lastActiveSlot = slot;
        }

        if (!raw.ContainsKey("clients.get_list")) return;
        var known = Settings.KnownMacs;
        if (known != null && Settings.NotifyNewDevices)
            foreach (var c in s.Clients.Where(c => c.Online && !known.Contains(c.Mac)))
                Post("New device on your Mudi", $"{c.Name} joined ({c.Ip}).");
        Settings.KnownMacs ??= [];
        var save = false;
        foreach (var c in s.Clients) save |= Settings.KnownMacs.Add(c.Mac);
        if (save) Settings.Save();
    }
}
