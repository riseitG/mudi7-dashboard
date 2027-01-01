import AppKit
import Network
import WebKit

/// The router's own admin page in a normal window, signed in with the saved password.
final class WebsiteWindow: NSWindowController, NSWindowDelegate {
    /// The router can't be reached or did not accept the password. Carries the text for the user.
    var signInFailed: ((String) -> Void)?

    private let home = Settings.home
    private let web = WKWebView()
    private var popups: [NSWindow] = []
    private var urlChanges: NSKeyValueObservation?
    private var signingIn = false, closed = false
    private var lastSignIn = Date.distantPast

    init() {
        let window = Self.makeWindow(title: "Mudi admin page")
        super.init(window: window)
        window.delegate = self
        window.center()
        window.setFrameAutosaveName("WebsiteWindow")   // remembers size and position

        let text = NSTextField(labelWithString: "Connecting to the Mudi…")
        text.translatesAutoresizingMaskIntoConstraints = false
        let content = NSView()
        content.addSubview(text)
        NSLayoutConstraint.activate([
            text.centerXAnchor.constraint(equalTo: content.centerXAnchor),
            text.centerYAnchor.constraint(equalTo: content.centerYAnchor),
        ])
        window.contentView = content
        Task { await start() }
    }

    required init?(coder: NSCoder) { fatalError("not used") }

    private static func makeWindow(title: String) -> NSWindow {
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1200, height: 800),
                              styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        window.title = title
        window.minSize = NSSize(width: 400, height: 300)
        window.isReleasedWhenClosed = false
        return window
    }

    private func start() async {
        let problem = await Self.connectionProblem(home)
        if closed { return }
        if let problem { return fail(problem) }
        web.navigationDelegate = self
        web.uiDelegate = self
        web.allowsBackForwardNavigationGestures = true
        window?.contentView = web
        window?.makeFirstResponder(web)
        urlChanges = web.observe(\.url) { [weak self] _, _ in
            Task { @MainActor in await self?.signIn() }
        }
        web.load(URLRequest(url: home))
    }

    /// Nil if the router answers.
    private static func connectionProblem(_ home: URL) async -> String? {
        let tcp = NWConnection(host: .init(home.host ?? ""), port: .init(integerLiteral: UInt16(home.portOrDefault)), using: .tcp)
        defer { tcp.cancel() }
        tcp.start(queue: .main)
        let begin = Date()
        var denied = false
        // macOS asks once whether the app may use the local network, and blocks it until the user has answered.
        while Date().timeIntervalSince(begin) < (denied ? 60 : 6) {
            if case .ready = tcp.state { return nil }
            if case .failed = tcp.state { break }
            denied = tcp.currentPath?.unsatisfiedReason == .localNetworkDenied
            try? await Task.sleep(for: .milliseconds(100))
        }
        return denied
            ? "macOS blocks the connection. Allow Mudi under System Settings → Privacy & Security → Local Network."
            : "No answer from \(home.authority). Is this Mac connected to the Mudi?"
    }

    private func fail(_ message: String) {
        if !closed { signInFailed?(message) }
    }

    func windowWillClose(_ notification: Notification) {
        if let popup = notification.object as? NSWindow, popup !== window {
            popups.removeAll { $0 === popup }
            return
        }
        closed = true
        urlChanges = nil
        web.stopLoading()
        popups.forEach { $0.close() }
    }

    // MARK: Signing in

    private var atLogin: Bool {
        guard !closed, let at = web.url else { return false }
        return at.isSameSite(as: home) && (at.fragment ?? "").hasPrefix("/login")
    }

    /// Fills in the page's login form. False while the form isn't there yet.
    private static let fillForm = """
        const fields = document.querySelectorAll('input[type=password]');
        const button = document.querySelector('.login-btn button');
        if (fields.length !== 1 || !button) return false;
        fields[0].value = password;
        fields[0].dispatchEvent(new Event('input', { bubbles: true }));
        setTimeout(() => button.click(), 100);
        return true;
        """

    /// Runs when the page shows its login form: at the start, and whenever the session has expired.
    private func signIn() async {
        // Straight back at the form after signing in: leave it to the user instead of looping.
        if signingIn || !atLogin || Date().timeIntervalSince(lastSignIn) < 30 { return }
        signingIn = true
        defer { signingIn = false }
        let password = Credentials.password
        var filled = false
        for _ in 0..<40 where atLogin && !filled {
            // Fails while the page is still loading; the next round tries again.
            let result = try? await web.callAsyncJavaScript(Self.fillForm, arguments: ["password": password], contentWorld: .page)
            filled = result as? Bool == true
            if !filled { try? await Task.sleep(for: .milliseconds(250)) }
        }
        // Without the form, for example after a firmware update, the user can still sign in on the page.
        if !filled { return }
        lastSignIn = Date()
        for _ in 0..<32 where atLogin { try? await Task.sleep(for: .milliseconds(250)) }
        // Only one try: the router blocks logins for a while after several wrong passwords.
        if atLogin { fail("The router did not accept the password.") }
    }
}

