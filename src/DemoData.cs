using System.Text.Json.Nodes;

namespace MudiTray;

/// <summary>Sample data for --demo and --render.</summary>
static class DemoData
{
    const string Json = """
    {
      "system.get_info": {"board_info": {"model": "GL.iNet GL-E5800"}, "firmware_version": "4.10.4"},
      "system.get_status": {
        "system": {"uptime": 93784, "cpu": {"temperature": 52}, "load_average": [0.41, 0.36, 0.30], "memory_total": 1000000000,
                   "memory_free": 520000000, "memory_buff_cache": 120000000, "mcu": {"charge_percent": 78, "charging_status": 0, "temperature": 31}},
        "network": [{"interface": "modem_cpu", "online": true, "up": true}, {"interface": "wan", "online": false, "up": false},
                    {"interface": "wwan", "online": false, "up": false}, {"interface": "tethering", "online": false, "up": false}]},
      "modem.get_cell_info": {"bus": "cpu", "cell_id": "1A2B3C004", "network_type": 5, "slot": 2, "tac": "123400", "signal": [
        {"band": 41, "bandwidth": 100, "ca": 0, "network_type": 5, "pci": 412, "rsrp": -86, "rsrq": -11, "sinr": 18, "rssi": -32768, "strength": 4},
        {"band": 25, "bandwidth": 20, "ca": 1, "network_type": 5, "pci": 412, "rsrp": -92, "rsrq": -12, "sinr": 12, "rssi": -32768, "strength": 3}]},
      "modem.get_network_info": {"networks": [{"apn": "fast.t-mobile.com", "bus": "cpu", "carrier": "T-Mobile", "dl_bandwidth": "120MHz", "ipv4": {"ip": "100.64.12.34"}, "slot": "2"}]},
      "modem.get_sim_status": {"sims": [
        {"slot": 1, "carrier": "Verizon", "status": 6, "strength": 3, "technology": 4, "type": 0, "iccid": "89148000000000000001"},
        {"slot": 2, "carrier": "T-Mobile", "status": 6, "strength": 4, "technology": 5, "type": 1, "iccid": "89012600000000000002"}]},
      "modem.get_cellular_info": {"modems": [{"name": "RG650V-NA", "vendor": "Quectel", "slot_support_esim": [2],
        "imei": [{"slot": 1, "imei": "356938035643809"}, {"slot": 2, "imei": "356938035643817"}],
        "band": {"LTE": [2, 4, 5, 12, 13, 14, 25, 26, 30, 41, 48, 66, 71], "NR-NSA": [2, 5, 25, 41, 48, 66, 71, 77], "NR-SA": [2, 5, 25, 41, 48, 66, 71, 77]}}]},
      "modem.get_slot_failover_config": {"current_sim": 2, "enable_switch": true, "slot_priority": [2, 1]},
      "modem.get_band_config": {"band_enable": false, "network_mode": "AUTO"},
      "modem.get_traffic_config": {
        "traffic": [{"slot": 1, "type": 0, "traffic_total": "4509715660"}, {"slot": 2, "type": 1, "traffic_total": "44775034060"}],
        "limit": [{"slot": 1, "type": 0, "enable": false}, {"slot": 2, "type": 1, "enable": true, "threshold": "53687091200", "day": "1"}]},
      "modem.get_sms_list": {"list": [
        {"name": "sms1", "slot": 2, "phone_number": "T-Mobile", "date": "26-12-27 09:14:02", "status": 0, "body": "Your verification code is 482913. Don't share it with anyone."},
        {"name": "sms2", "slot": 2, "phone_number": "456", "date": "26-12-26 18:02:44", "status": 1, "body": "You've used 80% of your high-speed data for this cycle. Visit the app to add more."},
        {"name": "sms3", "slot": 1, "phone_number": "Verizon", "date": "26-12-24 11:30:10", "status": 1, "body": "Welcome! Your international travel pass is active for 24 hours."}]},
      "wifi.get_config": {"res": [
        {"band": "2G", "ifaces": [{"name": "wifi2g", "ssid": "Mudi7", "enabled": true, "guest": false, "key": "demo-password", "encryption": "psk2"},
                                  {"name": "guest2g", "ssid": "Mudi7-Guest", "enabled": true, "guest": true, "key": "guest-demo", "encryption": "psk2"}]},
        {"band": "5G", "ifaces": [{"name": "wifi5g", "ssid": "Mudi7", "enabled": true, "guest": false, "key": "demo-password", "encryption": "psk2"},
                                  {"name": "guest5g", "ssid": "Mudi7-Guest", "enabled": false, "guest": true, "key": "guest-demo", "encryption": "psk2"}]}]},
      "adguardhome.get_config": {"enabled": true, "dns_enabled": true},
      "tailscale.get_config": {"enabled": true},
      "vpn-client.get_status": {"status_list": [{"tunnel_id": 1, "name": "WireGuard · Home", "enabled": false}]},
      "black_white_list.get_config": {"mode": "black", "black_mac": ["AA:BB:CC:00:00:04"]},
      "clients.get_list": {"clients": [
        {"mac": "AA:BB:CC:00:00:01", "alias": "Surface Laptop", "ip": "192.168.8.152", "iface": "5G", "online": true, "rx": 2400000, "tx": 310000, "total_rx": 9e9, "total_tx": 1.2e9},
        {"mac": "AA:BB:CC:00:00:02", "name": "iPhone", "ip": "192.168.8.171", "iface": "5G", "online": true, "rx": 120000, "tx": 20000, "total_rx": 2e9, "total_tx": 3e8},
        {"mac": "AA:BB:CC:00:00:03", "name": "iPad", "ip": "192.168.8.180", "iface": "2.4G", "online": true, "rx": 40000, "tx": 6000, "total_rx": 1.4e10, "total_tx": 9e8},
        {"mac": "AA:BB:CC:00:00:04", "name": "Smart TV", "ip": "192.168.8.190", "iface": "2.4G", "online": true, "rx": 0, "tx": 0, "total_rx": 3e8, "total_tx": 1e7},
        {"mac": "AA:BB:CC:00:00:05", "name": "Kindle", "ip": "192.168.8.201", "iface": "2.4G", "online": false}]}
    }
    """;

