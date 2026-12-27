import Foundation
import Security

// MARK: - Keychain

enum Keychain {
    static let service = "com.avidan.mudibar"

    static func get(_ account: String) -> String? {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword,
                                kSecAttrService as String: service,
                                kSecAttrAccount as String: account,
                                kSecReturnData as String: true,
                                kSecMatchLimit as String: kSecMatchLimitOne]
        var out: AnyObject?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let d = out as? Data else { return nil }
        return String(data: d, encoding: .utf8)
    }

    static func set(_ value: String, for account: String) {
        let base: [String: Any] = [kSecClass as String: kSecClassGenericPassword,
                                   kSecAttrService as String: service,
                                   kSecAttrAccount as String: account]
        SecItemDelete(base as CFDictionary)
        guard !value.isEmpty else { return }
        var add = base
        add[kSecValueData as String] = Data(value.utf8)
        add[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlock
        SecItemAdd(add as CFDictionary, nil)
    }
}

// MARK: - Loose JSON helpers

/// Router responses vary by model/firmware, so lookups are tolerant: dotted paths and deep key search.
enum J {
    static func path(_ obj: Any?, _ p: String) -> Any? {
        var cur = obj
        for part in p.split(separator: ".") {
            if let i = Int(part), let a = cur as? [Any] { cur = i < a.count ? a[i] : nil }
            else if let d = cur as? [String: Any] { cur = d[String(part)] }
            else { return nil }
        }
        return cur is NSNull ? nil : cur
    }

    /// Breadth-first search for the first non-container value under any of `keys` (case-insensitive).
    static func find(_ obj: Any?, _ keys: [String]) -> Any? {
        let wanted = Set(keys.map { $0.lowercased() })
        var queue: [Any] = obj.map { [$0] } ?? []
        while !queue.isEmpty {
            let cur = queue.removeFirst()
            if let d = cur as? [String: Any] {
                for k in d.keys.sorted() where wanted.contains(k.lowercased()) {
                    let v = d[k]!
                    if !(v is [String: Any]) && !(v is [Any]) && !(v is NSNull) {
                        if let s = v as? String, s.isEmpty { continue }
                        return v
                    }
                }
                queue.append(contentsOf: d.keys.sorted().compactMap { d[$0] })
            } else if let a = cur as? [Any] {
                queue.append(contentsOf: a)
            }
        }
        return nil
    }

    /// First container (dict or array) under one of `keys`.
    static func findContainer(_ obj: Any?, _ keys: [String]) -> Any? {
        let wanted = Set(keys.map { $0.lowercased() })
        var queue: [Any] = obj.map { [$0] } ?? []
        while !queue.isEmpty {
            let cur = queue.removeFirst()
            if let d = cur as? [String: Any] {
                for k in d.keys.sorted() where wanted.contains(k.lowercased()) {
                    if let v = d[k], v is [String: Any] || v is [Any] { return v }
                }
                queue.append(contentsOf: d.keys.sorted().compactMap { d[$0] })
            } else if let a = cur as? [Any] {
                queue.append(contentsOf: a)
            }
        }
        return nil
    }

    static func str(_ v: Any?) -> String? {
        switch v {
        case let s as String: return s.isEmpty ? nil : s
        case let n as NSNumber: return n.stringValue
        default: return nil
        }
    }

    static func dbl(_ v: Any?) -> Double? {
        switch v {
        case let n as NSNumber: return n.doubleValue
        case let s as String: return Double(s.trimmingCharacters(in: .whitespaces).replacingOccurrences(of: "dBm", with: "").replacingOccurrences(of: "dB", with: "").replacingOccurrences(of: "%", with: ""))
        default: return nil
        }
    }

    static func int(_ v: Any?) -> Int? { dbl(v).map { Int($0) } }

    static func bool(_ v: Any?) -> Bool? {
        switch v {
        case let b as Bool: return b
        case let n as NSNumber: return n.intValue != 0
        case let s as String: return ["1", "true", "yes", "on", "connected", "up"].contains(s.lowercased())
        default: return nil
        }
    }

    static let secretKeys: Set<String> = ["passwd", "password", "key", "psk", "sid", "token", "private_key", "preshared_key", "pin", "puk", "phone_number", "imsi", "imei", "iccid", "body"]

    static func redact(_ obj: Any) -> Any {
        if let d = obj as? [String: Any] {
            var out: [String: Any] = [:]
            for (k, v) in d { out[k] = secretKeys.contains(k.lowercased()) ? "<redacted>" : redact(v) }
            return out
        }
        if let a = obj as? [Any] { return a.map(redact) }
        return obj
    }
}

// MARK: - Formatting

enum Fmt {
    static func bytes(_ b: Double) -> String {
        let f = ByteCountFormatter()
        f.countStyle = .binary
        return f.string(fromByteCount: Int64(b))
    }

    static func rate(_ bytesPerSec: Double) -> String {
        let bits = bytesPerSec * 8
        switch bits {
        case ..<1_000: return String(format: "%.0f bps", bits)
        case ..<1_000_000: return String(format: "%.0f Kbps", bits / 1_000)
        case ..<1_000_000_000: return String(format: "%.1f Mbps", bits / 1_000_000)
        default: return String(format: "%.2f Gbps", bits / 1_000_000_000)
        }
    }

    static func bps(_ bits: Double) -> String { rate(bits / 8) }

    static func duration(_ s: Double) -> String {
        let s = Int(s)
        let d = s / 86400, h = (s % 86400) / 3600, m = (s % 3600) / 60
        if d > 0 { return "\(d)d \(h)h" }
        if h > 0 { return "\(h)h \(m)m" }
        return "\(m)m"
    }

    static func mask(_ s: String?, keep: Int = 4) -> String {
        guard let s, s.count > keep else { return s ?? "—" }
        return String(repeating: "•", count: min(8, s.count - keep)) + s.suffix(keep)
    }
}
