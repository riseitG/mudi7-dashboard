import Charts
import CoreImage.CIFilterBuiltins
import SwiftUI

// MARK: - Cellular tab

struct CellularTab: View {
    @Environment(RouterStore.self) private var store
    var body: some View {
        VStack(spacing: 12) {
            if store.shows(.connection) { ConnectionCard() }
            if store.shows(.finder) { SignalFinderCard() }
            if store.shows(.history) { SignalHistoryCard() }
            if store.shows(.usage) { DataUsageCard() }
            if store.shows(.speedTest) { SpeedTestCard() }
            if store.shows(.failover) { FailoverCard() }
            if store.shows(.bandLock) { BandLockCard() }
            if ![AppSection.connection, .finder, .history, .usage, .speedTest, .failover, .bandLock].contains(where: { store.shows($0) }) {
                AllHidden()
            }
        }
    }
}

/// Chooses the connection for the signal finder and the history; the same choice as on the Overview tab.
struct ConnectionCard: View {
    @Environment(RouterStore.self) private var store

    /// The connections besides the main one: current ones, those in the last day's history, and the chosen one.
    private var others: [String] {
        let main = store.snap.cells.first?.band
        let cutoff = Date().addingTimeInterval(-86400)
        let logged = Set((store.signalLog?.points ?? []).filter { $0.t > cutoff }.map(\.cells))
            .flatMap { $0.split(separator: "|") }
            .compactMap { $0.split(separator: ":").first.map(String.init) }
        var out: [String] = []
        for b in store.snap.cells.dropFirst().map(\.band) + logged.sorted() + [store.shownBand].compactMap({ $0 })
        where (b != main || b == store.shownBand) && !out.contains(b) { out.append(b) }
        return out
    }

    var body: some View {
        let others = self.others
        if !others.isEmpty {
            Card(title: "Connection", icon: "antenna.radiowaves.left.and.right") {
                let picker = Picker("", selection: Binding(get: { store.shownBand }, set: { store.showBand($0) })) {
                    Text(store.snap.cells.first.map { "Main (\($0.band))" } ?? "Main").tag(String?.none)
                    ForEach(others, id: \.self) { Text($0).tag(String?.some($0)) }
                }
                .labelsHidden()
                if others.count < 5 { picker.pickerStyle(.segmented) } else { picker.pickerStyle(.menu) }
                if let wanted = store.shownBand, !store.snap.cells.contains(where: { $0.band == wanted }) {
                    Text("\(wanted) is not connected right now.").font(.caption).foregroundStyle(.orange)
                } else {
                    Text("Used for the signal finder and the signal history.").font(.caption).foregroundStyle(.secondary)
                }
            }
        }
    }
}

struct SignalFinderCard: View {
    @Environment(RouterStore.self) private var store
    var body: some View {
        let s = store.snap
        Card(title: "Signal finder", icon: "location.viewfinder") {
            if store.finderActive {
                HStack(alignment: .firstTextBaseline) {
                    Text(s.rsrp.map { String(format: "%.0f", $0) } ?? "—")
                        .font(.system(size: 44, weight: .bold, design: .rounded).monospacedDigit())
                        .foregroundStyle(rsrpColor(s.rsrp))
                        .contentTransition(.numericText())
                    Text(s.cells.count > 1 ? "dBm RSRP · \(s.shownBand ?? "")" : "dBm RSRP").foregroundStyle(.secondary)
                    Spacer()
                    VStack(alignment: .trailing) {
                        Text("SINR \(s.sinr.map { String(format: "%.0f", $0) } ?? "—") dB").monospacedDigit()
                        Text(s.band ?? "").font(.caption).foregroundStyle(.secondary)
                    }
                }
                Chart {
                    ForEach(Array(store.finderSamples.enumerated()), id: \.offset) { i, p in
                        if let r = p.rsrp {
                            LineMark(x: .value("t", i), y: .value("RSRP", r)).interpolationMethod(.monotone)
                        }
                    }
                }
                .chartXAxis(.hidden)
                .chartYScale(domain: .automatic(includesZero: false))
                .frame(height: 60)
                HStack {
                    Toggle("Tone", isOn: Binding(get: { store.finderToneOn }, set: { store.setFinderTone($0) }))
                        .toggleStyle(.checkbox)
                    Spacer()
                    Button("Stop") { store.setFinder(false) }
                }
                Text("Updates every second. Move the Mudi slowly; higher pitch = better signal.")
                    .font(.caption).foregroundStyle(.secondary)
            } else {
                Text("Live readout once a second, with a tone that rises as signal improves. Use it to find the best spot for the Mudi.")
                    .font(.callout).foregroundStyle(.secondary)
                Button("Start signal finder") { store.setFinder(true) }
                    .disabled(!store.reachable)
            }
        }
    }
}

