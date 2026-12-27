import SwiftUI

import AppKit

@main
enum Entry {
    static func main() {
        if let i = CommandLine.arguments.firstIndex(of: "--render"), i + 1 < CommandLine.arguments.count {
            MainActor.assumeIsolated { Renderer.render(to: CommandLine.arguments[i + 1]) }
        } else {
            MudiBarApp.main()
        }
    }
}

@MainActor
enum Renderer {
    static func render(to path: String) {
        _ = NSApplication.shared
        let store = RouterStore(demo: true)
        if let dump = ProcessInfo.processInfo.environment["MUDI_DUMP"],
           let d = try? Data(contentsOf: URL(fileURLWithPath: dump)),
           let obj = try? JSONSerialization.jsonObject(with: d) as? [String: Any] {
            store.raw = obj.filter { !$0.key.hasPrefix("_") }
            store.reparse()
        }
        let tall = ProcessInfo.processInfo.environment["MUDI_TALL"] != nil
        for (n, tab) in Tab.allCases.enumerated() { shoot(store, tab, tall ? 1500 : 470, path, "\(n)") }
        store.sectionChoices = [:]
        shoot(store, .overview, 660, path, "compact")
    }

    private static func shoot(_ store: RouterStore, _ tab: Tab, _ height: CGFloat, _ path: String, _ name: String) {
        PopoverView.fixedHeight = height
        let view = PopoverView(initialTab: tab).environment(store).background(Color(nsColor: .windowBackgroundColor))
        let host = NSHostingView(rootView: view)
        host.frame = NSRect(x: 0, y: 0, width: 400, height: height + 170)
        let win = NSWindow(contentRect: host.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        win.contentView = host
        win.appearance = NSAppearance(named: .aqua)
        host.layoutSubtreeIfNeeded()
        RunLoop.main.run(until: Date().addingTimeInterval(0.6))
        if let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) {
            host.cacheDisplay(in: host.bounds, to: rep)
            try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path.replacingOccurrences(of: ".png", with: "-\(name).png")))
        }
    }
}

struct MudiBarApp: App {
    @State private var store = RouterStore()

    var body: some Scene {
        MenuBarExtra {
            PopoverView()
                .environment(store)
        } label: {
            MenuBarLabel(store: store)
        }
        .menuBarExtraStyle(.window)
    }
}

struct MenuBarLabel: View {
    let store: RouterStore

    var body: some View {
        let s = store.snap
        let ok = store.reachable && store.error == nil
        HStack(spacing: 3) {
            if !ok {
                Image(systemName: store.reachable ? "exclamationmark.triangle" : "antenna.radiowaves.left.and.right.slash")
            } else if s.uplinks.first(where: \.online)?.name.lowercased().contains("wwan") == true {
                Image(systemName: "wifi")
            } else {
                Image(systemName: "cellularbars", variableValue: Double(s.bars ?? 0) / 4.0)
            }
            Text(labelText)
                .monospacedDigit()
        }
    }

    private var labelText: String {
        let s = store.snap
        guard store.reachable, store.error == nil else { return store.reachable ? "Mudi" : "" }
        var parts: [String] = []
        if store.showTypeInBar, let t = s.netType { parts.append(shortType(t)) }
        if store.showRateInBar { parts.append("↓" + Fmt.rate(s.downRate)) }
        if store.showBatteryInBar, let b = s.battery { parts.append("\(b)%" + (s.charging == true ? "⚡︎" : "")) }
        return parts.joined(separator: " ")
    }

    private func shortType(_ t: String) -> String {
        let u = t.uppercased()
        if u.contains("NR") || u.contains("5G") { return u.contains("SA") && !u.contains("NSA") ? "5G SA" : "5G" }
        if u.contains("LTE") || u.contains("4G") { return "LTE" }
        if u.contains("3G") || u.contains("WCDMA") || u.contains("UMTS") { return "3G" }
        return t
    }
}
