import AppKit
import AVFoundation
import Carbon.HIToolbox
import Foundation
import ServiceManagement

// MARK: - Models

struct DataUsage: Identifiable, Hashable {
    var id: String { "\(slot)-\(type)" }
    let slot: Int
    let type: Int          // 0 = physical SIM, 1 = eSIM
    let total: Double      // bytes since last reset
    let capEnabled: Bool
    let capBytes: Double?
    let resetDay: Int?
    let raw: [String: Any]?      // router's traffic entry, echoed back on write
    let rawLimit: [String: Any]? // router's limit entry, echoed back on write

    static func == (a: DataUsage, b: DataUsage) -> Bool { a.id == b.id && a.total == b.total && a.capEnabled == b.capEnabled && a.capBytes == b.capBytes }
    func hash(into h: inout Hasher) { h.combine(id) }
    var fraction: Double? { capEnabled && (capBytes ?? 0) > 0 ? total / capBytes! : nil }
}

struct SMSMessage: Identifiable, Hashable {
    var id: String { name }
    var key: String { name + "|" + date }
    let name: String
    let slot: Int
    let from: String
    let date: String
    let body: String
    let incoming: Bool
}

struct BandConfig: Equatable {
    var enabled: Bool
    var mode: String          // AUTO / NR5G / LTE
    var lte: [Int]
    var nsa: [Int]
    var sa: [Int]
}

struct WifiIface: Identifiable, Hashable {
    var id: String { name }
    let name: String      // wifi2g / wifi5g / wifi6g / guest2g …
    let band: String
    let ssid: String
    let enabled: Bool
    let guest: Bool
    let key: String
    let encryption: String
}

struct VPNTunnel: Identifiable, Hashable {
    let id: Int
    let name: String
    let enabled: Bool
}

/// Feature data parsed from the extra RPC reads.
struct Extras {
    var usage: [DataUsage] = []
    var sms: [SMSMessage] = []
    var band: BandConfig?
    var supportedBands: [String: [Int]] = [:]
    var wifi: [WifiIface] = []
    var adguard: Bool?
    var adguardDNS = false
    var tailscale: Bool?
    var tunnels: [VPNTunnel] = []
    var accessMode = "black"
    var blocked: Set<String> = []
    var perSlotSignal: [Int: (rsrp: Double?, sinr: Double?, rat: String?)] = [:]

