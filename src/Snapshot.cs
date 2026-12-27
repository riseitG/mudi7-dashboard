using System.Text.Json.Nodes;

namespace MudiTray;

public record Client(string Mac, string Name, string Ip, string Iface, bool Online, double Rx, double Tx,
    double TotalRx, double TotalTx, string? Vendor)
{
    bool Has(string s) => Iface.Contains(s, StringComparison.OrdinalIgnoreCase);
    public bool IsWireless => !Has("cable") && !Has("lan");
    public string BandLabel =>
        Has("6g") ? "6 GHz" : Has("5g") ? "5 GHz" : Has("2.4") || Has("2g") ? "2.4 GHz" :
        !IsWireless ? "Wired" : Iface.Length == 0 ? "—" : Iface;
}

public record Uplink(string Name, bool Online)
{
    public string Pretty => Name.ToLowerInvariant() switch
    {
        "wan" => "Ethernet",
        "wwan" => "Wi-Fi repeater",
        "tethering" => "USB tethering",
        var x when x.Contains("modem") => "Cellular",
        _ => Name,
    };
}

public record SimSlot(int Slot, string Carrier, int? Strength, string? Tech, bool Active, bool Esim);

/// <param name="Raw">The router's traffic entry, echoed back on write.</param>
/// <param name="RawLimit">The router's limit entry.</param>
public record DataUsage(int Slot, int Type, double Total, bool CapEnabled, double? CapBytes, int? ResetDay,
    JsonObject Raw, JsonObject? RawLimit)
{
    public string Id => $"{Slot}-{Type}";
    public double? Fraction => CapEnabled && CapBytes > 0 ? Total / CapBytes : null;
}

public record SmsMessage(string Name, int Slot, string From, string Date, string Body, bool Incoming)
{
    public string Id => Name + "|" + Date;
}

public record BandConfig(bool Enabled, string Mode, int[] Lte, int[] Nsa, int[] Sa)
{
    public bool Same(BandConfig o) => Enabled == o.Enabled && Mode == o.Mode &&
        Lte.SequenceEqual(o.Lte) && Nsa.SequenceEqual(o.Nsa) && Sa.SequenceEqual(o.Sa);

    /// <summary>GL's own rule: keep an LTE band, unless the lock is 5G SA only.</summary>
    public string? Problem()
    {
        if (!Enabled) return null;
        if (Mode == "LTE") return Lte.Length == 0 ? "Pick at least one LTE band." : null;
        if (Mode == "NR5G") return Nsa.Length == 0 && Sa.Length == 0 ? "Pick at least one 5G band." : null;
        if (Lte.Length > 0 || (Sa.Length > 0 && Nsa.Length == 0)) return null;
        return "5G NSA needs at least one LTE anchor band.";
    }
}

public record WifiIface(string Name, string Band, string Ssid, bool Enabled, bool Guest, string Key, string Encryption);

public record VpnTunnel(int Id, string Name, bool Enabled);

/// <summary>One radio connection to a cell. With carrier aggregation or 5G NSA there are several at once.</summary>
public record Cell(string Band, bool Main, string? Width, double? Rsrp, double? Rsrq, double? Sinr, double? Rssi, string? Pci, int? Bars);

/// <summary>Radio technology codes, as mapped in GL's own admin UI.</summary>
public static class Rat
{
    public static string? Name(int? code) => code switch
    {
        2 => "2G", 3 => "3G", 4 => "LTE", 41 => "LTE-A", 5 => "5G SA", 51 => "5G NSA", _ => null,
    };
    public static bool IsNR(int? code) => code is 5 or 51;
}

/// <summary>Everything the UI shows, derived from the raw RPC results.</summary>
public sealed class Snapshot
{
    public string? Model, Firmware;
    public double? Uptime, CpuTemp, MemUsedPct;
    public List<double> Load = [];

    public string? Carrier, NetType, Band, SimState, Iccid, Imei, ModemModel, CellIP, CellID, Bandwidth, Apn, Pci, Tac;
    public List<Cell> Cells = [];
    /// <summary>The connection that the signal values below belong to.</summary>
    public string? ShownBand;
    public double? Rsrp, Rsrq, Sinr, Rssi;
    public int? Bars, ActiveSlot, SelectedSlot;
    public int CaCount;
    public bool? CellConnected, AutoFailover;
    public List<SimSlot> Sims = [];

    public int? Battery;
    public bool? Charging;
    public double? BatteryTemp;

    public List<Uplink> Uplinks = [];
    public List<Client> Clients = [];
    public List<string> ActiveVpn = [];

    public List<DataUsage> Usage = [];
    public List<SmsMessage> Sms = [];
    public BandConfig? BandLock;
    public Dictionary<string, int[]> SupportedBands = [];
    public List<WifiIface> Wifi = [];
    public bool? AdGuard, Tailscale;
    public bool AdGuardDns;
    public List<VpnTunnel> Tunnels = [];
    public string AccessMode = "black";
    public HashSet<string> Blocked = [];

