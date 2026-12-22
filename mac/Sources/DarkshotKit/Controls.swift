import AppKit

/// The dark rounded panel everything floats on.
class FloatingView: NSView {
    init() {
        super.init(frame: .zero)
        wantsLayer = true
        layer?.backgroundColor = Theme.surface.cgColor
        layer?.borderColor = Theme.line.cgColor
        layer?.borderWidth = 1
        layer?.cornerRadius = 10
        let shadow = NSShadow()
        shadow.shadowColor = NSColor.black.withAlphaComponent(0.45)
        shadow.shadowBlurRadius = 9
        shadow.shadowOffset = CGSize(width: 0, height: -3)
        self.shadow = shadow
    }

    @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }

    override var isFlipped: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    // A click on the panel itself must not reach the screenshot under it.
    override func mouseDown(with event: NSEvent) {}
    override func mouseDragged(with event: NSEvent) {}
    override func mouseUp(with event: NSEvent) {}
    override func rightMouseUp(with event: NSEvent) {}

    /// Puts the view inside with some room around it and takes its size.
    func fill(with content: NSView, padding: CGFloat) {
        content.translatesAutoresizingMaskIntoConstraints = false
        addSubview(content)
        NSLayoutConstraint.activate([
            content.leadingAnchor.constraint(equalTo: leadingAnchor, constant: padding), content.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -padding),
            content.topAnchor.constraint(equalTo: topAnchor, constant: padding), content.bottomAnchor.constraint(equalTo: bottomAnchor, constant: -padding),
        ])
        setFrameSize(fittingSize)
    }
}

/// A toolbar button. It never takes the keyboard, so shortcuts keep working after a click.
final class IconButton: NSView {
    let label: String
    let keys: String
    private let symbol: String?
    private let title: String?
    private let isPrimary: Bool
    private let action: () -> Void
    private var isHovered = false, isPressed = false

    /// The mouse came or went. The toolbar shows the label.
    var onHover: (Bool) -> Void = { _ in }
    /// Draws something instead of a symbol.
    var drawContent: ((CGRect) -> Void)?

    var isActive = false { didSet { needsDisplay = true } }
    var isEnabled = true { didSet { needsDisplay = true } }

    /// - Parameters:
    ///   - title: shown next to the symbol.
    ///   - isPrimary: a button with a title stands out, unless this says no.
    init(_ label: String, keys: String, symbol: String?, title: String? = nil, isPrimary: Bool = true, action: @escaping () -> Void) {
        (self.label, self.keys, self.symbol, self.title, self.action) = (label, keys, symbol, title, action)
        self.isPrimary = isPrimary && title != nil
        super.init(frame: .zero)
        setFrameSize(intrinsicContentSize)
        setAccessibilityElement(true)
        setAccessibilityRole(.button)
        setAccessibilityLabel(label)
        // Works without the app being in front, because the overlay never brings it there.
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
    }

    @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }

    override var intrinsicContentSize: NSSize {
        NSSize(width: title.map { max(78, ceil(Theme.label($0, size: 13, bold: true).size().width) + 44) } ?? 32, height: 32)
    }

    override var isFlipped: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func accessibilityPerformPress() -> Bool { action(); return true }

    override func mouseEntered(with event: NSEvent) { setHover(true) }
    override func mouseExited(with event: NSEvent) { setHover(false) }

    private func setHover(_ on: Bool) {
        isHovered = on
        needsDisplay = true
        if on { NSCursor.arrow.set() }
        onHover(on)
    }

    override func mouseDown(with event: NSEvent) {
        isPressed = isEnabled
        onHover(false)
    }

    override func mouseUp(with event: NSEvent) {
        let inside = bounds.contains(convert(event.locationInWindow, from: nil))
        if isPressed && inside { action() }
        isPressed = false
    }

    override func draw(_ dirtyRect: NSRect) {
        let back: NSColor? = isPrimary ? (isHovered ? Theme.accentHover : Theme.accent) : isActive ? Theme.accent : isHovered && isEnabled ? Theme.hover : nil
        if let back {
            back.setFill()
            NSBezierPath(roundedRect: bounds, xRadius: 7, yRadius: 7).fill()
        }
        if let drawContent { drawContent(bounds); return }

        let ink = (isPrimary || isActive ? Theme.onAccent : Theme.text).withAlphaComponent(isEnabled ? 1 : 0.32)
        let text = title.map { Theme.label($0, size: 13, color: ink, bold: true) }
        let textWidth = text.map { $0.size().width + 7 } ?? 0
        let style = NSImage.SymbolConfiguration(pointSize: 14.5, weight: .medium).applying(.init(paletteColors: [ink]))
        guard let symbol, let icon = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)?.withSymbolConfiguration(style) else { return }
        let x = (bounds.width - icon.size.width - textWidth) / 2
        icon.draw(in: CGRect(x: x, y: (bounds.height - icon.size.height) / 2, width: icon.size.width, height: icon.size.height), from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        text?.draw(at: CGPoint(x: x + icon.size.width + 7, y: (bounds.height - text!.size().height) / 2))
    }
}