    static func parse(_ raw: [String: Any]) -> Extras {
        var e = Extras()
        let valid: (Any?) -> Double? = { v in J.dbl(v).flatMap { $0 <= -32000 ? nil : $0 } }

        // Data usage per SIM
        if let tc = raw["modem.get_traffic_config"] as? [String: Any] {
            let traffic = tc["traffic"] as? [[String: Any]] ?? []
            let limits = tc["limit"] as? [[String: Any]] ?? []
            e.usage = traffic.compactMap { t in
                guard let slot = J.int(t["slot"]) else { return nil }
                let type = J.int(t["type"]) ?? 0
                let lim = limits.first { J.int($0["slot"]) == slot && (J.int($0["type"]) ?? 0) == type }
                return DataUsage(slot: slot, type: type, total: J.dbl(t["traffic_total"]) ?? 0,
                                 capEnabled: J.bool(lim?["enable"]) ?? false, capBytes: J.dbl(lim?["threshold"]),
                                 resetDay: J.int(lim?["day"]), raw: t, rawLimit: lim)
            }.sorted { $0.slot < $1.slot }
        }

        // SMS
        if let list = J.path(raw["modem.get_sms_list"], "list") as? [[String: Any]] {
            e.sms = list.compactMap { m in
                guard let name = J.str(m["name"]) else { return nil }
                let status = J.int(m["status"]) ?? 0
                return SMSMessage(name: name, slot: J.int(m["slot"]) ?? 0, from: J.str(m["phone_number"]) ?? "Unknown",
                                  date: J.str(m["date"]) ?? "", body: J.str(m["body"]) ?? "", incoming: status == 0 || status == 1)
            }.sorted { $0.date > $1.date }
        }

        // Band lock
        if let b = raw["modem.get_band_config"] as? [String: Any] {
            let list = b["band_list"] as? [String: Any] ?? [:]
            let ints: (String) -> [Int] = { (list[$0] as? [Any])?.compactMap(J.int) ?? [] }
            e.band = BandConfig(enabled: J.bool(b["band_enable"]) ?? false, mode: J.str(b["network_mode"]) ?? "AUTO",
                                lte: ints("LTE"), nsa: ints("NR-NSA"), sa: ints("NR-SA"))
        }
        if let modem = (J.path(raw["modem.get_cellular_info"], "modems") as? [[String: Any]])?.first,
           let bands = modem["band"] as? [String: Any] {
            for (k, v) in bands { e.supportedBands[k] = (v as? [Any])?.compactMap(J.int) ?? [] }
        }

        // Wi-Fi interfaces (keys kept in memory only, for the QR code)
        if let res = J.path(raw["wifi.get_config"], "res") as? [[String: Any]] {
            for dev in res {
                let band = J.str(dev["band"]) ?? ""
                for i in (dev["ifaces"] as? [[String: Any]]) ?? [] {
                    guard let name = J.str(i["name"]) else { continue }
                    e.wifi.append(WifiIface(name: name, band: band, ssid: J.str(i["ssid"]) ?? name,
                                            enabled: J.bool(i["enabled"]) ?? false, guest: J.bool(i["guest"]) ?? false,
                                            key: J.str(i["key"]) ?? "", encryption: J.str(i["encryption"]) ?? "psk2"))
                }
            }
        }

        // Services
        if let a = raw["adguardhome.get_config"] as? [String: Any] {
            e.adguard = J.bool(a["enabled"]); e.adguardDNS = J.bool(a["dns_enabled"]) ?? false
        }
        e.tailscale = J.bool(J.path(raw["tailscale.get_config"], "enabled"))
        e.tunnels = ((J.path(raw["vpn-client.get_status"], "status_list") as? [[String: Any]]) ?? []).compactMap { t in
            guard let id = J.int(t["tunnel_id"]) else { return nil }
            return VPNTunnel(id: id, name: J.str(t["name"]) ?? "Tunnel \(id)", enabled: J.bool(t["enabled"]) ?? false)
        }

        // Access control
        if let bw = raw["black_white_list.get_config"] as? [String: Any] {
            e.accessMode = J.str(bw["mode"]) ?? "black"
            e.blocked = Set(((bw["black_mac"] as? [Any]) ?? []).compactMap(J.str).map { $0.uppercased() })
        }

        // Per-slot signal (both SIMs register at once)
        for entry in (J.path(raw["modem.get_signals"], "signals") as? [[String: Any]]) ?? [] {
            guard let slot = J.int(entry["slot"]), e.perSlotSignal[slot] == nil,
                  let first = (entry["signal"] as? [[String: Any]])?.min(by: { (J.int($0["ca"]) ?? 0) < (J.int($1["ca"]) ?? 0) }) else { continue }
            e.perSlotSignal[slot] = (valid(first["rsrp"]), valid(first["sinr"]), RAT.name(J.int(first["network_type"])))
        }
        return e
    }
}

// MARK: - Signal history log

struct LogPoint: Identifiable {
    var id: Date { t }
    let t: Date
    let slot: Int
    let rat: String
    let band: String
    let rsrp: Double?
    let sinr: Double?
    let down: Double
    let up: Double
    /// All connections, as "B20:-90:11|n78:-95:14" (band, RSRP, SINR). `rsrp` and `sinr` belong to the main one.
    var cells = ""

    /// Signal of one connection; of the main one if `band` is nil.
    func signal(_ band: String?) -> (rsrp: Double?, sinr: Double?) {
        guard let band else { return (rsrp, sinr) }
        for cell in cells.split(separator: "|") {
            let f = cell.split(separator: ":", omittingEmptySubsequences: false).map(String.init)
            if f.count == 3, f[0] == band { return (Double(f[1]), Double(f[2])) }
        }
        // Points from before all connections were logged hold only the main one, which comes first in `band`.
        let first = self.band.split(separator: "+").first.map(String.init)
        return cells.isEmpty && first == band ? (rsrp, sinr) : (nil, nil)
    }