func rsrpColor(_ r: Double?) -> Color {
    guard let r else { return .secondary }
    return r >= -90 ? .green : r >= -100 ? .yellow : r >= -110 ? .orange : .red
}

struct SignalHistoryCard: View {
    @Environment(RouterStore.self) private var store
    @State private var hours = 6
    @State private var metric = "RSRP"

    var body: some View {
        let cutoff = Date().addingTimeInterval(-Double(hours) * 3600)
        let pts = (store.signalLog?.points ?? []).filter { $0.t > cutoff }
        let band = store.shownBand
        let hasData = metric == "Speed" || pts.contains { metric == "SINR" ? $0.signal(band).sinr != nil : $0.signal(band).rsrp != nil }
        Card(title: "Signal history", icon: "chart.xyaxis.line") {
            HStack {
                Picker("", selection: $metric) { Text("RSRP").tag("RSRP"); Text("SINR").tag("SINR"); Text("Speed").tag("Speed") }
                    .pickerStyle(.segmented).labelsHidden().frame(width: 170)
                Spacer()
                Picker("", selection: $hours) { Text("1h").tag(1); Text("6h").tag(6); Text("24h").tag(24); Text("7d").tag(168) }
                    .labelsHidden().frame(width: 70)
            }
            if pts.count < 2 {
                Text("Collecting… one point every 30 s while MudiBar runs.").font(.caption).foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, minHeight: 60)
            } else if !hasData {
                Text("No \(metric) history for \(band ?? "the main connection") in this period yet. It fills up while MudiBar runs.")
                    .font(.caption).foregroundStyle(.secondary).frame(maxWidth: .infinity, minHeight: 60)
            } else {
                Chart {
                    ForEach(pts) { p in
                        switch metric {
                        case "SINR":
                            if let v = p.signal(band).sinr { LineMark(x: .value("t", p.t), y: .value("SINR", v), series: .value("s", "SIM \(p.slot)")).foregroundStyle(by: .value("SIM", "SIM \(p.slot)")) }
                        case "Speed":
                            AreaMark(x: .value("t", p.t), y: .value("Mbps", p.down * 8 / 1e6)).foregroundStyle(.blue.opacity(0.4))
                        default:
                            if let v = p.signal(band).rsrp { LineMark(x: .value("t", p.t), y: .value("RSRP", v), series: .value("s", "SIM \(p.slot)")).foregroundStyle(by: .value("SIM", "SIM \(p.slot)")) }
                        }
                    }
                }
                .chartYScale(domain: .automatic(includesZero: metric == "Speed"))
                .chartLegend(metric == "Speed" ? .hidden : .automatic)
                .frame(height: 110)
                let switches = zip(pts, pts.dropFirst()).filter { $0.slot != $1.slot }.count
                let rs = pts.compactMap { $0.signal(band).rsrp }
                HStack {
                    if !rs.isEmpty { Text("\(band ?? "Main connection") RSRP avg \(Int(rs.reduce(0, +) / Double(rs.count))) · worst \(Int(rs.min()!))") }
                    Spacer()
                    if switches > 0 { Text("\(switches) SIM switch\(switches == 1 ? "" : "es")").foregroundStyle(.orange) }
                }
                .font(.caption).foregroundStyle(.secondary)
            }
        }
    }
}

