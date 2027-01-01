import AppKit

/// Opens the admin page. The login window only appears when signing in fails.
@main @MainActor
final class App: NSObject, NSApplicationDelegate {
    private var current: NSWindowController?

    static func main() {
        let app = NSApplication.shared
        let delegate = App()
        app.delegate = delegate
        app.mainMenu = menu()
        withExtendedLifetime(delegate) { app.run() }
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        if Credentials.password.isEmpty { showLogin(nil) } else { showWebsite() }
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    func applicationSupportsSecureRestorableState(_ app: NSApplication) -> Bool { true }

    private func showWebsite() {
        let w = WebsiteWindow()
        w.signInFailed = { [weak self] in self?.showLogin($0) }
        change(to: w)
    }

    private func showLogin(_ message: String?) {
        let w = LoginWindow(message: message)
        w.saved = { [weak self] in self?.showWebsite() }
        change(to: w)
    }

    /// Opens the next window before closing the last one, which would otherwise end the app.
    private func change(to next: NSWindowController) {
        let last = current
        current = next
        next.showWindow(nil)
        last?.close()
    }

    /// Without a menu, shortcuts such as Cmd+V and Cmd+Q would not work.
    private static func menu() -> NSMenu {
        let bar = NSMenu()
        func add(_ title: String, _ items: [NSMenuItem]) {
            let menu = NSMenu(title: title)
            menu.items = items
            let item = NSMenuItem()
            item.submenu = menu
            bar.addItem(item)
        }
        func item(_ title: String, _ action: String, _ key: String, _ modifiers: NSEvent.ModifierFlags = .command) -> NSMenuItem {
            let item = NSMenuItem(title: title, action: Selector((action)), keyEquivalent: key)
            item.keyEquivalentModifierMask = modifiers
            return item
        }
        add("Mudi", [
            item("About Mudi", "orderFrontStandardAboutPanel:", ""),
            .separator(),
            item("Hide Mudi", "hide:", "h"),
            item("Hide Others", "hideOtherApplications:", "h", [.command, .option]),
            .separator(),
            item("Quit Mudi", "terminate:", "q"),
        ])
        add("Edit", [
            item("Undo", "undo:", "z"),
            item("Redo", "redo:", "z", [.command, .shift]),
            .separator(),
            item("Cut", "cut:", "x"),
            item("Copy", "copy:", "c"),
            item("Paste", "paste:", "v"),
            item("Select All", "selectAll:", "a"),
        ])
        add("View", [
            item("Reload", "reload:", "r"),
            item("Back", "goBack:", "["),
            item("Forward", "goForward:", "]"),
            .separator(),
            item("Enter Full Screen", "toggleFullScreen:", "f", [.command, .control]),
        ])
        add("Window", [
            item("Close", "performClose:", "w"),
            item("Minimize", "performMiniaturize:", "m"),
            item("Zoom", "performZoom:", ""),
        ])
        NSApp.windowsMenu = bar.items.last?.submenu
        return bar
    }
}
