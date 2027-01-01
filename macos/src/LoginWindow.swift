import AppKit

/// Asks for the router's address and password: on the first start, and when signing in fails.
final class LoginWindow: NSWindowController {
    /// The login was saved; it has not been tried yet.
    var saved: (() -> Void)?

    private let host = NSTextField(string: Settings.host)
    private let password = NSSecureTextField()
    private let error = NSTextField(wrappingLabelWithString: "")
    private let hasPassword = !Credentials.password.isEmpty

    init(message: String?) {
        let window = NSWindow(contentRect: .zero, styleMask: [.titled, .closable, .miniaturizable], backing: .buffered, defer: false)
        super.init(window: window)
        window.title = "Connect to the Mudi"
        window.isReleasedWhenClosed = false

        let hint = NSTextField(wrappingLabelWithString:
            (hasPassword ? "Leave the password empty to keep the saved one." : "Use the password of the Mudi's admin page.")
                + " It is stored in the macOS keychain.")
        hint.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
        hint.textColor = .secondaryLabelColor
        error.textColor = .systemRed
        let connect = NSButton(title: "Connect", target: self, action: #selector(save))
        connect.keyEquivalent = "\r"
        host.setAccessibilityLabel("Address")
        password.setAccessibilityLabel("Password")

        let addressLabel = NSTextField(labelWithString: "Address"), passwordLabel = NSTextField(labelWithString: "Password")
        let panel = NSStackView(views: [addressLabel, host, passwordLabel, password, hint, error, connect])
        panel.orientation = .vertical
        panel.alignment = .leading
        panel.spacing = 12
        panel.setCustomSpacing(4, after: addressLabel)
        panel.setCustomSpacing(4, after: passwordLabel)
        panel.edgeInsets = NSEdgeInsets(top: 20, left: 20, bottom: 20, right: 20)
        for view in [host, password, hint, error, connect] { view.widthAnchor.constraint(equalToConstant: 320).isActive = true }
        window.contentView = panel
        window.initialFirstResponder = password
        showError(message)
        window.center()
    }

    required init?(coder: NSCoder) { fatalError("not used") }

    private func showError(_ text: String?) {
        error.stringValue = text ?? ""
        error.isHidden = text == nil
        if let window, let panel = window.contentView {
            panel.layoutSubtreeIfNeeded()
            window.setContentSize(panel.fittingSize)
        }
    }

    @objc private func save() {
        if Settings.parseAddress(host.stringValue) == nil { return showError("That address isn't valid.") }
        if password.stringValue.isEmpty && !hasPassword { return showError("Enter the Mudi's admin password.") }
        do { if !password.stringValue.isEmpty { try Credentials.save(password.stringValue) } }
        catch { return showError("Couldn't save the password: \(error.localizedDescription)") }
        Settings.host = host.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        saved?()
    }
}
