import Foundation

enum GLError: LocalizedError {
    case unreachable(String)
    case badLogin
    case accessDenied
    case rpc(Int, String)
    case badResponse

    var errorDescription: String? {
        switch self {
        case .unreachable(let m): return "Can't reach the Mudi: \(m)"
        case .badLogin: return "Login failed — check the admin password."
        case .accessDenied: return "Session expired."
        case .rpc(let c, let m): return "Router error \(c): \(m)"
        case .badResponse: return "Unexpected response from the router."
        }
    }
}

/// Minimal client for GL.iNet firmware 4.x JSON-RPC (`POST /rpc`).
actor GLClient {
    var host: String
    var username: String
    var password: String
    private(set) var sid: String?
    private let session: URLSession

    init(host: String, username: String, password: String) {
        self.host = host
        self.username = username
        self.password = password
        let cfg = URLSessionConfiguration.ephemeral
        cfg.timeoutIntervalForRequest = 6
        cfg.timeoutIntervalForResource = 40
        cfg.waitsForConnectivity = false
        session = URLSession(configuration: cfg)
    }

    func update(host: String, username: String, password: String) {
        if host != self.host || username != self.username || password != self.password { sid = nil }
        self.host = host; self.username = username; self.password = password
    }

    private var url: URL {
        let h = host.hasPrefix("http") ? host : "http://\(host)"
        return URL(string: h.trimmingCharacters(in: CharacterSet(charactersIn: "/")) + "/rpc")!
    }

    // The modem handles one request at a time; overlapping ones can come back empty.
    private var modemBusy = false
    private var modemWaiters: [CheckedContinuation<Void, Never>] = []

    private func lockModem() async {
        if !modemBusy { modemBusy = true; return }
        await withCheckedContinuation { modemWaiters.append($0) }
    }

    private func unlockModem() {
        if modemWaiters.isEmpty { modemBusy = false } else { modemWaiters.removeFirst().resume() }
    }

    private var loginTask: Task<Void, Error>?

    /// The current session, or a new one if there is none or `stale` was rejected. Parallel callers share one login.
    private func session(replacing stale: String?) async throws -> String {
        if let sid, sid != stale { return sid }
        if let running = loginTask {
            try await running.value
        } else {
            let task = Task { try await self.login() }
            loginTask = task
            defer { loginTask = nil }
            try await task.value
        }
        guard let sid else { throw GLError.badLogin }
        return sid
    }

    private func raw(method: String, params: Any, timeout: TimeInterval = 6) async throws -> Any {
        var req = URLRequest(url: url, timeoutInterval: timeout)
        req.httpMethod = "POST"
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        let body: [String: Any] = ["jsonrpc": "2.0", "id": Int.random(in: 1...999_999), "method": method, "params": params]
        req.httpBody = try JSONSerialization.data(withJSONObject: body)
        let data: Data
        do {
            (data, _) = try await session.data(for: req)
        } catch {
            throw GLError.unreachable(error.localizedDescription)
        }
        guard let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { throw GLError.badResponse }
        if let err = obj["error"] as? [String: Any] {
            let code = err["code"] as? Int ?? 0
            let msg = err["message"] as? String ?? "unknown"
            if code == -32000 || msg.localizedCaseInsensitiveContains("access denied") { throw GLError.accessDenied }
            throw GLError.rpc(code, msg)
        }
        // Some modules report a failure inside a successful answer.
        if let r = obj["result"] as? [String: Any], let code = J.int(r["err_code"]), code != 0 {
            throw GLError.rpc(code, J.str(r["err_msg"]) ?? "unknown")
        }
        return obj["result"] ?? NSNull()
    }

    func login() async throws {
        guard !password.isEmpty else { throw GLError.badLogin }
        let (host, username, password) = (self.host, self.username, self.password)
        let newSid: String
        let ch = try await raw(method: "challenge", params: ["username": username])
        guard let c = ch as? [String: Any],
              let salt = c["salt"] as? String, let nonce = c["nonce"] as? String else { throw GLError.badResponse }
        let alg = (c["alg"] as? Int) ?? 1
        let method = (c["hash-method"] as? String) ?? "md5"
        guard let cipher = UnixCrypt.crypt(password: password, salt: salt, alg: alg) else { throw GLError.badResponse }
        let hash = UnixCrypt.hexHash("\(username):\(cipher):\(nonce)", method: method)
        do {
            let res = try await raw(method: "login", params: ["username": username, "hash": hash])
            guard let sid = (res as? [String: Any])?["sid"] as? String else { throw GLError.badLogin }
            newSid = sid
        } catch GLError.accessDenied {
            throw GLError.badLogin
        } catch GLError.rpc {
            throw GLError.badLogin
        }
        guard host == self.host, username == self.username, password == self.password else {
            throw GLError.unreachable("the connection settings changed")
        }
        sid = newSid
    }

    /// Authenticated call; logs in (again) on demand.
    func call(_ module: String, _ function: String, _ params: [String: Any] = [:], timeout: TimeInterval = 6) async throws -> Any {
        guard module == "modem" else { return try await callNow(module, function, params, timeout: timeout) }
        await lockModem()
        defer { unlockModem() }
        return try await callNow(module, function, params, timeout: max(timeout, 10))
    }

    private func callNow(_ module: String, _ function: String, _ params: [String: Any], timeout: TimeInterval) async throws -> Any {
        let current = try await session(replacing: nil)
        do {
            return try await raw(method: "call", params: [current, module, function, params], timeout: timeout)
        } catch GLError.accessDenied {
            let renewed = try await session(replacing: current)
            return try await raw(method: "call", params: [renewed, module, function, params], timeout: timeout)
        }
    }

    /// Fetch a static UI asset with this session (how GL's own admin page loads its view code).
    func fetchAsset(_ path: String) async -> Data? {
        guard let sid = try? await session(replacing: nil) else { return nil }
        let base = url.deletingLastPathComponent()
        var req = URLRequest(url: base.appendingPathComponent(path), timeoutInterval: 15)
        req.setValue("Admin-Token=\(sid)", forHTTPHeaderField: "Cookie")
        req.setValue("script", forHTTPHeaderField: "Sec-Fetch-Dest")
        req.setValue("no-cors", forHTTPHeaderField: "Sec-Fetch-Mode")
        req.setValue("same-origin", forHTTPHeaderField: "Sec-Fetch-Site")
        req.setValue(base.absoluteString, forHTTPHeaderField: "Referer")
        guard let (data, resp) = try? await session.data(for: req),
              (resp as? HTTPURLResponse)?.statusCode == 200 else { return nil }
        return data
    }

    /// Cheap reachability check that needs no auth.
    func ping() async -> Bool {
        (try? await raw(method: "challenge", params: ["username": username])) != nil
    }
}