/// A row or column of buttons with small labels that show up after a short hover.
class Strip: FloatingView {
    /// Shows or hides the label for a button. The owner does it, because only the owner knows where there's room.
    var onTip: (IconButton?) -> Void = { _ in }
    private var tipTimer: Timer?

    /// - Parameter views: buttons, separators, and stacks with more buttons.
    fileprivate func build(_ views: [NSView], vertical: Bool) {
        fill(with: Self.stack(views, vertical: vertical), padding: 5)
        let nested = views.compactMap { $0 as? NSStackView }.flatMap(\.arrangedSubviews)
        for case let button as IconButton in views + nested {
            button.onHover = { [weak self, weak button] on in
                self?.tipTimer?.invalidate()
                guard on else { self?.onTip(nil); return }
                self?.tipTimer = .scheduledTimer(withTimeInterval: 0.35, repeats: false) { _ in
                    MainActor.assumeIsolated { self?.onTip(button) }
                }
            }
        }
    }

    fileprivate static func stack(_ views: [NSView], vertical: Bool) -> NSStackView {
        let stack = NSStackView(views: views)
        stack.orientation = vertical ? .vertical : .horizontal
        stack.spacing = 2
        return stack
    }

    fileprivate static func separator(vertical: Bool) -> NSView {
        let line = NSView()
        line.wantsLayer = true
        line.layer?.backgroundColor = Theme.line.cgColor
        line.widthAnchor.constraint(equalToConstant: vertical ? 20 : 1).isActive = true
        line.heightAnchor.constraint(equalToConstant: vertical ? 1 : 20).isActive = true
        return line
    }
}

/// Drawing tools, color and size, undo and redo. Without a drawing tool, what's already drawn can be changed.
final class ToolStrip: Strip {
    private let drawing: Drawing
    private var tools: [(tool: Tool, button: IconButton)] = []
    private(set) var stamps: [(stamp: Stamp, button: IconButton)] = []
    private let select: IconButton, undo: IconButton, redo: IconButton
    let swatch: IconButton

    /// The stamps to choose from, right after their button while it's on, and how big the toolbar is without and with them.
    private var drawer = NSStackView()
    private var closedSize = CGSize.zero, openSize = CGSize.zero

    init(_ drawing: Drawing, vertical: Bool, onPalette: @escaping () -> Void) {
        self.drawing = drawing
        swatch = IconButton("Color and size", keys: "Scroll to resize", symbol: nil, action: onPalette)
        select = IconButton("Move and change", keys: "V", symbol: "cursorarrow") { drawing.tool = nil }
        undo = IconButton("Undo", keys: "⌘Z", symbol: "arrow.uturn.backward") { drawing.undo() }
        redo = IconButton("Redo", keys: "⇧⌘Z", symbol: "arrow.uturn.forward") { drawing.redo() }
        super.init()
        tools = Tool.allCases.map { tool in
            (tool, IconButton(tool.label, keys: tool.key.uppercased(), symbol: tool.symbol) { drawing.toggle(tool) })
        }
        swatch.drawContent = { [weak drawing] bounds in
            guard let drawing else { return }
            let middle = CGPoint(x: bounds.midX, y: bounds.midY), dot = (8 + CGFloat(drawing.size) * 0.5) / 2
            Theme.line.setStroke()
            let ring = NSBezierPath(ovalIn: CGRect(x: middle.x - 11, y: middle.y - 11, width: 22, height: 22))
            ring.lineWidth = 1.5
            ring.stroke()
            drawing.color.nsColor.setFill()
            NSBezierPath(ovalIn: CGRect(x: middle.x - dot, y: middle.y - dot, width: dot * 2, height: dot * 2)).fill()
        }
        stamps = Stamp.allCases.enumerated().map { i, stamp in
            let button = IconButton(stamp.name, keys: String(i + 1), symbol: nil) { drawing.stamp = stamp }
            button.drawContent = { bounds in
                guard let context = NSGraphicsContext.current?.cgContext else { return }
                let middle = stamp == .pointer ? CGPoint(x: bounds.midX - 6.4, y: bounds.midY - 10) : CGPoint(x: bounds.midX, y: bounds.midY)
                StampAnnotation(center: middle, stamp: stamp, ink: Ink(color: RGB(0), size: 4, scale: 9 / 17)).draw(in: context) // 9 points around the middle
            }
            return (stamp, button)
        }
        drawer = Self.stack(stamps.map(\.button), vertical: vertical)
        drawer.wantsLayer = true
        drawer.layer?.backgroundColor = Theme.hover.cgColor
        drawer.layer?.cornerRadius = 7
        drawer.isHidden = true

        var views: [NSView] = tools.map(\.button)
        views.insert(drawer, at: (tools.firstIndex { $0.tool == .stamp } ?? 0) + 1)
        views.insert(select, at: 0)
        views += [Self.separator(vertical: vertical), swatch, Self.separator(vertical: vertical), undo, redo]
        build(views, vertical: vertical)
        closedSize = frame.size
        let extra = CGFloat(stamps.count) * 34 // each button is 32, with 2 between them
        openSize = CGSize(width: closedSize.width + (vertical ? 0 : extra), height: closedSize.height + (vertical ? extra : 0))
        refresh()
    }

