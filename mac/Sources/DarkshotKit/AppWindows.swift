import AppKit

/// Shows normal windows, like Settings and the editor. Darkshot lives in the menu bar, but while one of these is open it
/// also has a Dock icon. Without that, a window that ends up behind another app is very hard to find again.
@MainActor
enum AppWindows {
    private static var closing: NSObjectProtocol?

    static func show(_ window: NSWindow) {
        if closing == nil {
            closing = NotificationCenter.default.addObserver(forName: NSWindow.willCloseNotification, object: nil, queue: .main) { _ in
                // A moment later, when the window is really gone.
                DispatchQueue.main.async { MainActor.assumeIsolated { hideFromDockIfDone() } }
            }
        }
        NSApp.setActivationPolicy(.regular)
        // The newer activate() only asks politely, and macOS says no when another app is in use. Someone who just pressed a
        // hotkey or clicked our menu expects the window in front.
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
        window.orderFrontRegardless()
    }

    private static func hideFromDockIfDone() {
        if !NSApp.windows.contains(where: { $0.isVisible && $0.styleMask.contains(.titled) }) { NSApp.setActivationPolicy(.accessory) }
    }
}
