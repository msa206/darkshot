import AppKit

/// The same tools and shortcuts in a window, for a picture that can't be shown where it was taken: a scrolling capture is
/// too tall, and the screens may have changed before a screenshot is opened again.
@MainActor
final class Editor: NSObject, NSWindowDelegate {
    private let picture: PixelBuffer, scale: CGFloat
    let drawing: Drawing
    let window: NSWindow
    private let page: PageView
    private let onFinish: (OverlayResult) -> Void
    private var isFinished = false

    /// - Parameters:
    ///   - scale: picture pixels per point, so that 100% looks like the original.
    ///   - items: what's already drawn on it.
    ///   - onFinish: called once. Closing the window counts as Cancel.
    init(_ picture: PixelBuffer, scale: CGFloat, ink: RGB, items: [Annotation] = [], onFinish: @escaping (OverlayResult) -> Void) {
        (self.picture, self.scale, self.onFinish) = (picture, scale, onFinish)
        drawing = Drawing(picture: picture, ink: ink, scale: scale)
        page = PageView(drawing, scale: scale)
        drawing.load(items)
        let screen = NSScreen.withMouse.visibleFrame
        let size = CGSize(width: max(920, min(page.frame.width + 60, screen.width * 0.9)), height: screen.height * 0.88)
        window = NSWindow(contentRect: CGRect(x: screen.midX - size.width / 2, y: screen.midY - size.height / 2, width: size.width, height: size.height),
                          styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        super.init()

        window.title = "Screenshot, \(picture.width) × \(picture.height)"
        window.isReleasedWhenClosed = false
        window.minSize = CGSize(width: 900, height: 320) // room for the toolbar with the stamps open
        window.appearance = NSAppearance(named: .darkAqua)
        window.delegate = self

        let root = EditorRoot(page: page, drawing: drawing) { [weak self] in self?.choose($0) }
        window.contentView = root
        root.onClose = { [weak self] in self?.window.performClose(nil) }
        page.onTakeKeyboard = { [weak root] in root?.window?.makeFirstResponder(root) }
        window.makeFirstResponder(root)
    }

    private func choose(_ action: OverlayAction) {
        page.canvas.commitTyping()
        isFinished = true
        onFinish(OverlayResult(action: action, area: picture.bounds, annotations: drawing.items))
        window.close()
    }

    func windowWillClose(_ notification: Notification) {
        if !isFinished { onFinish(OverlayResult(action: .cancel, area: picture.bounds, annotations: [])) }
        isFinished = true
        window.contentView = nil // AppKit can hold on to a closed window, and this one has a very big picture in it
    }
}

/// The toolbars on top, the page below, and the palette over both.
private final class EditorRoot: NSView {
    private let page: PageView, drawing: Drawing
    private let scroller = NSScrollView(), tip = TipView(), palette: Palette
    private var tools: ToolStrip!, actions: ActionStrip!
    private let choose: (OverlayAction) -> Void
    var onClose: () -> Void = {}

    init(page: PageView, drawing: Drawing, choose: @escaping (OverlayAction) -> Void) {
        (self.page, self.drawing, self.choose, palette) = (page, drawing, choose, Palette(drawing))
        super.init(frame: .zero)
        wantsLayer = true
        layer?.backgroundColor = RGB(0x121315).cgColor
        tools = ToolStrip(drawing, vertical: false) { [weak self] in self?.togglePalette() }
        actions = ActionStrip([.grabText, .copyPath, .save, .copy], choose: choose)
        tools.onTip = { [weak self] in self?.showTip($0) }
        actions.onTip = { [weak self] in self?.showTip($0) }
        palette.onDone = { [weak self] in self?.window?.makeFirstResponder(self) }

        scroller.contentView = CenteringClipView()
        scroller.documentView = page
        scroller.hasVerticalScroller = true
        scroller.hasHorizontalScroller = true
        scroller.drawsBackground = false
        scroller.allowsMagnification = true // pinch, or ⌘ with the scroll wheel
        scroller.minMagnification = 0.1
        scroller.maxMagnification = 4
        for view in [scroller, tools, actions, palette, tip] as [NSView] { addSubview(view) }
        drawing.onChange = { [weak self] in
            guard let self else { return }
            tools.refresh()
            palette.refresh()
            self.page.canvas.restyleTyping() // self.page, because plain "page" would keep it alive forever
            self.page.resetCursor()
        }
    }

    @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }

    override func layout() {
        super.layout()
        tools.setFrameOrigin(CGPoint(x: 12, y: 12))
        actions.setFrameOrigin(CGPoint(x: bounds.width - 12 - actions.frame.width, y: 12))
        let top = tools.frame.maxY + 12
        scroller.frame = CGRect(x: 0, y: top, width: bounds.width, height: bounds.height - top)
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        layoutSubtreeIfNeeded()
        // Wider than the window: shrink to fit. Otherwise show it at its real size.
        scroller.magnification = min(1, (scroller.bounds.width - 24) / page.frame.width)
        page.scroll(.zero)
    }

    override func scrollWheel(with event: NSEvent) {
        guard event.modifierFlags.contains(.command) else { super.scrollWheel(with: event); return }
        scroller.setMagnification(scroller.magnification * (1 + event.scrollingDeltaY * 0.01), centeredAt: page.convert(event.locationInWindow, from: nil))
    }

    private func showTip(_ button: IconButton?) {
        if let button, palette.isHidden { tip.show(button, in: self, beside: false) } else { tip.isHidden = true }
    }

