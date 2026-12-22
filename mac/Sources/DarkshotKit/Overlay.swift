import AppKit

/// The overlay on every screen at once: one borderless window per screen, each with an `OverlayView`.
@MainActor
final class Overlay {
    private(set) var screens: [(shot: ScreenShot, view: OverlayView, window: OverlayWindow)] = []
    var onFinish: (ScreenShot, OverlayResult) -> Void = { _, _ in }

    init(_ shots: [ScreenShot], mode: OverlayMode, ink: RGB) {
        BackgroundCursor.allow()
        screens = shots.map { shot in
            let view = OverlayView(picture: shot.picture, scale: shot.scale, mode: mode, ink: ink, windows: shot.windows)
            return (shot, view, OverlayWindow(view, on: shot.screen))
        }
        for (shot, view, _) in screens {
            view.onFinish = { [weak self] in self?.onFinish(shot, $0) }
            view.onSelect = { [weak self, weak view] in self?.screens.forEach { if $0.view !== view { $0.view.clearSelection() } } }
            view.isSelectedElsewhere = { [weak self, weak view] in self?.screens.contains { $0.view !== view && $0.view.area != nil } ?? false }
            view.onSwitch = { [weak self, weak view] mode in self?.screens.forEach { if $0.view !== view { $0.view.setMode(mode) } } }
            // The keyboard follows the mouse, but the selection can be on another screen.
            view.onKeyWithoutSelection = { [weak self, weak view] event in
                self?.screens.first(where: { $0.view !== view && $0.view.area != nil })?.view.pressKey(event) ?? false
            }
        }
    }

    /// For a screen's own hotkey: selects that whole screen, counted from the left and starting at 1.
    func selectScreen(_ number: Int) {
        let order = Self.leftToRight(screens.map { $0.shot.screen.frame })
        guard order.indices.contains(number - 1) else { return }
        let target = screens[order[number - 1]]
        if target.view.mode != .screenshot { setMode(.screenshot) }
        target.view.selectAll()
        target.window.makeKeyAndOrderFront(nil)
        target.window.makeFirstResponder(target.view)
    }

    /// How the screens' hotkeys count them: from the left, and from the top for screens in the same column.
    /// Takes frames the way macOS gives them, with y going up, and returns their indexes in that order.
    nonisolated static func leftToRight(_ frames: [CGRect]) -> [Int] {
        frames.indices.sorted { a, b in frames[a].minX != frames[b].minX ? frames[a].minX < frames[b].minX : frames[a].maxY > frames[b].maxY }
    }

    func show() {
        let withMouse = NSScreen.withMouse
        for (shot, view, window) in screens {
            window.orderFrontRegardless()
            let hasMouse = shot.screen == withMouse, p = view.convert(window.mouseLocationOutsideOfEventStream, from: nil)
            view.setHasMouse(hasMouse, at: CGPoint(x: p.x * shot.scale, y: p.y * shot.scale))
        }
        takeKeyboard()
    }

    func takeKeyboard() {
        guard let target = screens.first(where: { $0.shot.screen == .withMouse }) ?? screens.first else { return }
        target.window.makeKeyAndOrderFront(nil)
        target.window.makeFirstResponder(target.view)
        for delay in [0.1, 0.4, 0.8] { // without waiting for the mouse to move
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak view = target.view] in view?.updateCursor() }
        }
    }

    /// The mode it's in, and whether something is selected.
    var mode: OverlayMode { screens[0].view.mode }
    var hasSelection: Bool { screens.contains { $0.view.area != nil } }

    /// The screen with the selection comes last, because recording starts right away there.
    func setMode(_ mode: OverlayMode) {
        for hasArea in [false, true] { for screen in screens where (screen.view.area != nil) == hasArea { screen.view.setMode(mode) } }
    }

    func hide() {
        screens.forEach { $0.window.orderOut(nil) }
        NSCursor.arrow.set()
    }

    func close() {
        screens.forEach { $0.window.close() }
        NSCursor.arrow.set()
    }
}

/// Covers a whole screen, menu bar and Dock included, and gets the keyboard without bringing Darkshot to the front.
/// The app you were in stays active, so nothing about it changes while you take the screenshot.
final class OverlayWindow: NSPanel {
    init(_ view: OverlayView, on screen: NSScreen) {
        super.init(contentRect: screen.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        title = "Darkshot overlay"
        level = .screenSaver
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        animationBehavior = .none
        hasShadow = false
        isOpaque = true
        backgroundColor = .black
        acceptsMouseMovedEvents = true
        contentView = view
        setFrame(screen.frame, display: false)
    }

    override var canBecomeKey: Bool { true }
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect { frameRect } // not below the menu bar
}

/// macOS ignores cursor changes from an app that isn't in front, which the overlay never is. There's no public switch for
/// that, so this asks the window server directly. If it's ever gone, you'd just see a normal arrow.
enum BackgroundCursor {
    private static var isAllowed = false

    static func allow() {
        guard !isAllowed, let library = dlopen(nil, RTLD_NOW),
              let connection = dlsym(library, "_CGSDefaultConnection"), let setProperty = dlsym(library, "CGSSetConnectionProperty") else { return }
        typealias Connection = @convention(c) () -> Int32
        typealias SetProperty = @convention(c) (Int32, Int32, CFString, CFTypeRef) -> Int32
        let own = unsafeBitCast(connection, to: Connection.self)()
        isAllowed = unsafeBitCast(setProperty, to: SetProperty.self)(own, own, "SetsCursorInBackground" as CFString, kCFBooleanTrue) == 0
    }
}
