import Foundation
import Security

/// Kept in the app's preferences. Never holds the password.
enum Settings {
    static var host: String {
        get { UserDefaults.standard.string(forKey: "host") ?? "192.168.8.1" }
        set { UserDefaults.standard.set(newValue, forKey: "host") }
    }

    /// The admin page. Falls back to the usual address if the preferences were edited to something unusable.
    static var home: URL { parseAddress(host) ?? URL(string: "http://192.168.8.1/")! }

    /// Accepts "10.2.0.1", "mudi.lan:8080" or a full http(s) address; nil for anything else.
    static func parseAddress(_ text: String) -> URL? {
        var text = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if !text.contains("://") { text = "http://" + text }
        guard let given = URLComponents(string: text), let scheme = given.scheme?.lowercased(), ["http", "https"].contains(scheme),
              let host = given.host, !host.isEmpty, (1...65535).contains(given.port ?? 80) else { return nil }
        var home = URLComponents()
        home.scheme = scheme
        home.host = host
        home.port = given.port
        home.path = "/"
        return home.url
    }
}

extension URL {
    var portOrDefault: Int { port ?? (scheme?.lowercased() == "https" ? 443 : 80) }

    /// "192.168.8.1" or "mudi.lan:8080"
    var authority: String { (host ?? "") + (port.map { ":\($0)" } ?? "") }

    func isSameSite(as other: URL) -> Bool {
        host?.lowercased() == other.host?.lowercased() && portOrDefault == other.portOrDefault
    }
}

/// The router password, in the login keychain.
enum Credentials {
    struct Failure: LocalizedError {
        let status: OSStatus
        var errorDescription: String? { SecCopyErrorMessageString(status, nil) as String? ?? "error \(status)" }
    }

    private static var item: [CFString: Any] {
        [kSecClass: kSecClassGenericPassword,
         kSecAttrService: Bundle.main.bundleIdentifier ?? "io.github.riseitg.mudi",
         kSecAttrAccount: "root"]
    }

    /// Empty if none is saved.
    static var password: String {
        var query = item
        query[kSecReturnData] = true
        var result: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &result) == errSecSuccess, let data = result as? Data else { return "" }
        return String(decoding: data, as: UTF8.self)
    }

    static func save(_ password: String) throws {
        let data = Data(password.utf8)
        var status = SecItemUpdate(item as CFDictionary, [kSecValueData: data] as CFDictionary)
        if status == errSecItemNotFound {
            var new = item
            new[kSecValueData] = data
            new[kSecAttrLabel] = "Mudi admin page"
            status = SecItemAdd(new as CFDictionary, nil)
        }
        if status != errSecSuccess { throw Failure(status: status) }
    }
}