    private func togglePalette() {
        tip.isHidden = true
        palette.isHidden.toggle()
        let swatch = tools.swatch.convert(tools.swatch.bounds, to: self)
        palette.setFrameOrigin(CGPoint(x: (swatch.midX - palette.frame.width / 2).rounded(), y: (swatch.maxY + 14).rounded()))
    }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        guard event.type == .keyDown, event.modifierFlags.contains(.command) else { return false }
        if window?.firstResponder is NSTextView {
            let isOutput = page.canvas.isTyping && !page.canvas.hasTextSelection && ["c", "s"].contains(event.charactersIgnoringModifiers?.lowercased())
            guard isOutput else { return false }
            page.canvas.commitTyping()
        }
        return press(event)
    }

    override func keyDown(with event: NSEvent) { if !press(event) { super.keyDown(with: event) } }

    private func press(_ event: NSEvent) -> Bool {
        let mods = event.modifierFlags.intersection([.command, .shift, .option, .control]), character = event.charactersIgnoringModifiers?.lowercased().first
        if event.keyCode == 53 {
            if !palette.isHidden { palette.isHidden = true }
            else if drawing.cancelDraft() { page.resetCursor() }
            else if drawing.selected != nil { drawing.selected = nil }
            else { onClose() }
            return true
        }
        if let arrow = Shortcuts.arrow(event.keyCode, mods) { return drawing.nudge(arrow.x, arrow.y) }
        if let action = Shortcuts.action(code: event.keyCode, character: character, mods) { choose(action); return true }
        return Shortcuts.edit(code: event.keyCode, character, mods, drawing, isRepeat: event.isARepeat)
    }
}

/// Keeps a page that's narrower than the window in the middle.
private final class CenteringClipView: NSClipView {
    override init(frame: NSRect) {
        super.init(frame: frame)
        drawsBackground = false
    }

    @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }

    override func constrainBoundsRect(_ proposed: NSRect) -> NSRect {
        var result = super.constrainBoundsRect(proposed)
        if let page = documentView, page.frame.width < result.width { result.origin.x = (page.frame.width - result.width) / 2 }
        return result
    }
}

/// The picture with its drawings, at one point per picture point.
private final class PageView: NSView {
    private static let tileHeight = 2048

    private let drawing: Drawing, scale: CGFloat
    let canvas: CanvasView
    var onTakeKeyboard: () -> Void = {}

    init(_ drawing: Drawing, scale: CGFloat) {
        (self.drawing, self.scale) = (drawing, scale)
        canvas = CanvasView(drawing)
        let picture = drawing.picture
        super.init(frame: CGRect(x: 0, y: 0, width: CGFloat(picture.width) / scale, height: CGFloat(picture.height) / scale))
        wantsLayer = true
        for y in stride(from: 0, to: picture.height, by: Self.tileHeight) { // in slices, because graphics cards have a maximum picture height
            let part = PxRect(x: 0, y: y, width: picture.width, height: min(Self.tileHeight, picture.height - y))
            let tile = OverlayLayerView(frame: CGRect(x: 0, y: CGFloat(y) / scale, width: bounds.width, height: CGFloat(part.height) / scale))
            tile.layer?.contents = picture.crop(part).cgImage()
            tile.layer?.contentsGravity = .resize
            addSubview(tile)
        }
        canvas.frame = bounds
        addSubview(canvas)
        canvas.onTypingEnded = { [weak self] in self?.onTakeKeyboard() }
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeInKeyWindow, .inVisibleRect], owner: self))
    }

    @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }
    override var isFlipped: Bool { true }

    private func pixel(_ event: NSEvent) -> CGPoint {
        let p = convert(event.locationInWindow, from: nil)
        return CGPoint(x: p.x * scale, y: p.y * scale)
    }

    override func mouseDown(with event: NSEvent) {
        if canvas.isTyping { canvas.commitTyping(); return }
        onTakeKeyboard()
        point(at: pixel(event))
        if drawing.tool == .text && drawing.pointedItem == nil { canvas.startTyping(at: pixel(event)) } else { drawing.press(pixel(event), clicks: event.clickCount) }
        resetCursor()
        if !canvas.isTyping { cursor.set() } // the cursor areas wait until the button is up
    }

    override func mouseDragged(with event: NSEvent) {
        autoscroll(with: event)
        drawing.drag(pixel(event), straight: event.modifierFlags.contains(.shift))
        if !canvas.isTyping { cursor.set() }
    }

    override func mouseUp(with event: NSEvent) {
        drawing.release(pixel(event), straight: event.modifierFlags.contains(.shift))
        point(at: pixel(event))
        resetCursor()
    }

    override func mouseMoved(with event: NSEvent) { point(at: pixel(event)) }
    override func mouseExited(with event: NSEvent) { point(at: nil) }

    override func rightMouseUp(with event: NSEvent) {
        point(at: pixel(event))
        drawing.eraseItem()
    }

    private func point(at p: CGPoint?) {
        let before = cursor
        drawing.pointer = p
        if cursor !== before { resetCursor() }
    }

    private var cursor: NSCursor {
        if let pointed = canvas.pointedCursor { return pointed }
        if drawing.replacesCursor { return .invisible }
        return drawing.tool == nil ? .arrow : drawing.tool == .text ? .iBeam : Crosshair.cursor
    }

    override func resetCursorRects() { addCursorRect(visibleRect, cursor: cursor) }

    func resetCursor() { window?.invalidateCursorRects(for: self) }
}
