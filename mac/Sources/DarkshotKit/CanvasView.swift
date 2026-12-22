import AppKit

/// Shows a `Drawing` on top of its picture and handles typing. The view is in points, the drawing in pixels.
final class CanvasView: NSView {
    private static let tileHeight = 2048

    let drawing: Drawing
    private let tiles: [DrawingTile]
    private var editor: TypingView?

    /// Only this part shows drawings, in picture pixels.
    var clip: CGRect? {
        didSet {
            guard clip != oldValue else { return }
            drawing.limits = clip
            tiles.forEach { $0.clip = clip }
        }
    }

    /// The text box closed, so the owner can take the keyboard back.
    var onTypingEnded: () -> Void = {}

    init(_ drawing: Drawing) {
        self.drawing = drawing
        let picture = drawing.picture
        tiles = stride(from: 0, to: picture.height, by: Self.tileHeight).map { y in
            DrawingTile(drawing, part: CGRect(x: 0, y: y, width: picture.width, height: min(Self.tileHeight, picture.height - y)))
        }
        super.init(frame: .zero)
        tiles.forEach(addSubview)
        drawing.onRedraw = { [weak self] area in self?.tiles.forEach { $0.redraw(area) } }
        drawing.onRetype = { [weak self] in self?.retype($0) }
        drawing.finishTyping = { [weak self] in self?.commitTyping() }
    }

    @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }

    override var isFlipped: Bool { true }
    var isTyping: Bool { editor != nil }

    /// Only the text box takes clicks. Everything else is for whoever owns the canvas.
    override func hitTest(_ point: NSPoint) -> NSView? {
        let hit = super.hitTest(point)
        return hit === self ? nil : hit
    }

    override func setFrameSize(_ size: NSSize) {
        super.setFrameSize(size)
        tiles.forEach { $0.place(pixelsPerPoint) }
    }

    private var pixelsPerPoint: CGFloat { bounds.width > 0 ? CGFloat(drawing.picture.width) / bounds.width : 1 }

    /// The mouse cursor for what's under the mouse, or nil when nothing is.
    var pointedCursor: NSCursor? {
        guard drawing.pointedItem != nil else { return nil }
        if let grip = drawing.pointedGrip { return .resizing(grip) ?? (drawing.isHolding ? .closedHand : .openHand) }
        if drawing.tool == .text && !drawing.isMoving { return .iBeam } // a click changes the text
        return drawing.isHolding ? .closedHand : .pointingHand
    }

    // MARK: Typing

    /// Opens a text box with its first line centered on this pixel.
    func startTyping(at p: CGPoint) {
        let scale = pixelsPerPoint, font = TextAnnotation.font(drawing.shownInk.text / scale)
        let lineHeight = NSLayoutManager().defaultLineHeight(for: font)
        openEditor(at: CGPoint(x: (p.x / scale).rounded(), y: (p.y / scale - lineHeight / 2).rounded()), "")
    }

    /// Opens a text that's already there, with its letters exactly where they were.
    private func retype(_ text: TextAnnotation) {
        drawing.retype(text)
        openEditor(at: CGPoint(x: text.origin.x / pixelsPerPoint, y: text.origin.y / pixelsPerPoint), text.text)
    }

    private func openEditor(at topLeft: CGPoint, _ text: String) {
        let editor = TypingView.make(frame: CGRect(x: topLeft.x, y: topLeft.y, width: 40, height: 20))
        editor.string = text
        editor.setSelectedRange(NSRange(location: (text as NSString).length, length: 0))
        editor.onDone = { [weak self] in self?.commitTyping() }
        self.editor = editor
        addSubview(editor)
        restyleTyping()
        window?.makeFirstResponder(editor)
        drawing.isTyping = true
        drawing.onChange()
    }

    /// Follows the toolbar while typing.
    func restyleTyping() {
        let ink = drawing.shownInk
        editor?.restyle(font: TextAnnotation.font(ink.text / pixelsPerPoint), color: ink.color.nsColor)
    }

    /// Turns what was typed into an annotation. Does nothing when no text box is open.
    func commitTyping() {
        guard let editor else { return }
        self.editor = nil // first, because removing the view calls back here
        let scale = pixelsPerPoint
        let origin = drawing.retyped?.origin ?? CGPoint(x: editor.frame.minX * scale, y: editor.frame.minY * scale)
        let typed = editor.string.replacingOccurrences(of: "\\s+$", with: "", options: .regularExpression)
        editor.removeFromSuperview()
        drawing.isTyping = false
        drawing.place(TextAnnotation(origin: origin, text: typed, ink: drawing.shownInk))
        onTypingEnded()
    }

    /// True when the text box has some text selected, so Copy should copy that.
    var hasTextSelection: Bool { (editor?.selectedRange().length ?? 0) > 0 }

    func type(_ text: String) { editor?.insertText(text, replacementRange: NSRange(location: NSNotFound, length: 0)) }
}