    public Uplink? ActiveUplink => Uplinks.FirstOrDefault(u => u.Online);
    public bool Online => ActiveUplink != null;
    public double DownRate => Clients.Sum(c => c.Rx);
    public double UpRate => Clients.Sum(c => c.Tx);

    /// <summary>Signal reading; the modem reports -32768 for "no value".</summary>
    static double? Signal(JsonNode? n) => J.Dbl(n) is { } d && d > -32000 ? d : null;

    static int? BarsFor(double? rsrp) => rsrp switch { null => null, >= -80 => 4, >= -90 => 3, >= -100 => 2, >= -110 => 1, _ => 0 };

    /// <param name="band">The connection to show; the main one if it is null or not connected.</param>
    public static Snapshot Parse(IReadOnlyDictionary<string, JsonNode?> raw, string? band = null)
    {
        JsonNode? R(string key) => raw.GetValueOrDefault(key);
        var s = new Snapshot();
        s.ParseSystem(R);
        s.ParseCellular(R, band);
        s.ParsePower(R);
        s.ParseClients(R);
        s.ParseServices(R);
        return s;
    }

    void ParseSystem(Func<string, JsonNode?> R)
    {
        var info = R("system.get_info");
        var status = R("system.get_status");
        var sys = J.Path(status, "system");

        Model = J.Str(J.Path(info, "board_info.model")) ?? J.Str(J.Find(info, "model"));
        Firmware = J.Str(J.Find(info, "firmware_version", "version"));
        Uptime = J.Dbl(J.Path(sys, "uptime"));
        CpuTemp = J.Dbl(J.Path(sys, "cpu.temperature")) ?? J.Dbl(J.Find(sys, "temperature", "cpu_temp"));
        Load = (J.Path(sys, "load_average") as JsonArray)?.Select(J.Dbl).OfType<double>().ToList() ?? [];
        if (J.Dbl(J.Path(sys, "memory_total")) is { } total and > 0 && J.Dbl(J.Path(sys, "memory_free")) is { } free)
        {
            var cache = J.Dbl(J.Path(sys, "memory_buff_cache")) ?? 0;
            MemUsedPct = Math.Clamp((total - free - cache) / total * 100, 0, 100);
        }

        foreach (var n in J.Objects(J.Path(status, "network")))
            if (J.Str(n["interface"]) is { } name && !name.EndsWith('6'))
                Uplinks.Add(new(name, (J.Bool(n["up"]) ?? true) && (J.Bool(n["online"]) ?? false)));
        Uplinks = Uplinks.OrderByDescending(u => u.Online).ToList();
    }

