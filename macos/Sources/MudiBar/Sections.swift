import Foundation

/// Parts of the window that can be switched on and off. (Not "Section": SwiftUI has a view of that name.)
enum AppSection: String, CaseIterable {
    // Off by default. The last three are whole tabs.
    case throughput, battery, wifi, cellularTab, devicesTab, smsTab
    // On by default: cards on the overview, then cards on the cellular tab.
    case cellularCard, networkCard, systemCard
    case connection, finder, history, usage, speedTest, failover, bandLock

    var onByDefault: Bool {
        switch self {
        case .throughput, .battery, .wifi, .cellularTab, .devicesTab, .smsTab: return false
        default: return true
        }
    }

    /// Calls that only serve certain sections; they are skipped unless all of these are shown.
    static let onlyFor: [String: [AppSection]] = [
        "wifi.get_config": [.wifi],
        "adguardhome.get_config": [.wifi],
        "tailscale.get_config": [.wifi],
        "vpn-client.get_status": [.wifi],
        "modem.get_band_config": [.cellularTab, .bandLock],
        "modem.get_traffic_config": [.cellularTab, .usage],
        "black_white_list.get_config": [.devicesTab],
        "modem.get_sms_list": [.smsTab],
    ]
}

extension RouterStore {
    func shows(_ s: AppSection) -> Bool { sectionChoices[s.rawValue] ?? s.onByDefault }

    func needed(_ call: String) -> Bool { AppSection.onlyFor[call]?.allSatisfy { shows($0) } ?? true }

    func show(_ s: AppSection, _ on: Bool) {
        sectionChoices[s.rawValue] = on
        if !demo {
            for key in AppSection.onlyFor.keys where !needed(key) { forget(key) }
        }
        if !on && s == .smsTab { seenSMS = nil }   // no burst of old messages when it is shown again
        if !on && (s == .cellularTab || s == .finder) && finderActive { setFinder(false) }
        reparse()
        if on { Task { await refreshNow() } }
    }

    /// Chooses the connection whose signal is shown everywhere; nil for the main one.
    func showBand(_ band: String?) {
        shownBand = band
        finderSamples = []
        reparse()
    }
}
