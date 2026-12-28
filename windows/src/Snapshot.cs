using System.Text.Json.Nodes;

namespace MudiTray;

public record Client(string Mac, string Name, string Ip, bool Online, double Rx, double Tx);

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

/// <summary>One radio connection to a cell. With carrier aggregation or 5G NSA there are several at once.</summary>
public record Cell(string Band, double? Rsrp, int? Bars);

/// <summary>Radio technology codes, as mapped in GL's own admin UI.</summary>
public static class Rat
{
    public static string? Name(int? code) => code switch
    {
        2 => "2G", 3 => "3G", 4 => "LTE", 41 => "LTE-A", 5 => "5G SA", 51 => "5G NSA", _ => null,
    };
    public static bool IsNR(int? code) => code is 5 or 51;
}

/// <summary>Everything the icon and the notifications use, derived from the raw RPC results.</summary>
public sealed class Snapshot
{
    public string? Carrier, NetType;
    /// <summary>The main connection comes first.</summary>
    public List<Cell> Cells = [];
    /// <summary>The connection that Rsrp and Bars belong to.</summary>
    public string? ShownBand;
    public double? Rsrp;
    public int? Bars, ActiveSlot;

    public int? Battery;
    public bool? Charging;

    public List<Uplink> Uplinks = [];
    public List<Client> Clients = [];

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
        foreach (var n in J.Objects(J.Path(R("system.get_status"), "network")))
            if (J.Str(n["interface"]) is { } name && !name.EndsWith('6'))
                s.Uplinks.Add(new(name, (J.Bool(n["up"]) ?? true) && (J.Bool(n["online"]) ?? false)));
        s.ParseCellular(R, band);
        s.ParsePower(R);
        s.Clients = J.Objects(J.Path(R("clients.get_list"), "clients")).Where(c => J.Str(c["mac"]) != null).Select(c =>
        {
            var mac = J.Str(c["mac"])!;
            return new Client(mac, J.Str(c["alias"]) ?? J.Str(c["name"]) ?? J.Str(c["vendor"]) ?? mac,
                J.Str(c["ip"]) ?? "", J.Bool(c["online"]) ?? false, J.Dbl(c["rx"]) ?? 0, J.Dbl(c["tx"]) ?? 0);
        }).ToList();
        return s;
    }

    /// <summary>
    /// Firmware 4.10 (Mudi 7) splits this across get_cell_info, get_network_info and get_sim_status;
    /// older firmware used get_status/get_info, kept as a fallback.
    /// </summary>
    void ParseCellular(Func<string, JsonNode?> R, string? wanted)
    {
        var cell = R("modem.get_cell_info") as JsonObject;
        var net = J.Objects(J.Path(R("modem.get_network_info"), "networks")).FirstOrDefault();
        ActiveSlot = J.Int(net?["slot"]) ?? J.Int(cell?["slot"]);
        var sim = J.Objects(J.Path(R("modem.get_sim_status"), "sims")).FirstOrDefault(x => J.Int(x["slot"]) == ActiveSlot);
        var signals = J.Objects(cell?["signal"]).OrderBy(x => J.Int(x["ca"]) ?? 0).ToList();
        var rat = J.Int(cell?["network_type"]) ?? J.Int(signals.FirstOrDefault()?["network_type"]) ?? J.Int(sim?["technology"]);

        Carrier = J.Str(net?["carrier"]) ?? J.Str(sim?["carrier"]);
        NetType = Rat.Name(rat);
        foreach (var x in signals)
        {
            if (J.Str(x["band"]) is not { } number) continue;
            var label = (Rat.IsNR(J.Int(x["network_type"]) ?? rat) ? "n" : "B") + number;
            var same = Cells.Count(c => c.Band == label || c.Band.StartsWith(label + " #"));   // two carriers in one band
            var rsrp = Signal(x["rsrp"]);
            Cells.Add(new(same == 0 ? label : $"{label} #{same + 1}", rsrp,
                J.Int(x["strength"]) is { } st ? Math.Clamp(st, 0, 4) : BarsFor(rsrp)));
        }
        var shown = Cells.FirstOrDefault(c => c.Band == wanted) ?? Cells.FirstOrDefault();
        ShownBand = shown?.Band;
        Rsrp = shown?.Rsrp;
        Bars = shown?.Bars ?? (J.Int(sim?["strength"]) is { } strength ? Math.Clamp(strength, 0, 4) : null);

        JsonNode? Legacy(params string[] keys) => J.Find(R("modem.get_status"), keys) ?? J.Find(R("modem.get_info"), keys);
        Carrier ??= J.Str(Legacy("carrier", "operator"));
        NetType ??= J.Str(Legacy("network_type", "net_type"));
        if (shown is null) Rsrp = Signal(Legacy("rsrp"));
        Bars ??= BarsFor(Rsrp);
    }

    void ParsePower(Func<string, JsonNode?> R)
    {
        // Dedicated power modules first, then the system status.
        string[] sources = ["mcu.get_status", "mcu.get_info", "battery.get_status", "power.get_status", "system.get_battery", "system.get_status"];
        JsonNode? Find(params string[] keys) => sources.Select(k => J.Find(R(k), keys)).FirstOrDefault(v => v != null);

        Battery = J.Int(Find("charge_percent", "battery_percent", "battery_level", "capacity", "percent", "battery", "soc", "charge"));
        Charging = J.Bool(Find("charging", "is_charging", "charge_status", "charging_status", "charger"));
        if (J.Path(R("system.get_status"), "system.mcu") is JsonObject mcu)
        {
            Battery = J.Int(mcu["charge_percent"]) ?? Battery;
            if (J.Int(mcu["charging_status"]) is { } cs) Charging = cs != 0;
        }
        if (Battery is < 0 or > 100) Battery = null;
    }
}