/// One slice of the drawing. A long scrolling capture is more than the graphics card takes in one piece, and slices with
/// nothing on them cost nothing.
private final class DrawingTile: OverlayLayerView {
    private let drawing: Drawing
    private let part: CGRect
    private var scale: CGFloat = 1
    var clip: CGRect? { didSet { needsDisplay = true } }

    /// - Parameter part: in picture pixels.
    init(_ drawing: Drawing, part: CGRect) {
        (self.drawing, self.part) = (drawing, part)
        super.init(frame: .zero)
        isHidden = true
    }

    func place(_ pixelsPerPoint: CGFloat) {
        scale = pixelsPerPoint
        frame = CGRect(x: 0, y: part.minY / scale, width: part.width / scale, height: part.height / scale)
        needsDisplay = true
    }

    func redraw(_ area: CGRect) {
        let hit = area.intersection(part)
        guard !hit.isEmpty else { return }
        let drafts: [Drawable?] = [drawing.draft, drawing.preview, drawing.brush, drawing.marks]
        isHidden = !(drawing.items + drafts.compactMap { $0 }).contains { $0.bounds.intersects(part) }
        setNeedsDisplay(CGRect(x: hit.minX / scale, y: (hit.minY - part.minY) / scale, width: hit.width / scale, height: hit.height / scale).insetBy(dx: -2, dy: -2))
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        context.scaleBy(x: 1 / scale, y: 1 / scale)
        context.translateBy(x: 0, y: -part.minY)
        if let clip { context.clip(to: clip) }
        let dirty = CGRect(x: dirtyRect.minX * scale, y: dirtyRect.minY * scale + part.minY, width: dirtyRect.width * scale, height: dirtyRect.height * scale)
        for item in drawing.items where item !== drawing.retyped && item.bounds.intersects(dirty) { item.draw(in: context) }
        drawing.draft?.draw(in: context)
        drawing.brush?.draw(in: context)
        drawing.marks?.draw(in: context)
        if let preview = drawing.preview {
            context.setAlpha(0.65)
            context.beginTransparencyLayer(auxiliaryInfo: nil) // fades it as a whole
            preview.draw(in: context)
            context.endTransparencyLayer()
        }
    }
}

/// A text box without any padding, so the letters don't move when they turn into an annotation. Grows as you type.
final class TypingView: NSTextView {
    var onDone: () -> Void = {}
    private var storage: NSTextStorage? // a text view doesn't keep its own text alive

    static func make(frame: CGRect) -> TypingView {
        let storage = NSTextStorage(), layout = NSLayoutManager()
        let container = NSTextContainer(size: CGSize(width: 100_000, height: 100_000))
        container.lineFragmentPadding = 0
        storage.addLayoutManager(layout)
        layout.addTextContainer(container)

        let view = TypingView(frame: frame, textContainer: container)
        view.storage = storage
        view.textContainerInset = .zero
        view.drawsBackground = false
        view.isRichText = false
        view.allowsUndo = true
        view.isVerticallyResizable = false
        view.isHorizontallyResizable = false
        view.focusRingType = .none
        view.wantsLayer = true
        view.isAutomaticQuoteSubstitutionEnabled = false
        view.isAutomaticDashSubstitutionEnabled = false
        view.isAutomaticTextReplacementEnabled = false
        view.isAutomaticSpellingCorrectionEnabled = false
        view.isContinuousSpellCheckingEnabled = false
        return view
    }

    func restyle(font: NSFont, color: NSColor) {
        self.font = font
        textColor = color
        insertionPointColor = color
        typingAttributes = [.font: font, .foregroundColor: color]
        fit()
    }

    override func didChangeText() {
        super.didChangeText()
        fit()
    }

    private func fit() {
        guard let layoutManager, let textContainer else { return }
        layoutManager.ensureLayout(for: textContainer)
        let used = layoutManager.usedRect(for: textContainer), line = layoutManager.defaultLineHeight(for: font ?? .systemFont(ofSize: 20))
        setFrameSize(CGSize(width: max(used.width, line) + 6, height: max(used.height, line)))
        needsDisplay = true
    }

    /// A dashed outline, to show where the text box is.
    override func draw(_ dirtyRect: NSRect) {
        super.draw(dirtyRect)
        let outline = NSBezierPath(rect: bounds.insetBy(dx: 0.5, dy: 0.5))
        outline.setLineDash([4, 3], count: 2, phase: 0)
        Theme.accent.setStroke()
        outline.stroke()
    }

    override func keyDown(with event: NSEvent) {
        let isEsc = event.keyCode == 53, isCommandReturn = event.keyCode == 36 && event.modifierFlags.contains(.command)
        if isEsc || isCommandReturn { onDone() } else { super.keyDown(with: event) }
    }
}
