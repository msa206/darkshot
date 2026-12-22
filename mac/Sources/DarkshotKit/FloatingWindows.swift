import AppKit

/// A small always-on-top window that never takes the keyboard.
class FloatingWindow: NSPanel {
    init(_ content: NSView, frame: CGRect, ignoresMouse: Bool = false) {
        super.init(contentRect: frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        level = .screenSaver
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        isOpaque = false
        hasShadow = false
        backgroundColor = .clear
        ignoresMouseEvents = ignoresMouse
        contentView = content
        setFrame(frame, display: true)
    }

    override var canBecomeKey: Bool { false }
}

/// A short message in the corner. There's only ever one.
@MainActor
enum Toast {
    private static var current: FloatingWindow?
    private static var timer: Timer?

    /// - Parameters:
    ///   - file: clicking the message shows this file in Finder.
    ///   - isProblem: stays longer and stands out.
    static func show(_ title: String, _ detail: String? = nil, swatch: RGB? = nil, file: URL? = nil, isProblem: Bool = false) {
        close()
        let panel = ToastView(title, detail, swatch: swatch, isProblem: isProblem) {
            close()
            if let file { NSWorkspace.shared.activateFileViewerSelecting([file]) }
        }
        let room: CGFloat = 16, holder = NSView(frame: CGRect(x: 0, y: 0, width: panel.frame.width + room * 2, height: panel.frame.height + room * 2))
        panel.setFrameOrigin(CGPoint(x: room, y: room))
        holder.addSubview(panel)
        let screen = NSScreen.withMouse.visibleFrame
        let window = FloatingWindow(holder, frame: CGRect(x: screen.maxX - holder.frame.width, y: screen.minY, width: holder.frame.width, height: holder.frame.height))
        window.title = "Darkshot message"
        window.orderFrontRegardless()
        current = window
        timer = .scheduledTimer(withTimeInterval: isProblem ? 7 : 2.4, repeats: true) { _ in
            MainActor.assumeIsolated { if let current, !current.frame.contains(NSEvent.mouseLocation) { close() } }
        }
    }

    static func close() {
        timer?.invalidate()
        current?.close()
        (timer, current) = (nil, nil)
    }

    private final class ToastView: FloatingView {
        private let onClick: () -> Void

        init(_ title: String, _ detail: String?, swatch: RGB?, isProblem: Bool, onClick: @escaping () -> Void) {
            self.onClick = onClick
            super.init()
            func label(_ text: NSAttributedString, lines: Int) -> NSTextField {
                let field = NSTextField(labelWithAttributedString: text)
                field.maximumNumberOfLines = lines
                field.lineBreakMode = .byWordWrapping
                field.cell?.truncatesLastVisibleLine = true
                field.preferredMaxLayoutWidth = 340
                field.widthAnchor.constraint(lessThanOrEqualToConstant: 340).isActive = true
                return field
            }
            let texts = NSStackView(views: [label(Theme.label(title, size: 13, color: isProblem ? Theme.warning : Theme.text, bold: true), lines: 2)])
            if let detail, !detail.isEmpty { texts.addArrangedSubview(label(Theme.label(detail, size: 12, color: Theme.muted), lines: 4)) }
            texts.orientation = .vertical
            texts.alignment = .leading
            texts.spacing = 2
            let row = NSStackView(views: [texts])
            if let swatch {
                let box = NSView()
                box.wantsLayer = true
                box.layer?.backgroundColor = swatch.cgColor
                box.layer?.cornerRadius = 5
                box.layer?.borderWidth = 1
                box.layer?.borderColor = Theme.line.cgColor
                box.widthAnchor.constraint(equalToConstant: 22).isActive = true
                box.heightAnchor.constraint(equalToConstant: 22).isActive = true
                row.insertArrangedSubview(box, at: 0)
                row.spacing = 12
            }
            fill(with: row, padding: 13)
        }

        override func hitTest(_ point: NSPoint) -> NSView? { super.hitTest(point) == nil ? nil : self }
        override func mouseUp(with event: NSEvent) { onClick() }
    }
}

/// A line around an area of the screen, just outside of it. Clicks and scrolling go through.
private final class AreaFrame: FloatingWindow {
    private let border = NSView()

    /// - Parameter area: in AppKit's desktop coordinates, which count from the bottom.
    init(_ area: CGRect) {
        super.init(border, frame: area.insetBy(dx: -3, dy: -3), ignoresMouse: true)
        border.wantsLayer = true
        border.layer?.borderWidth = 3
        border.layer?.cornerRadius = 2
        paint(Theme.accent)
        orderFrontRegardless()
    }