// MARK: - What a browser does by itself, but WKWebView leaves to the app

extension WebsiteWindow: WKNavigationDelegate, WKUIDelegate, WKDownloadDelegate {
    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction) async -> WKNavigationActionPolicy {
        action.shouldPerformDownload ? .download : .allow
    }

    func webView(_ webView: WKWebView, decidePolicyFor response: WKNavigationResponse) async -> WKNavigationResponsePolicy {
        let disposition = (response.response as? HTTPURLResponse)?.value(forHTTPHeaderField: "Content-Disposition") ?? ""
        return !response.canShowMIMEType || disposition.lowercased().hasPrefix("attachment") ? .download : .allow
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        let e = error as NSError
        // Not errors: a navigation replaced by the next one, or one that became a download (WebKit's code 102).
        if webView !== web || e.code == NSURLErrorCancelled || (e.domain == "WebKitErrorDomain" && e.code == 102) { return }
        fail("The admin page didn't load (\(e.localizedDescription))")
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) { webView.reload() }

    /// Links to other sites belong in the browser; the router's own pages open in a second window.
    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration, for action: WKNavigationAction,
                 windowFeatures: WKWindowFeatures) -> WKWebView? {
        if let to = action.request.url, let scheme = to.scheme?.lowercased(), ["http", "https"].contains(scheme),
           to.host?.lowercased() != home.host?.lowercased() {
            NSWorkspace.shared.open(to)
            return nil
        }
        let popup = Self.makeWindow(title: "Mudi")
        let page = WKWebView(frame: .zero, configuration: configuration)
        page.navigationDelegate = self
        page.uiDelegate = self
        popup.contentView = page
        popup.delegate = self
        popup.center()
        popup.makeKeyAndOrderFront(nil)
        popups.append(popup)
        return page
    }

    func webViewDidClose(_ webView: WKWebView) {
        if webView !== web { webView.window?.close() }
    }

    func webView(_ webView: WKWebView, runJavaScriptAlertPanelWithMessage message: String, initiatedByFrame frame: WKFrameInfo) async {
        _ = await ask(message, in: webView, buttons: ["OK"])
    }

    func webView(_ webView: WKWebView, runJavaScriptConfirmPanelWithMessage message: String, initiatedByFrame frame: WKFrameInfo) async -> Bool {
        await ask(message, in: webView, buttons: ["OK", "Cancel"])
    }

    /// True for the first button.
    private func ask(_ message: String, in webView: WKWebView, buttons: [String]) async -> Bool {
        guard let window = webView.window else { return false }
        let alert = NSAlert()
        alert.messageText = message
        buttons.forEach { alert.addButton(withTitle: $0) }
        return await alert.beginSheetModal(for: window) == .alertFirstButtonReturn
    }

    /// Lets the page pick files, for example a firmware or a VPN configuration.
    func webView(_ webView: WKWebView, runOpenPanelWith parameters: WKOpenPanelParameters, initiatedByFrame frame: WKFrameInfo) async -> [URL]? {
        guard let window = webView.window else { return nil }
        let panel = NSOpenPanel()
        panel.allowsMultipleSelection = parameters.allowsMultipleSelection
        panel.canChooseDirectories = parameters.allowsDirectories
        return await panel.beginSheetModal(for: window) == .OK ? panel.urls : nil
    }

    func webView(_ webView: WKWebView, navigationAction: WKNavigationAction, didBecome download: WKDownload) { download.delegate = self }

    func webView(_ webView: WKWebView, navigationResponse: WKNavigationResponse, didBecome download: WKDownload) { download.delegate = self }

    func download(_ download: WKDownload, decideDestinationUsing response: URLResponse, suggestedFilename: String) async -> URL? {
        guard let window else { return nil }
        let panel = NSSavePanel()
        panel.nameFieldStringValue = suggestedFilename
        guard await panel.beginSheetModal(for: window) == .OK, let url = panel.url else { return nil }
        // The panel has already asked about replacing; WebKit refuses to write over an existing file.
        try? FileManager.default.removeItem(at: url)
        return url
    }

    func download(_ download: WKDownload, didFailWithError error: Error, resumeData: Data?) {
        if (error as NSError).code == NSURLErrorCancelled || closed { return }
        Task { _ = await ask("The download failed: \(error.localizedDescription)", in: web, buttons: ["OK"]) }
    }
}