struct DataUsageCard: View {
    @Environment(RouterStore.self) private var store
    @State private var editing: DataUsage?
    @State private var gb = 50.0
    @State private var day = 1
    @State private var capOn = true

    var body: some View {
        let s = store.snap
        Card(title: "Data usage", icon: "chart.bar.fill") {
            if s.extras.usage.isEmpty { Text("No usage data yet.").font(.caption).foregroundStyle(.secondary) }
            ForEach(s.extras.usage) { u in
                let carrier = s.sims.first { $0.slot == u.slot }?.carrier ?? "SIM \(u.slot)"
                VStack(alignment: .leading, spacing: 4) {
                    HStack {
                        Text("SIM \(u.slot)").foregroundStyle(.secondary)
                        Text(carrier)
                        if u.type == 1 { Pill("eSIM", .gray) }
                        Spacer()
                        Text(Fmt.bytes(u.total)).monospacedDigit().fontWeight(.medium)
                        if let cap = u.capBytes, u.capEnabled { Text("/ \(Fmt.bytes(cap))").foregroundStyle(.secondary) }
                        Button { editing = u; capOn = u.capEnabled || true; gb = (u.capBytes ?? 50 * 1_073_741_824) / 1_073_741_824; day = u.resetDay ?? 1 } label: {
                            Image(systemName: "slider.horizontal.3")
                        }.buttonStyle(.borderless).help("Set a monthly cap")
                    }
                    .font(.callout)
                    if let f = u.fraction {
                        ProgressView(value: min(f, 1)).tint(f >= 1 ? .red : f >= 0.8 ? .orange : .green)
                        Text("Resets on day \(u.resetDay ?? 1) of each month").font(.caption2).foregroundStyle(.tertiary)
                    }
                }
            }
            if let u = editing {
                Divider()
                Toggle("Monthly cap on SIM \(u.slot)", isOn: $capOn)
                if capOn {
                    HStack { Text("Cap"); Spacer(); TextField("", value: $gb, format: .number).frame(width: 60).textFieldStyle(.roundedBorder); Text("GB") }
                    Stepper("Resets on day \(day)", value: $day, in: 1...28)
                }
                Text("The Mudi enforces this cap itself; MudiBar also alerts you at 80% and 100%.").font(.caption2).foregroundStyle(.secondary)
                HStack {
                    Button("Cancel") { editing = nil }
                    Spacer()
                    Button("Save") { let e = u; editing = nil; Task { await store.setDataCap(e, enabled: capOn, gigabytes: gb, resetDay: day) } }
                        .keyboardShortcut(.defaultAction)
                }
            }
        }
    }
}

struct SpeedTestCard: View {
    @Environment(RouterStore.self) private var store
    @State private var confirm = false
    var body: some View {
        Card(title: "Speed test", icon: "gauge.with.dots.needle.67percent") {
            if let st = store.speedStatus {
                HStack { ProgressView().controlSize(.small); Text(st).foregroundStyle(.secondary) }
            } else {
                Button("Run speed test") { confirm = true }
            }
            if let last = store.speedResults.first {
                HStack(spacing: 14) {
                    Label(Fmt.bps(last.down), systemImage: "arrow.down").foregroundStyle(.blue)
                    Label(Fmt.bps(last.up), systemImage: "arrow.up").foregroundStyle(.green)
                    Label("\(Int(last.ping)) ms", systemImage: "timer").foregroundStyle(.secondary)
                }
                .font(.callout.monospacedDigit().weight(.medium))
                ForEach(store.speedResults.dropFirst().prefix(4)) { r in
                    HStack {
                        Text(r.date, format: .dateTime.month().day().hour().minute()).foregroundStyle(.secondary)
                        Text(r.carrier ?? "").foregroundStyle(.tertiary)
                        Spacer()
                        Text("↓\(Fmt.bps(r.down))  ↑\(Fmt.bps(r.up))  \(Int(r.ping))ms").monospacedDigit()
                    }
                    .font(.caption)
                }
            }
        }
        .confirmationDialog("Run a speed test?", isPresented: $confirm) {
            Button("Run test") { Task { await store.runSpeedTest() } }
        } message: {
            Text("Uses about 33 MB of cellular data. Runs from this Mac through the Mudi, against Cloudflare's public speed test.")
        }
    }
}