    /// <summary>
    /// Firmware 4.10 (Mudi 7) splits this across get_cell_info, get_network_info, get_sim_status and
    /// get_cellular_info; older firmware used get_status/get_info, kept as a fallback.
    /// </summary>
    void ParseCellular(Func<string, JsonNode?> R, string? wanted)
    {
        var cell = R("modem.get_cell_info") as JsonObject;
        var net = J.Objects(J.Path(R("modem.get_network_info"), "networks")).FirstOrDefault();
        var simStatus = J.Objects(J.Path(R("modem.get_sim_status"), "sims"));
        var hw = J.Objects(J.Path(R("modem.get_cellular_info"), "modems")).FirstOrDefault();
        var failover = R("modem.get_slot_failover_config");

        ActiveSlot = J.Int(net?["slot"]) ?? J.Int(cell?["slot"]);
        SelectedSlot = J.Int(J.Path(failover, "current_sim")) ?? ActiveSlot;
        AutoFailover = J.Bool(J.Path(failover, "enable_switch"));
        var sim = simStatus.FirstOrDefault(x => J.Int(x["slot"]) == ActiveSlot);
        var signals = J.Objects(cell?["signal"]).OrderBy(x => J.Int(x["ca"]) ?? 0).ToList();
        var primary = signals.FirstOrDefault();
        var rat = J.Int(cell?["network_type"]) ?? J.Int(primary?["network_type"]) ?? J.Int(sim?["technology"]);

        Carrier = J.Str(net?["carrier"]) ?? J.Str(sim?["carrier"]);
        NetType = Rat.Name(rat);
        foreach (var x in signals)
        {
            if (J.Str(x["band"]) is not { } number) continue;
            var label = (Rat.IsNR(J.Int(x["network_type"]) ?? rat) ? "n" : "B") + number;
            var same = Cells.Count(c => c.Band == label || c.Band.StartsWith(label + " #"));   // two carriers in one band
            var rsrp = Signal(x["rsrp"]);
            Cells.Add(new(same == 0 ? label : $"{label} #{same + 1}", x == primary, J.Int(x["bandwidth"]) is { } mhz and > 0 ? $"{mhz} MHz" : null,
                rsrp, Signal(x["rsrq"]), Signal(x["sinr"]) ?? Signal(x["snr"]), Signal(x["rssi"]), J.Str(x["pci"]),
                J.Int(x["strength"]) is { } st4 ? Math.Clamp(st4, 0, 4) : BarsFor(rsrp)));
        }
        if (Cells.Count > 0) Band = string.Join("+", Cells.Select(c => c.Band.Split(' ')[0]).Distinct());
        var shown = Cells.FirstOrDefault(c => c.Band == wanted) ?? Cells.FirstOrDefault();
        ShownBand = shown?.Band;
        CaCount = signals.Count;
        Bandwidth = J.Str(net?["dl_bandwidth"]) ?? (J.Int(primary?["bandwidth"]) is { } bw ? $"{bw}MHz" : null);
        (Rsrp, Rsrq, Sinr, Rssi) = (shown?.Rsrp, shown?.Rsrq, shown?.Sinr, shown?.Rssi);
        Bars = shown?.Bars ?? (J.Int(sim?["strength"]) is { } strength ? Math.Clamp(strength, 0, 4) : null);
        CellID = J.Str(cell?["cell_id"]);
        Pci = shown?.Pci ?? J.Str(primary?["pci"]);
        Tac = J.Str(cell?["tac"]);
        Apn = J.Str(net?["apn"]);
        CellIP = J.Str(J.Path(net, "ipv4.ip"));
        Iccid = J.Str(sim?["iccid"]);
        if (J.Int(sim?["status"]) is { } st) SimState = st == 6 ? "Ready" : $"Status {st}";
        var imeis = J.Objects(hw?["imei"]);
        Imei = J.Str((imeis.FirstOrDefault(x => J.Int(x["slot"]) == ActiveSlot) ?? imeis.FirstOrDefault())?["imei"]);
        if (J.Str(hw?["name"]) is { } name) ModemModel = $"{J.Str(hw?["vendor"])} {name}".Trim();
        var esim = J.Ints(hw?["slot_support_esim"]);
        Sims = simStatus.Where(x => J.Int(x["slot"]) != null).Select(x =>
        {
            var slot = J.Int(x["slot"])!.Value;
            return new SimSlot(slot, J.Str(x["carrier"]) ?? J.Str(x["name"]) ?? $"SIM {slot}", J.Int(x["strength"]),
                Rat.Name(J.Int(x["technology"])), slot == ActiveSlot, esim.Contains(slot));
        }).OrderBy(x => x.Slot).ToList();

        JsonNode? Legacy(params string[] keys) => J.Find(R("modem.get_status"), keys) ?? J.Find(R("modem.get_info"), keys);
        Carrier ??= J.Str(Legacy("carrier", "operator"));
        NetType ??= J.Str(Legacy("network_type", "net_type"));
        if (shown is null)
        {
            Rsrp = Signal(Legacy("rsrp"));
            Rsrq = Signal(Legacy("rsrq"));
            Sinr = Signal(Legacy("sinr"));
        }
        Imei ??= J.Str(Legacy("imei"));
        Bars ??= BarsFor(Rsrp);

        var modem = Uplinks.FirstOrDefault(u => u.Name.StartsWith("modem", StringComparison.OrdinalIgnoreCase));
        CellConnected = modem?.Online ?? (net != null ? true : null);

        var traffic = R("modem.get_traffic_config");
        var limits = J.Objects(J.Path(traffic, "limit"));
        foreach (var t in J.Objects(J.Path(traffic, "traffic")))
        {
            if (J.Int(t["slot"]) is not { } slot) continue;
            var type = J.Int(t["type"]) ?? 0;
            var lim = limits.FirstOrDefault(l => J.Int(l["slot"]) == slot && (J.Int(l["type"]) ?? 0) == type);
            Usage.Add(new(slot, type, J.Dbl(t["traffic_total"]) ?? 0, J.Bool(lim?["enable"]) ?? false,
                J.Dbl(lim?["threshold"]), J.Int(lim?["day"]), t, lim));
        }
        Usage = Usage.OrderBy(u => u.Slot).ToList();

        Sms = J.Objects(J.Path(R("modem.get_sms_list"), "list")).Where(m => J.Str(m["name"]) != null)
            .Select(m => new SmsMessage(J.Str(m["name"])!, J.Int(m["slot"]) ?? 0, J.Str(m["phone_number"]) ?? "Unknown",
                J.Str(m["date"]) ?? "", J.Str(m["body"]) ?? "", (J.Int(m["status"]) ?? 0) is 0 or 1))
            .OrderByDescending(m => m.Date, StringComparer.Ordinal).ToList();

        if (R("modem.get_band_config") is JsonObject b)
        {
            int[] List(string k) => J.Ints(J.Path(b["band_list"], k)).ToArray();
            BandLock = new(J.Bool(b["band_enable"]) ?? false, J.Str(b["network_mode"]) ?? "AUTO",
                List("LTE"), List("NR-NSA"), List("NR-SA"));
        }
        if (hw?["band"] is JsonObject supported)
            foreach (var (k, v) in supported) SupportedBands[k] = J.Ints(v).ToArray();
    }