    static func join(_ cells: [Cell]) -> String {
        let fmt: (Double?) -> String = { $0.map { String(format: "%.0f", $0) } ?? "" }
        return cells.map { "\($0.band):\(fmt($0.rsrp)):\(fmt($0.sinr))" }.joined(separator: "|")
    }
}

final class SignalLog {
    let url: URL
    private(set) var points: [LogPoint] = []

    init(dir: URL) {
        url = dir.appendingPathComponent("signal-log.csv")
        load()
    }

    private func load() {
        guard let text = try? String(contentsOf: url, encoding: .utf8) else { return }
        let cutoff = Date().addingTimeInterval(-7 * 86400)
        var keep: [String] = []
        for line in text.split(separator: "\n") {
            let f = line.split(separator: ",", omittingEmptySubsequences: false).map(String.init)
            guard f.count >= 8, let ts = Double(f[0]) else { continue }
            let t = Date(timeIntervalSince1970: ts)
            guard t > cutoff else { continue }
            keep.append(String(line))
            points.append(LogPoint(t: t, slot: Int(f[1]) ?? 0, rat: f[2], band: f[3], rsrp: Double(f[4]), sinr: Double(f[5]),
                                   down: Double(f[6]) ?? 0, up: Double(f[7]) ?? 0, cells: f.count > 8 ? f[8] : ""))
        }
        try? (keep.joined(separator: "\n") + (keep.isEmpty ? "" : "\n")).write(to: url, atomically: true, encoding: .utf8)
    }

    /// Synthetic six hours of history for screenshots.
    static func demo() -> SignalLog {
        let log = SignalLog(dir: URL(fileURLWithPath: "/nonexistent"))
        let now = Date()
        log.points = (0..<720).map { i in
            let t = now.addingTimeInterval(Double(i - 720) * 30)
            let x = Double(i)
            let slot = (300..<340).contains(i) ? 1 : 2
            let rsrp = (slot == 1 ? -104 : -90) + sin(x / 40) * 6 + sin(x / 7) * 2
            let sinr = (slot == 1 ? 6 : 15) + sin(x / 30) * 5
            let second = String(format: "n25:%.0f:%.0f", rsrp - 6 + sin(x / 12) * 2, sinr - 5)
            let cells = slot == 1 ? "" : String(format: "n41:%.0f:%.0f|", rsrp, sinr) + second
            return LogPoint(t: t, slot: slot, rat: slot == 1 ? "LTE" : "5G SA", band: slot == 1 ? "B4" : "n41+n25", rsrp: rsrp, sinr: sinr,
                            down: max(0, 600_000 + sin(x / 15) * 500_000), up: 80_000, cells: cells)
        }
        return log
    }

    func append(_ p: LogPoint) {
        if let last = points.last, p.t.timeIntervalSince(last.t) < 25 { return } // one point per ~30 s
        points.append(p)
        let fmt: (Double?) -> String = { $0.map { String(format: "%.0f", $0) } ?? "" }
        let line = "\(Int(p.t.timeIntervalSince1970)),\(p.slot),\(p.rat),\(p.band.replacingOccurrences(of: ",", with: "+")),\(fmt(p.rsrp)),\(fmt(p.sinr)),\(Int(p.down)),\(Int(p.up)),\(p.cells)\n"
        if let h = try? FileHandle(forWritingTo: url) {
            h.seekToEndOfFile(); h.write(Data(line.utf8)); try? h.close()
        } else {
            try? line.write(to: url, atomically: true, encoding: .utf8)
        }
    }
}

// MARK: - Speed test (runs from this Mac through the Mudi, against Cloudflare's public speed test)

struct SpeedResult: Codable, Identifiable {
    var id: Date { date }
    let date: Date
    let down: Double   // bits/s
    let up: Double     // bits/s
    let ping: Double   // ms
    let carrier: String?
}