    func paint(_ color: NSColor) { border.layer?.borderColor = color.cgColor }
}

/// A row of text and buttons next to an area of the screen: under it, or else above it, or else inside.
private final class AreaPill: FloatingWindow {
    init(_ title: String, _ parts: [NSView], near area: CGRect, on screen: NSScreen) {
        let row = NSStackView(views: parts)
        row.spacing = 10
        let panel = FloatingView(), room: CGFloat = 12
        panel.fill(with: row, padding: 8)
        let holder = NSView(frame: CGRect(x: 0, y: 0, width: panel.frame.width + room * 2, height: panel.frame.height + room * 2))
        panel.setFrameOrigin(CGPoint(x: room, y: room))
        holder.addSubview(panel)

        let visible = screen.visibleFrame, size = holder.frame.size
        var y = area.minY - size.height
        if y < visible.minY { y = area.maxY }
        if y + size.height > visible.maxY { y = visible.minY }
        super.init(holder, frame: CGRect(x: max(visible.minX, min(area.midX - size.width / 2, visible.maxX - size.width)).rounded(), y: y.rounded(), width: size.width, height: size.height))
        self.title = title
        orderFrontRegardless()
    }

    /// Text that keeps its width, so the buttons stay where they are.
    static func text(_ text: String, width: CGFloat) -> NSTextField {
        let field = NSTextField(labelWithAttributedString: Theme.label(text, size: 13))
        field.widthAnchor.constraint(equalToConstant: width).isActive = true
        return field
    }
}

/// Shown during a scrolling capture: a frame around the area, and a pill that says what to do and how tall the picture is.
@MainActor
final class ScrollHud {
    private static let start = "Scroll down inside the frame"
    private let frame: AreaFrame, pill: AreaPill
    private let text = AreaPill.text(ScrollHud.start, width: 225) // as wide as the longest message
    private let startHeight: Int

    /// - Parameter area: in AppKit's desktop coordinates, which count from the bottom.
    init(area: CGRect, screen: NSScreen, done: @escaping () -> Void) {
        startHeight = Int((area.height * screen.backingScaleFactor).rounded())
        frame = AreaFrame(area)
        pill = AreaPill("Darkshot scrolling", [text, IconButton("Done", keys: "↩", symbol: "return", title: "Done", action: done)], near: area, on: screen)
    }

    /// - Parameters:
    ///   - height: in pixels, so far.
    ///   - lost: the page went by too fast to follow.
    func update(_ height: Int, lost: Bool) {
        let message = lost ? "Too fast. Scroll back up a little" : height <= startHeight ? Self.start : "Keep scrolling. \(height.formatted()) px so far"
        text.attributedStringValue = Theme.label(message, size: 13, color: lost ? Theme.warning : Theme.text)
        frame.paint(lost ? Theme.warning : Theme.accent)
    }

    func close() {
        frame.close()
        pill.close()
    }
}

/// Shown while recording a GIF: a frame around the area, and a pill with the time, the size of the file and the buttons.
@MainActor
final class RecordHud {
    private let frame: AreaFrame, pill: AreaPill
    private let dot = NSView(), text = AreaPill.text("Starting in 3", width: 110)

    /// - Parameters:
    ///   - area: in AppKit's desktop coordinates, which count from the bottom.
    ///   - keys: what stops it too, for the button.
    init(area: CGRect, screen: NSScreen, keys: String?, stop: @escaping () -> Void, discard: @escaping () -> Void) {
        dot.wantsLayer = true
        dot.layer?.cornerRadius = 5
        dot.layer?.backgroundColor = Theme.accent.cgColor
        dot.widthAnchor.constraint(equalToConstant: 10).isActive = true
        dot.heightAnchor.constraint(equalToConstant: 10).isActive = true
        frame = AreaFrame(area)
        pill = AreaPill("Darkshot recording", [
            dot, text,
            IconButton("Stop", keys: keys ?? "", symbol: "stop.fill", title: keys.map { "Stop (\($0))" } ?? "Stop", action: stop),
            IconButton("Discard", keys: "", symbol: "trash", title: "Discard", isPrimary: false, action: discard),
        ], near: area, on: screen)
    }

    func countDown(_ seconds: Int) { text.attributedStringValue = Theme.label("Starting in \(seconds)", size: 13) }

    /// - Parameters:
    ///   - time: how long it has been filming, in seconds.
    ///   - bytes: the size of the file so far.
    func update(_ time: TimeInterval, _ bytes: Int) {
        text.attributedStringValue = Theme.label("\(Int(time) / 60):\(String(format: "%02d", Int(time) % 60))   \(Self.sizeText(bytes))", size: 13)
        dot.layer?.backgroundColor = Theme.recording.cgColor
        frame.paint(Theme.recording)
    }

    func close() {
        frame.close()
        pill.close()
    }

    nonisolated static func sizeText(_ bytes: Int) -> String {
        bytes < 1_000_000 ? "\(max(1, bytes / 1000)) KB" : String(format: "%.1f MB", Double(bytes) / 1e6)
    }
}