struct FailoverCard: View {
    @Environment(RouterStore.self) private var store
    var body: some View {
        let s = store.snap
        Card(title: "SIM failover", icon: "arrow.triangle.swap") {
            Toggle("Auto-switch SIM when the active one loses internet",
                   isOn: Binding(get: { s.autoFailover ?? false }, set: { v in Task { await store.setAutoFailover(v) } }))
                .disabled(s.autoFailover == nil)
            Text("Preferred SIM: \(s.selectedSlot.map { "SIM \($0)" } ?? "—"). Change it with Switch on the Overview tab. You get a notification whenever the Mudi fails over on its own.")
                .font(.caption).foregroundStyle(.secondary)
        }
    }
}

struct BandLockCard: View {
    @Environment(RouterStore.self) private var store
    @State private var draft: BandConfig?
    @State private var confirm = false
    @State private var expanded = false

    var body: some View {
        let s = store.snap
        Card(title: "Band lock · SIM \(s.activeSlot ?? 1)", icon: "antenna.radiowaves.left.and.right") {
            if let current = s.extras.band {
                let d = draft ?? current
                HStack {
                    Text(current.enabled ? "Locked: \(summary(current))" : "Auto (all bands) · \(modeName(current.mode))")
                        .font(.callout)
                    Spacer()
                    Button(expanded ? "Done" : "Edit") { expanded.toggle(); if expanded { draft = current } else { draft = nil } }
                }
                if expanded {
                    Picker("Network", selection: Binding(get: { d.mode }, set: { var x = d; x.mode = $0; draft = x })) {
                        Text("Auto").tag("AUTO"); Text("5G").tag("NR5G"); Text("4G").tag("LTE")
                    }.pickerStyle(.segmented)
                    Toggle("Lock to selected bands", isOn: Binding(get: { d.enabled }, set: { v in
                        var x = d; x.enabled = v
                        if v && x.lte.isEmpty && x.nsa.isEmpty && x.sa.isEmpty {   // like GL: start from everything supported
                            x.lte = s.extras.supportedBands["LTE"] ?? []; x.nsa = s.extras.supportedBands["NR-NSA"] ?? []; x.sa = s.extras.supportedBands["NR-SA"] ?? []
                        }
                        draft = x
                    }))
                    if d.enabled {
                        BandGroup(title: "LTE", prefix: "B", all: s.extras.supportedBands["LTE"] ?? [], selected: d.lte) { var x = d; x.lte = $0; draft = x }
                        if d.mode != "LTE" {
                            BandGroup(title: "5G NSA", prefix: "n", all: s.extras.supportedBands["NR-NSA"] ?? [], selected: d.nsa) { var x = d; x.nsa = $0; draft = x }
                            BandGroup(title: "5G SA", prefix: "n", all: s.extras.supportedBands["NR-SA"] ?? [], selected: d.sa) { var x = d; x.sa = $0; draft = x }
                        }
                    }
                    if let problem = validate(d) {
                        Label(problem, systemImage: "exclamationmark.triangle").font(.caption).foregroundStyle(.orange)
                    }
                    HStack {
                        Button("Revert") { draft = current }.disabled(d == current)
                        Spacer()
                        Button("Apply…") { confirm = true }.disabled(d == current || validate(d) != nil)
                    }
                }
            } else {
                Text("Band settings not available yet.").font(.caption).foregroundStyle(.secondary)
            }
        }
        .confirmationDialog("Apply band settings to SIM \(s.activeSlot ?? 1)?", isPresented: $confirm) {
            Button("Apply") {
                if let d = draft { Task { await store.applyBandConfig(d); expanded = false; draft = nil } }
            }
        } message: {
            Text("The modem re-registers, so internet drops briefly. If the locked bands aren't available where you are, the Mudi won't connect until you set it back to Auto.")
        }
    }