enum SpeedTest {
    static let downBytes = 25_000_000
    static let upBytes = 8_000_000

    static func run(progress: @escaping @MainActor (String) -> Void) async throws -> (down: Double, up: Double, ping: Double) {
        let cfg = URLSessionConfiguration.ephemeral
        cfg.timeoutIntervalForRequest = 30
        cfg.requestCachePolicy = .reloadIgnoringLocalAndRemoteCacheData
        let session = URLSession(configuration: cfg)

        await progress("Measuring latency…")
        var pings: [Double] = []
        for _ in 0..<5 {
            let t0 = Date()
            _ = try await session.data(from: URL(string: "https://speed.cloudflare.com/__down?bytes=0")!)
            pings.append(Date().timeIntervalSince(t0) * 1000)
        }

        await progress("Testing download…")
        var t0 = Date()
        let (d, _) = try await session.data(from: URL(string: "https://speed.cloudflare.com/__down?bytes=\(downBytes)")!)
        let down = Double(d.count * 8) / Date().timeIntervalSince(t0)

        await progress("Testing upload…")
        var req = URLRequest(url: URL(string: "https://speed.cloudflare.com/__up")!)
        req.httpMethod = "POST"
        req.setValue("application/octet-stream", forHTTPHeaderField: "Content-Type")
        t0 = Date()
        _ = try await session.upload(for: req, from: Data(count: upBytes))
        let up = Double(upBytes * 8) / Date().timeIntervalSince(t0)
        return (down, up, pings.min() ?? 0)
    }
}

// MARK: - Battery estimate

struct BatteryEstimator {
    private var samples: [(t: Date, pct: Double, charging: Bool)] = []

    mutating func add(pct: Int?, charging: Bool?) {
        guard let pct, let charging else { return }
        let now = Date()
        if let last = samples.last, last.charging != charging { samples.removeAll() }
        samples.append((now, Double(pct), charging))
        samples.removeAll { now.timeIntervalSince($0.t) > 3600 }
    }

    /// Minutes until empty (discharging) or full (charging), from the last hour's trend.
    var minutesRemaining: (minutes: Double, charging: Bool)? {
        guard let first = samples.first, let last = samples.last,
              last.t.timeIntervalSince(first.t) > 600, abs(last.pct - first.pct) >= 2 else { return nil }
        let ratePerMin = (last.pct - first.pct) / (last.t.timeIntervalSince(first.t) / 60)
        if last.charging, ratePerMin > 0 { return ((100 - last.pct) / ratePerMin, true) }
        if !last.charging, ratePerMin < 0 { return (last.pct / -ratePerMin, false) }
        return nil
    }
}

// MARK: - Signal finder tone

/// Short beeps whose pitch rises with signal quality.
final class SignalTone {
    private let engine = AVAudioEngine()
    private var node: AVAudioSourceNode?
    private var phase = 0.0
    private var t = 0.0
    var frequency = 600.0
    private(set) var running = false

    func start() {
        guard !running else { return }
        let sr = engine.outputNode.outputFormat(forBus: 0).sampleRate
        let fmt = AVAudioFormat(standardFormatWithSampleRate: sr, channels: 1)!
        let n = AVAudioSourceNode(format: fmt) { [unowned self] _, _, frames, abl -> OSStatus in
            let buf = UnsafeMutableAudioBufferListPointer(abl)
            for f in 0..<Int(frames) {
                self.t += 1 / sr
                let beepOn = self.t.truncatingRemainder(dividingBy: 0.45) < 0.09
                self.phase += 2 * .pi * self.frequency / sr
                if self.phase > 2 * .pi { self.phase -= 2 * .pi }
                let v = Float(beepOn ? sin(self.phase) * 0.18 : 0)
                for b in buf { b.mData?.assumingMemoryBound(to: Float.self)[f] = v }
            }
            return noErr
        }
        engine.attach(n)
        engine.connect(n, to: engine.mainMixerNode, format: fmt)
        node = n
        try? engine.start()
        running = true
    }

    func stop() {
        guard running else { return }
        engine.stop()
        if let node { engine.detach(node) }
        node = nil
        running = false
    }