    func refresh() {
        select.isActive = drawing.tool == nil
        for (tool, button) in tools { button.isActive = tool == drawing.tool }
        for (stamp, button) in stamps { button.isActive = stamp == drawing.stamp }
        let isOpen = drawing.tool == .stamp
        if drawer.isHidden == isOpen {
            drawer.isHidden = !isOpen
            setFrameSize(isOpen ? openSize : closedSize)
        }
        swatch.needsDisplay = true
        undo.isEnabled = drawing.canUndo
        redo.isEnabled = drawing.canRedo
    }
}

/// What to do with the finished picture.
final class ActionStrip: Strip {
    init(_ actions: [OverlayAction], choose: @escaping (OverlayAction) -> Void) {
        super.init()
        var views: [NSView] = []
        for action in actions {
            let (label, keys, symbol): (String, String, String) = switch action {
            case .scroll: ("Scrolling capture", "S", "chevron.down.2")
            case .record: ("Record a GIF", "F", "video")
            case .grabText: ("Copy the text in it", "G", "text.viewfinder")
            case .copyPath: ("Save and copy file path", "⇧⌘C", "link")
            case .save: ("Save", "⌘S", "square.and.arrow.down")
            case .copy: ("Copy", "⌘C", "doc.on.doc")
            default: ("Close", "Esc", "xmark")
            }
            if action == .copyPath && !views.isEmpty { views.append(Self.separator(vertical: false)) }
            views.append(IconButton(label, keys: keys, symbol: symbol, title: action == .copy ? "Copy" : nil) { choose(action) })
        }
        build(views, vertical: false)
    }
}

/// The small label next to a button.
final class TipView: FloatingView {
    private let text = NSTextField(labelWithString: "")

    override init() {
        super.init()
        layer?.cornerRadius = 6
        isHidden = true
        addSubview(text)
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    /// - Parameter beside: next to the button instead of under it.
    func show(_ button: IconButton, in host: NSView, beside: Bool) {
        let label = NSMutableAttributedString(attributedString: Theme.label(button.label, size: 12.5))
        label.append(Theme.label("   " + button.keys, size: 12.5, color: Theme.muted))
        text.attributedStringValue = label
        text.sizeToFit()
        let size = CGSize(width: ceil(text.frame.width) + 16, height: ceil(text.frame.height) + 10)
        text.setFrameOrigin(CGPoint(x: 8, y: 5))

        let at = button.convert(button.bounds, to: host), screen = host.bounds, gap: CGFloat = 10
        var origin: CGPoint
        if beside {
            origin = CGPoint(x: at.maxX + gap + size.width <= screen.maxX ? at.maxX + gap : at.minX - gap - size.width, y: at.midY - size.height / 2)
        } else {
            origin = CGPoint(x: at.midX - size.width / 2, y: at.maxY + gap + size.height <= screen.maxY ? at.maxY + gap : at.minY - gap - size.height)
        }
        origin.x = max(0, min(origin.x, screen.maxX - size.width)).rounded()
        origin.y = max(0, min(origin.y, screen.maxY - size.height)).rounded()
        frame = CGRect(origin: origin, size: size)
        isHidden = false
    }
}

/// Color swatches, a box for any other color, and the size slider.
final class Palette: FloatingView, NSTextFieldDelegate {
    private let drawing: Drawing
    private var swatches: [Swatch] = []
    private let hex = NSTextField()
    private let slider = NSSlider(value: 4, minValue: 1, maxValue: 20, target: nil, action: nil)
    private let sizeLabel = NSTextField(labelWithString: "")