    private func modeName(_ m: String) -> String { m == "NR5G" ? "5G only" : m == "LTE" ? "4G only" : "Auto" }
    private func summary(_ c: BandConfig) -> String {
        var parts: [String] = []
        if !c.lte.isEmpty { parts.append("LTE " + c.lte.map { "B\($0)" }.joined(separator: ",")) }
        if !c.sa.isEmpty { parts.append("SA " + c.sa.map { "n\($0)" }.joined(separator: ",")) }
        if !c.nsa.isEmpty { parts.append("NSA " + c.nsa.map { "n\($0)" }.joined(separator: ",")) }
        return parts.joined(separator: " · ")
    }

    /// GL's rule (BandLockControls.bandsWarning): keep an LTE band, unless it's SA-only.
    private func validate(_ c: BandConfig) -> String? {
        guard c.enabled else { return nil }
        if c.mode == "LTE" { return c.lte.isEmpty ? "Pick at least one LTE band." : nil }
        if c.mode == "NR5G" { return (c.nsa.isEmpty && c.sa.isEmpty) ? "Pick at least one 5G band." : nil }
        if !c.lte.isEmpty { return nil }
        if !c.sa.isEmpty && c.nsa.isEmpty { return nil }
        return "5G NSA needs at least one LTE anchor band."
    }
}

struct BandGroup: View {
    let title: String
    let prefix: String
    let all: [Int]
    let selected: [Int]
    let onChange: ([Int]) -> Void
    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack {
                Text(title).font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                Spacer()
                Button(selected.count == all.count ? "None" : "All") { onChange(selected.count == all.count ? [] : all) }
                    .buttonStyle(.borderless).font(.caption)
            }
            FlowLayout(spacing: 4) {
                ForEach(all, id: \.self) { b in
                    let on = selected.contains(b)
                    Button("\(prefix)\(b)") { onChange(on ? selected.filter { $0 != b } : (selected + [b]).sorted()) }
                        .buttonStyle(.plain)
                        .font(.caption.monospacedDigit())
                        .padding(.horizontal, 6).padding(.vertical, 2)
                        .background(on ? Color.accentColor.opacity(0.85) : Color.secondary.opacity(0.15), in: Capsule())
                        .foregroundStyle(on ? .white : .primary)
                }
            }
        }
    }
}

struct FlowLayout: Layout {
    var spacing: CGFloat = 4
    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let w = proposal.width ?? 320
        var x: CGFloat = 0, y: CGFloat = 0, rowH: CGFloat = 0
        for v in subviews {
            let s = v.sizeThatFits(.unspecified)
            if x + s.width > w, x > 0 { x = 0; y += rowH + spacing; rowH = 0 }
            x += s.width + spacing; rowH = max(rowH, s.height)
        }
        return CGSize(width: w, height: y + rowH)
    }
    func placeSubviews(in b: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var x = b.minX, y = b.minY, rowH: CGFloat = 0
        for v in subviews {
            let s = v.sizeThatFits(.unspecified)
            if x + s.width > b.maxX, x > b.minX { x = b.minX; y += rowH + spacing; rowH = 0 }
            v.place(at: CGPoint(x: x, y: y), proposal: ProposedViewSize(s))
            x += s.width + spacing; rowH = max(rowH, s.height)
        }
    }
}

// MARK: - SMS tab

struct SMSTab: View {
    @Environment(RouterStore.self) private var store
    @State private var open: String?
    @State private var confirmDelete: SMSMessage?