    func set(rsrp: Double?) {
        guard let r = rsrp else { return }
        let q = max(0, min(1, (r + 125) / 50))   // -125 dBm → 0, -75 dBm → 1
        frequency = 300 + q * 1100
    }
}

// MARK: - Global hotkey (⌥⌘M) that opens the menu bar popover

enum HotKey {
    nonisolated(unsafe) static var handler: (() -> Void)?
    nonisolated(unsafe) private static var ref: EventHotKeyRef?

    static func register() {
        guard ref == nil else { return }
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, _, _ in
            DispatchQueue.main.async { HotKey.handler?() }
            return noErr
        }, 1, &spec, nil, nil)
        let id = EventHotKeyID(signature: OSType(0x4D55_4449), id: 1)
        RegisterEventHotKey(UInt32(kVK_ANSI_M), UInt32(cmdKey | optionKey), id, GetApplicationEventTarget(), 0, &ref)
    }

    @MainActor static func clickStatusItem() {
        func find(_ v: NSView?) -> NSStatusBarButton? {
            guard let v else { return nil }
            if let b = v as? NSStatusBarButton { return b }
            for s in v.subviews { if let b = find(s) { return b } }
            return nil
        }
        for w in NSApp.windows where w.className.contains("StatusBar") {
            if let b = find(w.contentView) { b.performClick(nil); return }
        }
    }
}

// MARK: - Store: features and actions

extension RouterStore {
    var supportDir: URL { dumpURL.deletingLastPathComponent() }

    func setupMacFeatures() {
        signalLog = SignalLog(dir: supportDir)
        knownMACs = Set(UserDefaults.standard.stringArray(forKey: "knownMACs") ?? [])
        seenSMS = UserDefaults.standard.stringArray(forKey: "seenSMSIds").map { Set($0) }
        if let d = UserDefaults.standard.data(forKey: "speedResults"),
           let r = try? JSONDecoder().decode([SpeedResult].self, from: d) { speedResults = r }
        HotKey.handler = { [weak self] in if self?.hotkeyEnabled == true { HotKey.clickStatusItem() } }
        if hotkeyEnabled { HotKey.register() }
    }

    /// Runs after every successful poll: history log, alerts, battery trend.
    func afterRefresh(freshSignal: Bool) {
        let s = snap
        if freshSignal {
            let main = s.cells.first
            signalLog?.append(LogPoint(t: Date(), slot: s.activeSlot ?? 0, rat: s.netType ?? "", band: s.band ?? "",
                                       rsrp: main == nil ? s.rsrp : main?.rsrp, sinr: main == nil ? s.sinr : main?.sinr,
                                       down: s.downRate, up: s.upRate, cells: LogPoint.join(s.cells)))
        }
        battery.add(pct: s.battery, charging: s.charging)

        // Automatic SIM failover (a slot change we didn't ask for)
        if let slot = s.activeSlot {
            if let prev = lastActiveSlot, prev != slot, switchingTo == nil, recentManualSwitch == false {
                post("Mudi switched SIMs", "Now using SIM \(slot)\(s.carrier.map { " (\($0))" } ?? ""). It failed over automatically.")
            }
            lastActiveSlot = slot
        }

        // New devices
        let online = Set(s.clients.filter(\.online).map(\.mac))
        if !knownMACs.isEmpty {
            for mac in online.subtracting(knownMACs) {
                let c = s.clients.first { $0.mac == mac }
                if notifyNewDevices { post("New device on your Mudi", "\(c?.name ?? mac) joined\(c.map { " (\($0.ip))" } ?? "").") }
            }
        }
        let all = knownMACs.union(Set(s.clients.map(\.mac)))
        if all != knownMACs { knownMACs = all; UserDefaults.standard.set(Array(all), forKey: "knownMACs") }

        // New SMS
        if raw["modem.get_sms_list"] != nil {
            let incoming = s.extras.sms.filter(\.incoming)
            if let seen = seenSMS {
                for m in incoming.filter({ !seen.contains($0.key) }).prefix(3) {
                    post("SMS on SIM \(m.slot) from \(m.from)", String(m.body.prefix(140)))
                }
            }
            let keys = Set(incoming.map(\.key))
            if seenSMS != keys { seenSMS = keys }
        }

        // Data caps
        for u in s.extras.usage {
            guard let f = u.fraction else { continue }
            let level = f >= 1 ? 100 : f >= 0.8 ? 80 : 0
            let key = "cap-\(u.id)"
            if level > (capAlerted[key] ?? 0) {
                post("SIM \(u.slot) data \(level == 100 ? "cap reached" : "at 80%")",
                     "\(Fmt.bytes(u.total)) of \(Fmt.bytes(u.capBytes ?? 0)) used.")
            }
            capAlerted[key] = level
        }

        // Full charge
        if let b = s.battery, s.charging == true {
            if b >= 100 && !notifiedFull { post("Mudi fully charged", "Battery is at 100%."); notifiedFull = true }
        } else { notifiedFull = false }
    }