    public static void Fill(RouterStore s)
    {
        foreach (var (k, v) in JsonNode.Parse(Json)!.AsObject()) { s.Raw[k] = v; s.Supported[k] = true; }
        var now = DateTime.UtcNow;
        for (var i = 0; i < 60; i++)
            s.History.Add(new(now.AddSeconds((i - 60) * 5), 4_500_000 + Math.Sin(i / 5.0) * 2_400_000, 600_000 + Math.Cos(i / 4.0) * 250_000));

        var log = new SignalLog(null);
        for (var i = 0; i < 720; i++)
        {
            var sim1 = i is >= 300 and < 340;
            var rsrp = (sim1 ? -104 : -90) + Math.Sin(i / 40.0) * 6 + Math.Sin(i / 7.0) * 2;
            var sinr = (sim1 ? 6 : 15) + Math.Sin(i / 30.0) * 5;
            var cells = sim1 ? "" : FormattableString.Invariant($"n41:{rsrp:0}:{sinr:0}|n25:{rsrp - 6 + Math.Sin(i / 12.0) * 2:0}:{sinr - 5:0}");
            log.Points.Add(new(now.AddSeconds((i - 720) * 30), sim1 ? 1 : 2, sim1 ? "LTE" : "5G SA", sim1 ? "B4" : "n41+n25", rsrp, sinr,
                Math.Max(0, 600_000 + Math.Sin(i / 15.0) * 500_000), 80_000, cells));
        }
        s.SetDemoLog(log);
        s.Settings.SpeedResults =
        [
            new(now.AddMinutes(-30), 312e6, 41e6, 38, "T-Mobile"),
            new(now.AddDays(-1), 187e6, 22e6, 44, "T-Mobile"),
            new(now.AddDays(-2), 64e6, 11e6, 52, "Verizon"),
        ];
    }
}
