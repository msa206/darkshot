import AppKit
import Combine
import SwiftUI

public enum DarkshotApp {
    @MainActor
    public static func run() {
        let app = NSApplication.shared, delegate = AppDelegate()
        app.delegate = delegate
        app.setActivationPolicy(.accessory) // lives in the menu bar, not in the Dock
        withExtendedLifetime(delegate) { app.run() }
    }
}

/// Connects the hotkeys, the menu and the settings to the capturer.
@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let settings = Settings()
    private lazy var capturer = Capturer(settings)
    private var statusItem: NSStatusItem?
    private var hotkeyIDs: [UInt32?] = []
    /// Settings is waiting for new keys, so the hotkeys let go of them.
    private var isTakingKeys = false
    private var watching: AnyCancellable?, watchingScreens: AnyCancellable?
    private var settingsWindow: NSWindow?, permissionWindow: NSWindow?

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.mainMenu = Self.editMenu()
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = Self.menuBarIcon
        item.button?.toolTip = "Darkshot"
        item.menu = NSMenu()
        item.menu?.delegate = self
        item.menu?.autoenablesItems = false // the menu says itself what's possible
        statusItem = item

        capturer.onMissingPermission = { [weak self] in self?.askForPermission() }
        applyHotkeys()
        // After the change, not during it: that's when this fires.
        watching = settings.objectWillChange.receive(on: RunLoop.main).sink { [weak self] in self?.applyHotkeys() }
        // A new screen gets its own hotkey.
        watchingScreens = NotificationCenter.default.publisher(for: NSApplication.didChangeScreenParametersNotification)
            .receive(on: RunLoop.main).sink { [weak self] _ in self?.applyHotkeys() }

        let isFirstRun = settings.isFirstRun
        if isFirstRun {
            settings.isFirstRun = false
            settings.startsAtLogin = true
        }
        if !CGPreflightScreenCaptureAccess() {
            askForPermission()
        } else if isFirstRun {
            Toast.show("Darkshot is running", "Press \(settings.screenshotKey?.display ?? "your hotkey") to take a screenshot. The menu bar icon has everything else.")
        }
    }

    /// Opening the app again while it's running: there's no Dock icon, so show something.
    func applicationShouldHandleReopen(_ app: NSApplication, hasVisibleWindows: Bool) -> Bool {
        openSettings()
        return false
    }

    private func applyHotkeys() {
        hotkeyIDs.forEach(HotkeyCenter.shared.unregister)
        hotkeyIDs = []
        guard !isTakingKeys else { return }
        func add(_ hotkey: Hotkey?, _ run: @escaping (Capturer) -> Void) {
            guard let hotkey else { return }
            hotkeyIDs.append(HotkeyCenter.shared.register(hotkey) { [weak self] in if let self { run(capturer) } })
        }
        add(settings.screenshotKey) { $0.start(.screenshot) }
        add(settings.screenshotKey2) { $0.start(.screenshot) }
        add(settings.reopenKey) { $0.reopen() }
        add(settings.grabTextKey) { $0.start(.grabText) }
        add(settings.pickColorKey) { $0.start(.pickColor) }
        add(settings.rulerKey) { $0.start(.ruler) }
        add(settings.recordKey) { $0.start(.record) }
        for (i, hotkey) in (settings.screenKey?.numbered(NSScreen.screens.count) ?? []).enumerated() { add(hotkey) { $0.start(.screenshot, onScreen: i + 1) } }
    }

    // MARK: The menu

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        func add(_ title: String, _ symbol: String, _ hotkey: Hotkey? = nil, _ action: Selector, isEnabled: Bool = true) {
            let item = NSMenuItem(title: title, action: action, keyEquivalent: hotkey.flatMap { $0.name.count == 1 ? $0.name.lowercased() : nil } ?? "")
            item.keyEquivalentModifierMask = hotkey?.flags ?? []
            item.target = self
            item.isEnabled = isEnabled
            item.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
            menu.addItem(item)
        }
        add("Take a Screenshot", "camera.viewfinder", settings.screenshotKey, #selector(takeScreenshot))
        add("Open the Last Screenshot Again", "arrow.uturn.backward", settings.reopenKey, #selector(reopen), isEnabled: capturer.canReopen)
        add("Copy Text from the Screen", "text.viewfinder", settings.grabTextKey, #selector(grabText))
        add("Pick a Color", "eyedropper", settings.pickColorKey, #selector(pickColor))
        add("Ruler", "ruler", settings.rulerKey, #selector(measure))
        if capturer.isRecording { add("Stop Recording", "stop.circle", settings.recordKey, #selector(stopRecording)) }
        else { add("Record a GIF", "video", settings.recordKey, #selector(record)) }
        menu.addItem(.separator())
        add("Open Screenshots Folder", "folder", nil, #selector(openFolder))
        add("Settings…", "gearshape", nil, #selector(openSettings))
        menu.addItem(.separator())
        add("Quit Darkshot", "power", nil, #selector(quit))
    }

    /// Gives the menu time to fade out, so it isn't in the picture.
    private func startAfterMenu(_ mode: OverlayMode) {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) { [weak self] in self?.capturer.start(mode) }
    }

    @objc private func takeScreenshot() { startAfterMenu(.screenshot) }
    @objc private func reopen() { capturer.reopen() }
    @objc private func grabText() { startAfterMenu(.grabText) }
    @objc private func pickColor() { startAfterMenu(.pickColor) }
    @objc private func measure() { startAfterMenu(.ruler) }
    @objc private func record() { startAfterMenu(.record) }
    @objc private func stopRecording() { capturer.stopRecording() }
    @objc private func openFolder() { SettingsView.open(settings.folder) }
    @objc private func quit() { NSApp.terminate(nil) }

    // MARK: Windows

    @objc private func openSettings() {
        if settingsWindow == nil {
            let view = SettingsView(settings: settings) { [weak self] taking in
                self?.isTakingKeys = taking
                self?.applyHotkeys()
            }
            settingsWindow = Self.window("Darkshot Settings", view)
        }
        if let settingsWindow { AppWindows.show(settingsWindow) }
    }

    private func askForPermission() {
        if permissionWindow == nil {
            permissionWindow = Self.window("Darkshot", PermissionView {
                // The first time, macOS shows its own question. After that only System Settings helps.
                if !CGRequestScreenCaptureAccess(), let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture") {
                    NSWorkspace.shared.open(url)
                }
            })
        }
        if let permissionWindow { AppWindows.show(permissionWindow) }
    }

    private static func window(_ title: String, _ content: some View) -> NSWindow {
        let window = NSWindow(contentViewController: NSHostingController(rootView: content))
        window.title = title
        window.styleMask = [.titled, .closable, .miniaturizable]
        window.isReleasedWhenClosed = false
        window.setContentSize(window.contentViewController!.view.fittingSize) // SwiftUI only sizes it later, and then it isn't in the middle anymore
        window.center()
        return window
    }

    /// Nobody sees this menu, but it's what makes ⌘C, ⌘V, ⌘W and the like work in text boxes and windows.
    private static func editMenu() -> NSMenu {
        let main = NSMenu()
        func add(_ title: String, _ items: [(String, Selector, String)]) {
            let menu = NSMenu(title: title), holder = NSMenuItem()
            for (title, action, key) in items { menu.addItem(withTitle: title, action: action, keyEquivalent: key) }
            holder.submenu = menu
            main.addItem(holder)
        }
        add("Darkshot", [("Quit Darkshot", #selector(NSApplication.terminate(_:)), "q")])
        add("Edit", [
            ("Undo", Selector(("undo:")), "z"), ("Redo", Selector(("redo:")), "Z"), ("Cut", #selector(NSText.cut(_:)), "x"), ("Copy", #selector(NSText.copy(_:)), "c"),
            ("Paste", #selector(NSText.paste(_:)), "v"), ("Select All", #selector(NSText.selectAll(_:)), "a"),
        ])
        add("Window", [("Close", #selector(NSWindow.performClose(_:)), "w"), ("Minimize", #selector(NSWindow.performMiniaturize(_:)), "m")])
        return main
    }

    /// The moon inside viewfinder corners, in black. macOS colors it to match the menu bar.
    static let menuBarIcon: NSImage = {
        let image = NSImage(size: NSSize(width: 18, height: 18), flipped: true) { _ in
            let corners = NSBezierPath(), a: CGFloat = 2.25, b: CGFloat = 15.75, arm: CGFloat = 3.5
            for (x, y, dx, dy) in [(a, a, arm, arm), (b, a, -arm, arm), (a, b, arm, -arm), (b, b, -arm, -arm)] {
                corners.move(to: NSPoint(x: x + dx, y: y))
                corners.line(to: NSPoint(x: x, y: y))
                corners.line(to: NSPoint(x: x, y: y + dy))
            }
            corners.lineWidth = 1.6
            corners.lineCapStyle = .round
            corners.lineJoinStyle = .round
            NSColor.black.setStroke()
            corners.stroke()

            NSBezierPath(ovalIn: NSRect(x: 5.6, y: 5.6, width: 6.8, height: 6.8)).setClip()
            let moon = NSBezierPath(rect: NSRect(x: 0, y: 0, width: 18, height: 18))
            moon.appendOval(in: NSRect(x: 7.6, y: 4.1, width: 6.8, height: 6.8))
            moon.windingRule = .evenOdd
            NSColor.black.setFill()
            moon.fill()
            return true
        }
        image.isTemplate = true
        return image
    }()
}