    var body: some View {
        let list = store.snap.extras.sms
        VStack(alignment: .leading, spacing: 8) {
            if list.isEmpty {
                Text(store.supported["modem.get_sms_list"] == false ? "SMS isn't supported on this firmware." : "No messages.")
                    .foregroundStyle(.secondary).frame(maxWidth: .infinity).padding(.top, 30)
            }
            ForEach(list) { m in
                VStack(alignment: .leading, spacing: 4) {
                    HStack {
                        Image(systemName: m.incoming ? "arrow.down.message" : "arrow.up.message").foregroundStyle(.secondary)
                        Text(m.from).font(.callout.weight(.medium)).lineLimit(1)
                        Pill("SIM \(m.slot)", .gray)
                        Spacer()
                        Text(m.date).font(.caption2).foregroundStyle(.secondary)
                    }
                    Text(m.body).font(.callout).lineLimit(open == m.name ? nil : 2).textSelection(.enabled)
                    if open == m.name {
                        HStack {
                            Button("Copy") { NSPasteboard.general.clearContents(); NSPasteboard.general.setString(m.body, forType: .string) }
                            if let code = SMSCode.find(in: m.body) {
                                Button("Copy code \(code)") { NSPasteboard.general.clearContents(); NSPasteboard.general.setString(code, forType: .string) }
                            }
                            Spacer()
                            Button("Delete", role: .destructive) { confirmDelete = m }
                        }
                        .controlSize(.small)
                    }
                }
                .padding(8)
                .background(.quaternary.opacity(open == m.name ? 0.6 : 0.3), in: RoundedRectangle(cornerRadius: 8))
                .contentShape(Rectangle())
                .onTapGesture { withAnimation(.snappy) { open = open == m.name ? nil : m.name } }
            }
        }
        .confirmationDialog("Delete this message?", isPresented: Binding(get: { confirmDelete != nil }, set: { if !$0 { confirmDelete = nil } }),
                            presenting: confirmDelete) { m in
            Button("Delete", role: .destructive) { Task { await store.deleteSMS(m) } }
        } message: { _ in Text("It's removed from the Mudi and can't be recovered.") }
    }
}

enum SMSCode {
    static func find(in text: String) -> String? {
        guard let re = try? NSRegularExpression(pattern: "\\b\\d{4,8}\\b"),
              let m = re.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)),
              let r = Range(m.range, in: text) else { return nil }
        return String(text[r])
    }
}

// MARK: - Wi-Fi & services (Overview)

struct WifiServicesCard: View {
    @Environment(RouterStore.self) private var store
    @State private var qrFor: WifiIface?
    @State private var turnOff: WifiIface?

    var body: some View {
        let e = store.snap.extras
        Card(title: "Wi-Fi & services", icon: "wifi") {
            ForEach(e.wifi) { w in
                HStack {
                    Image(systemName: w.guest ? "person.2.wave.2" : "wifi").foregroundStyle(w.enabled ? .blue : .secondary).frame(width: 18)
                    VStack(alignment: .leading, spacing: 0) {
                        Text(w.ssid).lineLimit(1)
                        Text("\(w.band)\(w.guest ? " · Guest" : "")").font(.caption2).foregroundStyle(.secondary)
                    }
                    Spacer()
                    if w.enabled && !w.key.isEmpty {
                        Button { qrFor = qrFor == w ? nil : w } label: { Image(systemName: "qrcode") }
                            .buttonStyle(.borderless).help("Show join QR code")
                    }
                    Toggle("", isOn: Binding(get: { w.enabled }, set: { v in
                        // This Mac may itself be connected through the network being switched off.
                        if v { Task { await store.setWifi(w, enabled: true) } } else { turnOff = w }
                    }))
                        .toggleStyle(.switch).controlSize(.mini).labelsHidden()
                }
                .font(.callout)
                if qrFor == w {
                    HStack {
                        Spacer()
                        VStack(spacing: 4) {
                            if let img = WifiQR.image(for: w) {
                                Image(nsImage: img).interpolation(.none).resizable().frame(width: 150, height: 150)
                            }
                            Text("Scan with a phone camera to join \(w.ssid)").font(.caption2).foregroundStyle(.secondary)
                        }
                        Spacer()
                    }
                }
            }
            if !e.wifi.isEmpty { Divider() }
            if let a = e.adguard {
                ServiceToggle(name: "AdGuard Home", icon: "shield.lefthalf.filled", on: a) { v in await store.setAdGuard(v) }
            }
            if let t = e.tailscale {
                ServiceToggle(name: "Tailscale", icon: "point.3.connected.trianglepath.dotted", on: t) { v in await store.setTailscale(v) }
            }
            ForEach(e.tunnels) { t in
                ServiceToggle(name: t.name, icon: "lock.shield", on: t.enabled) { v in await store.setTunnel(t, v) }
            }
            if e.tunnels.isEmpty && store.supported["vpn-client.get_status"] == true {
                Text("No VPN client profiles configured on the Mudi.").font(.caption2).foregroundStyle(.tertiary)
            }
        }
        .confirmationDialog("Turn off \(turnOff?.ssid ?? "") (\(turnOff?.band ?? ""))?",
                            isPresented: Binding(get: { turnOff != nil }, set: { if !$0 { turnOff = nil } }),
                            presenting: turnOff) { w in
            Button("Turn off", role: .destructive) { Task { await store.setWifi(w, enabled: false) } }
        } message: { _ in
            Text("Every device on this network is disconnected. If this Mac uses it too, you need another way to reach the Mudi to turn it back on.")
        }
    }
}

