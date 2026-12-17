import AppKit

/// The overlay on every screen at once: one borderless window per screen, each with an `OverlayView`.
@MainActor
final class Overlay {
    private(set) var screens: [(shot: ScreenShot, view: OverlayView, window: OverlayWindow)] = []
    var onFinish: (ScreenShot, OverlayResult) -> Void = { _, _ in }

    init(_ shots: [ScreenShot], mode: OverlayMode, ink: RGB) {
        BackgroundCursor.allow()
        screens = shots.map { shot in
            let view = OverlayView(picture: shot.picture, scale: shot.scale, mode: mode, ink: ink)
            return (shot, view, OverlayWindow(view, on: shot.screen))
        }
        for (shot, view, _) in screens {
            view.onFinish = { [weak self] in self?.onFinish(shot, $0) }
            view.onSelect = { [weak self, weak view] in self?.screens.forEach { if $0.view !== view { $0.view.clearSelection() } } }
            view.onSwitch = { [weak self, weak view] mode in self?.screens.forEach { if $0.view !== view { $0.view.setMode(mode) } } }
        }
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

    func setMode(_ mode: OverlayMode) { screens.forEach { $0.view.setMode(mode) } }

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