    /// Enter or Esc in the hex box: the owner can take the keyboard back.
    var onDone: () -> Void = {}

    init(_ drawing: Drawing) {
        self.drawing = drawing
        super.init()
        isHidden = true
        swatches = Theme.inks.map { ink in Swatch(ink.name, ink.color) { drawing.color = ink.color } }

        hex.delegate = self
        hex.appearance = NSAppearance(named: .darkAqua)
        hex.font = .monospacedDigitSystemFont(ofSize: 12.5, weight: .regular)
        hex.setAccessibilityLabel("Hex color")
        hex.widthAnchor.constraint(equalToConstant: 84).isActive = true

        slider.appearance = NSAppearance(named: .darkAqua)
        slider.target = self
        slider.action = #selector(sliderMoved)
        slider.setAccessibilityLabel("Size")
        slider.widthAnchor.constraint(equalToConstant: 100).isActive = true
        sizeLabel.alignment = .right
        sizeLabel.widthAnchor.constraint(equalToConstant: 18).isActive = true

        func caption(_ text: String) -> NSTextField { NSTextField(labelWithAttributedString: Theme.label(text, size: 12.5, color: Theme.muted)) }
        func row(_ views: [NSView], spacing: CGFloat) -> NSStackView {
            let stack = NSStackView(views: views)
            stack.spacing = spacing
            return stack
        }
        let column = NSStackView(views: [
            row(Array(swatches.prefix(5)), spacing: 0), row(Array(swatches.suffix(5)), spacing: 0),
            row([caption("Hex"), hex], spacing: 8), row([caption("Size"), slider, sizeLabel], spacing: 8),
        ])
        column.orientation = .vertical
        column.alignment = .leading
        column.spacing = 8
        column.setCustomSpacing(0, after: column.views[0])
        fill(with: column, padding: 10)
        refresh()
    }

    func refresh() {
        for swatch in swatches { swatch.isChosen = swatch.color == drawing.color }
        if hex.currentEditor() == nil { hex.stringValue = drawing.color.hex }
        slider.integerValue = drawing.size
        sizeLabel.attributedStringValue = Theme.label(String(drawing.size), size: 12.5, color: Theme.muted)
    }

    @objc private func sliderMoved() { drawing.size = slider.integerValue }

    func controlTextDidChange(_ notification: Notification) {
        // Wait for all six digits: "#abc" on the way to "#abcdef" shouldn't flash another color.
        if hex.stringValue.filter(\.isHexDigit).count == 6, let color = RGB(hex: hex.stringValue) { drawing.color = color }
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy command: Selector) -> Bool {
        guard command == #selector(NSResponder.insertNewline(_:)) || command == #selector(NSResponder.cancelOperation(_:)) else { return false }
        if command == #selector(NSResponder.insertNewline(_:)), let color = RGB(hex: hex.stringValue) { drawing.color = color }
        onDone()
        return true
    }

    private final class Swatch: NSView {
        let color: RGB
        private let action: () -> Void
        var isChosen = false { didSet { needsDisplay = true } }

        init(_ name: String, _ color: RGB, action: @escaping () -> Void) {
            (self.color, self.action) = (color, action)
            super.init(frame: .zero)
            setAccessibilityElement(true)
            setAccessibilityRole(.button)
            setAccessibilityLabel(name)
        }

        @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }

        override var intrinsicContentSize: NSSize { NSSize(width: 30, height: 30) }
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
        override func mouseDown(with event: NSEvent) { action() }
        override func accessibilityPerformPress() -> Bool { action(); return true }

        override func draw(_ dirtyRect: NSRect) {
            color.nsColor.setFill()
            Theme.line.setStroke()
            let dot = NSBezierPath(ovalIn: bounds.insetBy(dx: 5.5, dy: 5.5))
            dot.fill()
            dot.stroke()
            guard isChosen else { return }
            Theme.text.setStroke()
            let ring = NSBezierPath(ovalIn: bounds.insetBy(dx: 2, dy: 2))
            ring.lineWidth = 2
            ring.stroke()
        }
    }
}