struct ServiceToggle: View {
    let name: String
    let icon: String
    let on: Bool
    let set: (Bool) async -> Void
    @State private var busy = false
    var body: some View {
        HStack {
            Image(systemName: icon).foregroundStyle(on ? .green : .secondary).frame(width: 18)
            Text(name)
            Spacer()
            if busy { ProgressView().controlSize(.mini) }
            Toggle("", isOn: Binding(get: { on }, set: { v in busy = true; Task { await set(v); busy = false } }))
                .toggleStyle(.switch).controlSize(.mini).labelsHidden().disabled(busy)
        }
        .font(.callout)
    }
}

enum WifiQR {
    static func image(for w: WifiIface) -> NSImage? {
        let esc: (String) -> String = { $0.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: ";", with: "\\;")
            .replacingOccurrences(of: ",", with: "\\,").replacingOccurrences(of: ":", with: "\\:") }
        let type = w.encryption == "none" ? "nopass" : "WPA"
        let payload = "WIFI:T:\(type);S:\(esc(w.ssid));P:\(esc(w.key));;"
        let f = CIFilter.qrCodeGenerator()
        f.message = Data(payload.utf8)
        f.correctionLevel = "M"
        guard let out = f.outputImage?.transformed(by: CGAffineTransform(scaleX: 6, y: 6)) else { return nil }
        let rep = NSCIImageRep(ciImage: out)
        let img = NSImage(size: rep.size)
        img.addRepresentation(rep)
        return img
    }
}

// MARK: - Device actions

struct ClientActions: View {
    let c: Client
    @Environment(RouterStore.self) private var store
    @State private var renaming = false
    @State private var name = ""
    @State private var confirmBlock = false

    var body: some View {
        let blocked = store.snap.extras.blocked.contains(c.mac.uppercased())
        VStack(alignment: .leading, spacing: 6) {
            if renaming {
                HStack {
                    TextField("Name", text: $name).textFieldStyle(.roundedBorder).onSubmit(save)
                    Button("Save", action: save).disabled(name.isEmpty)
                    Button("Cancel") { renaming = false }
                }
            } else {
                HStack {
                    Button("Rename") { name = c.name; renaming = true }
                    Button(blocked ? "Unblock" : "Block internet") { if blocked { Task { await store.setBlocked(c, false) } } else { confirmBlock = true } }
                    if blocked { Pill("Blocked", .red) }
                }
            }
        }
        .controlSize(.small)
        .confirmationDialog("Block \(c.name)?", isPresented: $confirmBlock) {
            Button("Block", role: .destructive) { Task { await store.setBlocked(c, true) } }
        } message: { Text("It stays connected to Wi-Fi but can't reach the internet until you unblock it.") }
    }

    private func save() {
        let n = name.trimmingCharacters(in: .whitespaces)
        guard !n.isEmpty else { return }
        renaming = false
        Task { await store.rename(c, to: n) }
    }
}