    // MARK: Writes

    private func write(_ module: String, _ fn: String, _ params: [String: Any], timeout: TimeInterval = 30,
                       success: String? = nil) async -> Bool {
        do {
            _ = try await clientCall(module, fn, params, timeout: timeout)
            if let success { actionMessage = success }
            await refreshNow()
            return true
        } catch {
            actionMessage = "Failed: \(error.localizedDescription)"
            return false
        }
    }

    func setWifi(_ iface: WifiIface, enabled: Bool) async {
        _ = await write("wifi", "set_config", ["iface_name": iface.name, "enabled": enabled],
                        success: "\(iface.ssid) \(enabled ? "on" : "off").")
    }

    func setBlocked(_ c: Client, _ block: Bool) async {
        _ = await write("black_white_list", "set_single_mac",
                        ["mode": snap.extras.accessMode, "operate": block ? "add" : "del", "mac": c.mac.uppercased()],
                        success: "\(c.name) \(block ? "blocked" : "unblocked").")
    }

    func rename(_ c: Client, to alias: String) async {
        _ = await write("clients", "set_info", ["mac": c.mac, "alias": alias, "class": ""], success: "Renamed to \(alias).")
    }

    func setAdGuard(_ on: Bool) async {
        var p: [String: Any] = ["enabled": on]
        if on { p["dns_enabled"] = snap.extras.adguardDNS }
        _ = await write("adguardhome", "set_config", p, success: "AdGuard Home \(on ? "on" : "off").")
    }

    func setTailscale(_ on: Bool) async {
        guard var cfg = (try? await clientCall("tailscale", "get_config", [:], timeout: 15)) as? [String: Any] else {
            actionMessage = "Failed: couldn't read the Tailscale settings."; return
        }
        cfg["enabled"] = on
        _ = await write("tailscale", "set_config", cfg, success: "Tailscale \(on ? "on" : "off").")
    }

    func setTunnel(_ t: VPNTunnel, _ on: Bool) async {
        _ = await write("vpn-client", "set_tunnel", ["enabled": on, "tunnel_id": t.id], success: "\(t.name) \(on ? "connected" : "stopped").")
    }

    func deleteSMS(_ m: SMSMessage) async {
        if await write("modem", "remove_sms", ["bus": modemBusValue, "name": m.name, "scope": 10], success: "Message deleted.") {
            snap.extras.sms.removeAll { $0.name == m.name }
        }
    }

    /// Mirrors GL's traffic dialog: echo the traffic entry, send a month-based limit.
    func setDataCap(_ u: DataUsage, enabled: Bool, gigabytes: Double, resetDay: Int) async {
        var limit: [String: Any] = ["enable": enabled, "slot": u.slot, "type": u.type]
        if let save = u.rawLimit?["save_to_flash"] { limit["save_to_flash"] = save }
        if enabled {
            limit["threshold"] = String(Int(gigabytes * 1_073_741_824))
            limit["unit"] = "GB"
            limit["reset_period"] = "month"
            limit["hour"] = "0"
            limit["day"] = String(resetDay)
        }
        let traffic: [String: Any] = u.raw ?? ["slot": u.slot, "type": u.type, "traffic_total": String(Int(u.total))]
        _ = await write("modem", "set_traffic_config",
                        ["bus": modemBusValue, "slot": u.slot, "type": u.type, "traffic": traffic, "limit": limit],
                        success: enabled ? "Cap set to \(Int(gigabytes)) GB on SIM \(u.slot)." : "Cap removed on SIM \(u.slot).")
    }