    void ParsePower(Func<string, JsonNode?> R)
    {
        // Dedicated power modules first, then the system status.
        string[] sources = ["mcu.get_status", "mcu.get_info", "battery.get_status", "power.get_status", "system.get_battery", "system.get_status"];
        JsonNode? Find(params string[] keys) => sources.Select(k => J.Find(R(k), keys)).FirstOrDefault(v => v != null);

        Battery = J.Int(Find("charge_percent", "battery_percent", "battery_level", "capacity", "percent", "battery", "soc", "charge"));
        Charging = J.Bool(Find("charging", "is_charging", "charge_status", "charging_status", "charger"));
        BatteryTemp = J.Dbl(Find("battery_temp", "bat_temp", "battery_temperature"));
        if (J.Path(R("system.get_status"), "system.mcu") is JsonObject mcu)
        {
            Battery = J.Int(mcu["charge_percent"]) ?? Battery;
            if (J.Int(mcu["charging_status"]) is { } cs) Charging = cs != 0;
            BatteryTemp = J.Dbl(mcu["temperature"]) ?? BatteryTemp;
        }
        if (Battery is < 0 or > 100) Battery = null;
    }

    void ParseClients(Func<string, JsonNode?> R)
    {
        Clients = J.Objects(J.Path(R("clients.get_list"), "clients")).Where(c => J.Str(c["mac"]) != null).Select(c =>
        {
            var mac = J.Str(c["mac"])!;
            return new Client(mac, J.Str(c["alias"]) ?? J.Str(c["name"]) ?? J.Str(c["vendor"]) ?? mac,
                J.Str(c["ip"]) ?? "", J.Str(c["iface"]) ?? "", J.Bool(c["online"]) ?? false,
                J.Dbl(c["rx"]) ?? 0, J.Dbl(c["tx"]) ?? 0, J.Dbl(c["total_rx"]) ?? 0, J.Dbl(c["total_tx"]) ?? 0, J.Str(c["vendor"]));
        }).OrderByDescending(c => c.Online).ThenByDescending(c => c.Rx + c.Tx).ThenBy(c => c.Name).ToList();

        var bw = R("black_white_list.get_config");
        AccessMode = J.Str(J.Path(bw, "mode")) ?? "black";
        Blocked = (J.Path(bw, "black_mac") as JsonArray)?.Select(J.Str).OfType<string>().Select(m => m.ToUpperInvariant()).ToHashSet() ?? [];
    }

    void ParseServices(Func<string, JsonNode?> R)
    {
        foreach (var dev in J.Objects(J.Path(R("wifi.get_config"), "res")))
            foreach (var i in J.Objects(dev["ifaces"]))
                if (J.Str(i["name"]) is { } name)
                    Wifi.Add(new(name, J.Str(dev["band"]) ?? "", J.Str(i["ssid"]) ?? name, J.Bool(i["enabled"]) ?? false,
                        J.Bool(i["guest"]) ?? false, J.Str(i["key"]) ?? "", J.Str(i["encryption"]) ?? "psk2"));

        AdGuard = J.Bool(J.Path(R("adguardhome.get_config"), "enabled"));
        AdGuardDns = J.Bool(J.Path(R("adguardhome.get_config"), "dns_enabled")) ?? false;
        Tailscale = J.Bool(J.Path(R("tailscale.get_config"), "enabled"));
        foreach (var t in J.Objects(J.Path(R("vpn-client.get_status"), "status_list")))
            if (J.Int(t["tunnel_id"]) is { } id)
                Tunnels.Add(new(id, J.Str(t["name"]) ?? $"Tunnel {id}", J.Bool(t["enabled"]) ?? false));

        foreach (var sv in J.Objects(J.Path(R("system.get_status"), "service")))
        {
            var label = J.Str(sv["name"]) switch
            {
                "wgclient" => "WireGuard client", "ovpnclient" => "OpenVPN client", "wgserver" => "WireGuard server",
                "ovpnserver" => "OpenVPN server", "tailscale" => "Tailscale", "zerotier" => "ZeroTier", "tor" => "Tor", _ => null,
            };
            if (label != null && (J.Int(sv["status"]) ?? 0) != 0) ActiveVpn.Add(label);
        }
    }
}