    /// Mirrors GL's band-lock dialog exactly (gl-sdk4-ui-cellular-detail · BandLockControls.handleApply).
    func applyBandConfig(_ c: BandConfig) async {
        let slot = snap.activeSlot ?? 1
        var p: [String: Any] = ["bus": modemBusValue, "slot": slot, "band_enable": c.enabled, "network_mode": c.mode]
        if c.enabled {
            p["band_list"] = ["LTE": c.lte, "NR-NSA": c.mode == "LTE" ? [] : c.nsa, "NR-SA": c.mode == "LTE" ? [] : c.sa]
        }
        _ = await write("modem", "set_band_config", p, success: c.enabled ? "Band lock applied." : "Band lock off (\(c.mode)).")
    }

    func setAutoFailover(_ on: Bool) async {
        let bus = modemBusValue
        guard var cfg = (try? await clientCall("modem", "get_slot_failover_config", ["bus": bus], timeout: 30)) as? [String: Any] else {
            actionMessage = "Failed: couldn't read the failover settings."; return
        }
        let current = J.int(cfg["current_sim"]) ?? (snap.activeSlot ?? 1)
        cfg["bus"] = bus
        cfg["enable_switch"] = on
        cfg["current_sim"] = current
        cfg["slot_priority"] = [current, current == 1 ? 2 : 1]
        _ = await write("modem", "set_slot_failover_config", cfg, success: "Auto-failover \(on ? "on" : "off").")
    }

    func runSpeedTest() async {
        guard speedStatus == nil else { return }
        speedStatus = "Starting…"
        do {
            let r = try await SpeedTest.run { [weak self] msg in self?.speedStatus = msg }
            let res = SpeedResult(date: Date(), down: r.down, up: r.up, ping: r.ping, carrier: snap.carrier)
            speedResults.insert(res, at: 0)
            speedResults = Array(speedResults.prefix(20))
            if let d = try? JSONEncoder().encode(speedResults) { UserDefaults.standard.set(d, forKey: "speedResults") }
            speedStatus = nil
        } catch {
            speedStatus = nil
            actionMessage = "Speed test failed: \(error.localizedDescription)"
        }
    }

    // MARK: Signal finder

    func setFinder(_ on: Bool) {
        finderTask?.cancel()
        finderActive = on
        finderSamples = []
        guard on else { tone.stop(); return }
        if finderToneOn { tone.start() }
        finderTask = Task { [weak self] in
            while !Task.isCancelled {
                guard let self else { return }
                if let cell = try? await self.clientCall("modem", "get_cell_info", ["bus": self.modemBusValue], timeout: 4) {
                    if Task.isCancelled { return }
                    let fresh = self.accept("modem.get_cell_info", cell)
                    self.reparse()
                    // A chosen connection can drop out for a moment; don't mix in readings of another one.
                    if fresh, self.shownBand == nil || self.snap.shownBand == self.shownBand {
                        self.finderSamples.append((Date(), self.snap.rsrp, self.snap.sinr))
                        if self.finderSamples.count > 90 { self.finderSamples.removeFirst() }
                        self.tone.set(rsrp: self.snap.rsrp)
                    }
                }
                try? await Task.sleep(for: .seconds(1))
            }
        }
    }

    func setFinderTone(_ on: Bool) {
        finderToneOn = on
        if on && finderActive { tone.start() } else { tone.stop() }
    }

    // MARK: Mac

    var launchAtLogin: Bool {
        get { SMAppService.mainApp.status == .enabled }
        set {
            do { if newValue { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() } }
            catch { actionMessage = "Login item: \(error.localizedDescription)" }
            loginItemTick += 1
        }
    }
}
