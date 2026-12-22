import AppKit

enum OverlayMode { case screenshot, grabText, pickColor, ruler, record }

enum OverlayAction { case cancel, copy, save, copyPath, grabText, scroll, record, pickColor, measure }

struct OverlayResult {
    let action: OverlayAction
    /// The selection, in picture pixels.
    let area: PxRect
    let annotations: [Annotation]
    /// The color or the measurement, for the modes that produce text.
    var value: String?
}

/// Everything you see on one screen after pressing the hotkey: the frozen picture, the selection, the toolbars, the
/// color picker and the ruler. It only reports what was chosen; copying and saving happen elsewhere.
///
/// The view is in points, like everything on a Mac. The selection and the drawings are in picture pixels, two of which
/// fit in a point on a Retina screen.
final class OverlayView: NSView {
    private enum Drag { case none, select, adjust, draw, measure }

    let picture: PixelBuffer
    let drawing: Drawing
    private let scale: CGFloat
    /// The windows in the picture, the one in front first.
    private let windows: [PxRect]
    private(set) var mode: OverlayMode
    private(set) var area: PxRect?

    var onFinish: (OverlayResult) -> Void = { _ in }
    /// A selection started here, so other screens can drop theirs.
    var onSelect: () -> Void = {}
    /// True when another screen has the selection. A click here lets go of it, instead of taking a window.
    var isSelectedElsewhere: () -> Bool = { false }
    /// A key switched the mode here, so other screens can follow.
    var onSwitch: (OverlayMode) -> Void = { _ in }

    let canvas: CanvasView
    private(set) var tools: ToolStrip!
    private(set) var actions: ActionStrip!
    let magnifier: MagnifierView
    let selection = SelectionView()
    private let ruler = RulerView(), hint = HintView(), tip = TipView()
    private let palette: Palette

    private var drag = Drag.none
    private var grip: Grip = []
    private var cursor = PxPoint(x: 0, y: 0), anchor = PxPoint(x: 0, y: 0)
    private var areaAtPress = PxRect(x: 0, y: 0, width: 0, height: 0)
    private var measured: PxRect?
    private var tolerance = 24
    /// Where C goes back to, or nil when the overlay opened as the color picker.
    private var beforeColor: OverlayMode?
    private var wheel: CGFloat = 0
    /// Only the screen with the mouse shows the magnifier and the hint.
    private var hasMouse = false
    private var isOnToolbar = false
    private var cursorSetAt = Date.distantPast

    /// - Parameter scale: picture pixels per point.
    init(picture: PixelBuffer, scale: CGFloat, mode: OverlayMode, ink: RGB, windows: [PxRect] = []) {
        (self.picture, self.scale, self.mode, self.windows) = (picture, scale, mode, windows)
        beforeColor = mode == .pickColor ? nil : mode
        drawing = Drawing(picture: picture, ink: ink, scale: scale)
        canvas = CanvasView(drawing)
        magnifier = MagnifierView(picture)
        palette = Palette(drawing)
        super.init(frame: CGRect(x: 0, y: 0, width: CGFloat(picture.width) / scale, height: CGFloat(picture.height) / scale))
        wantsLayer = true
        layer?.masksToBounds = true

        tools = ToolStrip(drawing, vertical: true) { [weak self] in self?.togglePalette() }
        actions = ActionStrip([.scroll, .record, .grabText, .copyPath, .save, .copy, .cancel]) { [weak self] in self?.choose($0) }
        let background = OverlayLayerView(frame: bounds)
        background.layer?.contents = picture.cgImage()
        background.layer?.contentsGravity = .resize
        background.layer?.magnificationFilter = .nearest
        for layer in [background, canvas, selection, ruler] {
            layer.frame = bounds
            addSubview(layer)
        }
        for floating in [hint, tools, actions, palette, tip, magnifier] as [NSView] { addSubview(floating) }

        tools.onTip = { [weak self] in self?.showTip($0, beside: true) }
        actions.onTip = { [weak self] in self?.showTip($0, beside: false) }
        palette.onDone = { [weak self] in self?.takeKeyboard() }
        canvas.onTypingEnded = { [weak self] in self?.takeKeyboard() }
        drawing.onChange = { [weak self] in
            guard let self else { return }
            tools.refresh()
            palette.refresh()
            canvas.restyleTyping()
            if !tools.isHidden { placeStrips() } // the stamps make the toolbar longer
            updateCursor()
        }
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
        refresh()
    }

    @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    private func takeKeyboard() { window?.makeFirstResponder(self) }

    /// The modes that pick a part of the screen.
    private var isShooting: Bool { mode == .screenshot || mode == .grabText || mode == .record }

    /// What happens as soon as something is selected, in the modes that don't wait for more.
    private var whenSelected: OverlayAction? {
        switch mode {
        case .grabText: .grabText
        case .record: .record
        case .screenshot, .pickColor, .ruler: nil
        }
    }

    /// Goes back to a screenshot that was finished before: the same selection, with its drawings.
    func restore(_ area: PxRect, _ items: [Annotation]) {
        self.area = area
        drawing.load(items)
        setMode(.screenshot)
    }

    func setMode(_ mode: OverlayMode) {
        canvas.commitTyping()
        drawing.cancelDraft()
        self.mode = mode
        if mode != .pickColor { beforeColor = mode }
        drag = .none
        measured = nil
        if mode == .screenshot && area != nil { hint.isHidden = true } else { showHint() }
        refresh()
        if mode == .record && area != nil { finish(.record) } // the recording hotkey, with the area already selected
    }

    private func switchMode(_ mode: OverlayMode) {
        setMode(mode)
        onSwitch(mode)
    }

    /// Selects the whole screen, for ⌘A and the screens' own hotkeys.
    func selectAll() {
        onSelect()
        area = picture.bounds
        if let action = whenSelected { finish(action); return }
        hint.isHidden = true
        refresh()
    }

    func clearSelection() {
        canvas.commitTyping()
        area = nil
        refresh()
    }

    /// The mouse is on this screen, or went to another one.
    func setHasMouse(_ on: Bool, at point: CGPoint = .zero) {
        hasMouse = on
        if on {
            cursor = pixel(point)
            if area == nil { showHint() }
        } else {
            hint.isHidden = true
        }
        refresh()
    }

    // MARK: Mouse events

    private func location(_ event: NSEvent) -> CGPoint {
        let p = convert(event.locationInWindow, from: nil)
        return CGPoint(x: p.x * scale, y: p.y * scale)
    }

    /// Over a toolbar the picture shouldn't react.
    private func isOverToolbar(_ event: NSEvent) -> Bool {
        let p = convert(event.locationInWindow, from: nil)
        let toolbars: [NSView] = [tools, actions, palette]
        return toolbars.contains { !$0.isHidden && $0.frame.contains(p) }
    }

    override func mouseEntered(with event: NSEvent) {
        window?.makeKey()
        setHasMouse(true, at: location(event))
    }

    override func mouseExited(with event: NSEvent) { if drag == .none { setHasMouse(false) } }

    override func mouseMoved(with event: NSEvent) {
        if !hasMouse { setHasMouse(true, at: location(event)) }
        isOnToolbar = isOverToolbar(event)
        if isOnToolbar {
            drawing.pointer = nil
            NSCursor.arrow.set()
        } else {
            move(to: location(event), straight: false)
        }
    }

    override func mouseDown(with event: NSEvent) {
        press(at: location(event), clicks: event.clickCount)
    }

    override func mouseDragged(with event: NSEvent) { move(to: location(event), straight: event.modifierFlags.contains(.shift)) }
    override func mouseUp(with event: NSEvent) { release(at: location(event), straight: event.modifierFlags.contains(.shift)) }
    override func rightMouseUp(with event: NSEvent) { rightClick(at: location(event)) }

    override func scrollWheel(with event: NSEvent) {
        // A trackpad sends many tiny steps, a mouse wheel one per click.
        wheel += event.scrollingDeltaY * (event.hasPreciseScrollingDeltas ? 0.1 : 1) * (event.isDirectionInvertedFromDevice ? -1 : 1)
        while abs(wheel) >= 1 {
            turnWheel(wheel > 0 ? 1 : -1)
            wheel -= wheel > 0 ? 1 : -1
        }
    }

    // MARK: What they do

    /// - Parameter p: in picture pixels, like everywhere below.
    func press(at p: CGPoint, clicks: Int = 1) {
        cursor = pixel(p)
        anchor = cursor
        tip.isHidden = true
        hint.isHidden = true
        palette.isHidden = true
        if canvas.isTyping { canvas.commitTyping(); return } // the first click outside only finishes the text

        if mode == .pickColor { finish(.pickColor, value: picture.color(at: cursor).hex); return }
        if mode == .ruler { drag = .measure; return }

        grip = mode == .screenshot ? area.map { Selection.hitTest($0, p, reach: 7 * scale) } ?? [] : []
        let isDrawing = area != nil && drawing.tool != nil
        updatePointer()
        if drawing.pointedItem != nil {
            drawing.press(cursor.center, clicks: clicks)
            drag = canvas.isTyping ? .none : .draw
        } else if grip.isEdge || grip == .inside && !isDrawing, let area {
            if grip == .inside && clicks == 2 { choose(.copy); return }
            drawing.selected = nil
            (drag, areaAtPress) = (.adjust, area)
        } else if isDrawing, let tool = drawing.tool {
            if tool.isSingleClick && grip != .inside { return } // it would land outside the picture
            if tool == .text { canvas.startTyping(at: cursor.center) } else { drawing.press(cursor.center) }
            drag = tool.isSingleClick ? .none : .draw
        } else {
            drag = .select
        }
        refresh()
    }

    func move(to p: CGPoint, straight: Bool) {
        cursor = pixel(p)
        switch drag {
        // A new selection starts after a real drag. Once started, it may shrink back to a few pixels.
        case .select where isRealDrag || area?.contains(anchor) == true:
            if area == nil || !area!.contains(anchor) { onSelect() }
            area = .spanning(anchor, cursor)
        case .adjust:
            area = Selection.adjust(areaAtPress, grip, dx: cursor.x - anchor.x, dy: cursor.y - anchor.y, limits: picture.bounds)
        case .draw:
            drawing.drag(cursor.center, straight: straight)
            updateCursor()
            return
        default: break
        }
        refresh()
    }

    func release(at p: CGPoint, straight: Bool) {
        cursor = pixel(p)
        let ended = drag
        drag = .none
        switch ended {
        case .draw: drawing.release(cursor.center, straight: straight)
        case .select:
            if !isRealDrag { // a click takes the window under it, or clears the selection
                if isSelectedElsewhere() { onSelect() } else { area = area == nil ? windowHere : nil }
            }
            if area == nil { showHint() } else if let action = whenSelected { finish(action); return }
        case .measure where isRealDrag: measured = .spanning(anchor, cursor)
        case .measure:
            finish(.measure, value: sizeText(measured ?? measureHere()))
            return
        default: break
        }
        refresh()
    }

    func turnWheel(_ direction: Int) {
        if mode == .ruler {
            tolerance = max(0, min(120, tolerance + direction * 4))
            refresh()
        } else if area != nil && drawing.hasSize {
            drawing.size += direction
        }
    }

    /// Right click: erase the drawing under the mouse. Anywhere else it's a step back.
    func rightClick(at p: CGPoint) {
        if drag == .none && !isOnToolbar {
            cursor = pixel(p)
            refresh()
        }
        if drawing.eraseItem() { refresh() } else { stepBack() }
    }

    /// Put the tool away, let go of the selected drawing, then clear the selection, then close.
    func stepBack() {
        if canvas.isTyping { canvas.commitTyping() }
        else if drawing.tool != nil { drawing.tool = nil }
        else if drawing.selected != nil { drawing.selected = nil }
        else if measured != nil { measured = nil; refresh() }
        else if area != nil && mode == .screenshot { area = nil; showHint(); refresh() }
        else { finish(.cancel) }
    }

    // MARK: Keyboard

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        // ⌘ shortcuts come through here, before the menu and the text box get them.
        guard event.type == .keyDown, event.modifierFlags.contains(.command) else { return false }
        if window?.firstResponder is NSTextView && !canvas.isTyping { return false } // the hex color box
        if canvas.isTyping {
            let isOutput = ["c", "s"].contains(event.charactersIgnoringModifiers?.lowercased()) && !canvas.hasTextSelection
            guard isOutput else { return false }
            canvas.commitTyping()
        }
        return pressKey(event)
    }

    /// A key that needs a selection, when this screen has none. Returns whether another screen used it.
    var onKeyWithoutSelection: (NSEvent) -> Bool = { _ in false }

    override func keyDown(with event: NSEvent) {
        if !pressKey(event) && !(area == nil && onKeyWithoutSelection(event)) { super.keyDown(with: event) }
    }

    func pressKey(_ event: NSEvent) -> Bool {
        pressKey(code: event.keyCode, character: event.charactersIgnoringModifiers?.lowercased().first, event.modifierFlags.intersection([.command, .shift, .option, .control]), isRepeat: event.isARepeat)
    }

    @discardableResult
    func pressKey(code: UInt16 = 0, character: Character? = nil, _ mods: NSEvent.ModifierFlags = [], isRepeat: Bool = false) -> Bool {
        if code == 53 { // Esc
            if !palette.isHidden { palette.isHidden = true }
            else if drag == .draw { drawing.cancelDraft(); drag = .none; refresh() }
            else if drawing.selected != nil { drawing.selected = nil }
            else { finish(.cancel) }
            return true
        }
        if let arrow = Shortcuts.arrow(code, mods) { nudge(arrow.x, arrow.y, mods); return true }
        if mods.isEmpty && character == "c" {
            if isRepeat { return true } // holding it down would flip back and forth
            if mode != .pickColor { switchMode(.pickColor) } else if let beforeColor { switchMode(beforeColor) }
            return true
        }
        if mods.isEmpty && character == "m" { switchMode(.ruler); return true }
        if mode == .ruler && mods == .command && character == "c" { finish(.measure, value: sizeText(measured ?? measureHere())); return true }
        if mode == .pickColor || mode == .ruler { return false }

        if mods == .command && character == "a" { selectAll(); return true }
        guard area != nil else { return false }
        if mods.isEmpty && character == "s" { choose(.scroll); return true }
        if mods.isEmpty && character == "f" { choose(.record); return true }
        if let action = Shortcuts.action(code: code, character: character, mods) { choose(action); return true }
        return Shortcuts.edit(code: code, character, mods, drawing, isRepeat: isRepeat)
    }

    /// Arrows move the selected drawing or else the selection, and with Shift they resize the selection.
    private func nudge(_ x: Int, _ y: Int, _ mods: NSEvent.ModifierFlags) {
        if drag == .none, mode == .screenshot, !mods.contains(.shift), drawing.nudge(x, y) { return }
        if let area, drag == .none, mode == .screenshot {
            let grip: Grip = !mods.contains(.shift) ? .inside : x != 0 ? .right : .bottom
            self.area = Selection.adjust(area, grip, dx: x, dy: y, limits: picture.bounds)
            refresh()
        } else if let window, let primary = NSScreen.screens.first {
            // Aim by single pixels. The mouse is placed in desktop coordinates, which count from the top of the main screen.
            let p = CGPoint(x: (CGFloat(cursor.x + x) + 0.5) / scale, y: (CGFloat(cursor.y + y) + 0.5) / scale)
            let onScreen = window.convertPoint(toScreen: convert(p, to: nil))
            CGWarpMouseCursorPosition(CGPoint(x: onScreen.x, y: primary.frame.maxY - onScreen.y))
            move(to: CGPoint(x: p.x * scale, y: p.y * scale), straight: false)
        }
    }

    // MARK: Finishing

    private func choose(_ action: OverlayAction) {
        guard action == .cancel || area != nil else { return }
        canvas.commitTyping()
        finish(action)
    }

    private func finish(_ action: OverlayAction, value: String? = nil) {
        tip.isHidden = true
        palette.isHidden = true
        onFinish(OverlayResult(action: action, area: area ?? PxRect(x: 0, y: 0, width: 0, height: 0), annotations: drawing.items, value: value))
    }

    // MARK: Showing the state

    private func refresh() {
        let isReady = mode == .screenshot && area != nil && drag != .select

        selection.isHidden = !isShooting
        canvas.isHidden = !isShooting || area == nil
        canvas.clip = area?.cgRect
        drawing.limits = area?.cgRect
        if isShooting { selection.show(area.map(points), size: area.map(sizeLabel) ?? "", handles: isReady, pointed: pointedWindow.map(points)) }

        let showStrips = isReady && drag != .adjust
        tools.isHidden = !showStrips
        actions.isHidden = !showStrips
        if showStrips {
            placeStrips()
        } else {
            palette.isHidden = true
            tip.isHidden = true
        }

        let isMeasuring = drag == .measure && isRealDrag
        ruler.isHidden = mode != .ruler || !hasMouse && measured == nil
        if !ruler.isHidden {
            if isMeasuring { measured = nil }
            if let measured {
                let box = points(measured)
                ruler.show(box, cross: nil, label: EdgeFinder.describe(measured, scale: scale), anchor: CGPoint(x: box.maxX, y: box.maxY))
            } else if isMeasuring {
                ruler.show(points(.spanning(anchor, cursor)), cross: nil, label: nil, anchor: .zero)
            } else {
                let here = measureHere(), at = CGPoint(x: cursor.center.x / scale, y: cursor.center.y / scale)
                ruler.show(points(here), cross: at, label: EdgeFinder.describe(here, scale: scale), anchor: at)
            }
        }

        // The magnifier is for exact pixels. While taking a screenshot it's only in the way.
        magnifier.isHidden = !(mode == .pickColor || isMeasuring) || !hasMouse
        if !magnifier.isHidden { placeMagnifier(isMeasuring ? .spanning(anchor, cursor) : nil) }
        if !hint.isHidden { placeHint() }
        updatePointer()
        updateCursor()
    }

    private func placeStrips() {
        guard let area else { return }
        let placed = StripPlacement.place(area: points(area), screen: bounds, tools: tools.frame.size, actions: actions.frame.size, gap: 10)
        (tools.frame, actions.frame) = (placed.tools, placed.actions)
    }

    /// Tells the drawing where the mouse is, as long as a click would land in it.
    private func updatePointer() {
        let isIn = hasMouse && mode == .screenshot && drag == .none && !isOnToolbar && !canvas.isTyping
            && area.map { Selection.hitTest($0, cursor.center, reach: 7 * scale) == .inside } == true
        drawing.pointer = isIn ? cursor.center : nil
    }

    private func placeMagnifier(_ measured: PxRect?) {
        magnifier.show(cursor, measured: measured.map(sizeLabel))
        let size = MagnifierView.size, gap: CGFloat = 22, at = CGPoint(x: CGFloat(cursor.x) / scale, y: CGFloat(cursor.y) / scale)
        magnifier.setFrameOrigin(CGPoint(
            x: (at.x + gap + size.width <= bounds.maxX ? at.x + gap : at.x - gap - size.width).rounded(),
            y: (at.y + gap + size.height <= bounds.maxY ? at.y + gap : at.y - gap - size.height).rounded()))
    }

    private func showHint() {
        switch mode {
        case .screenshot: hint.show([("Drag", "select"), ("Click", "take a window"), ("⌘A", "whole screen"), ("C", "pick a color"), ("M", "measure"), ("Esc", "close")])
        case .grabText: hint.show([("Drag", "over the text to copy it"), ("Click", "all the text in a window"), ("Esc", "close")])
        case .record: hint.show([("Drag", "over what to record"), ("Click", "record a window"), ("⌘A", "whole screen"), ("Esc", "close")])
        case .pickColor where beforeColor != nil: hint.show([("Click", "copy the color"), ("C", "go back"), ("Esc", "close")])
        case .pickColor: hint.show([("Click", "copy the color"), ("Esc", "close")])
        case .ruler: hint.show([("Click", "copy the size"), ("Drag", "measure a box"), ("Scroll", "edge sensitivity"), ("Esc", "close")])
        }
        hint.isHidden = !hasMouse
        placeHint()
    }

    /// At the bottom, above where the Dock usually is, and jumps to the top when the mouse comes near.
    private func placeHint() {
        let size = hint.frame.size, isLow = CGFloat(cursor.y) / scale > bounds.height * 0.7
        hint.setFrameOrigin(CGPoint(x: ((bounds.width - size.width) / 2).rounded(), y: (isLow ? 60 : bounds.height - 110 - size.height).rounded()))
    }

    private func showTip(_ button: IconButton?, beside: Bool) {
        if let button, palette.isHidden { tip.show(button, in: self, beside: beside) } else { tip.isHidden = true }
    }

    func togglePalette() {
        tip.isHidden = true
        palette.isHidden.toggle()
        guard !palette.isHidden else { return }
        let swatch = tools.swatch.convert(tools.swatch.bounds, to: self), size = palette.frame.size, gap: CGFloat = 8
        let x = tools.frame.maxX + gap + size.width <= bounds.maxX ? tools.frame.maxX + gap : tools.frame.minX - gap - size.width
        palette.setFrameOrigin(CGPoint(x: x.rounded(), y: max(gap, min(swatch.midY - size.height / 2, bounds.maxY - gap - size.height)).rounded()))
    }

    /// The app under the overlay is still the active one, and puts its own cursor back when the mouse leaves it. AppKit
    /// doesn't notice, and skips setting ours again. So every now and then, switch to another one first.
    func updateCursor() {
        guard hasMouse else { return }
        if Date().timeIntervalSince(cursorSetAt) > 0.25 {
            NSCursor.arrow.set()
            cursorSetAt = Date()
        }
        if let pointed = canvas.pointedCursor { pointed.set(); return }
        if drawing.replacesCursor { NSCursor.invisible.set(); return }
        guard mode == .screenshot, let area, drag != .select, drag != .draw else { Crosshair.cursor.set(); return }
        let held = drag == .adjust ? grip : Selection.hitTest(area, cursor.center, reach: 7 * scale)
        switch held {
        case .inside where drawing.tool == nil: (drag == .adjust ? NSCursor.closedHand : .openHand).set()
        case .inside where drawing.tool == .text: NSCursor.iBeam.set()
        default: (NSCursor.resizing(held) ?? Crosshair.cursor).set()
        }
    }

    // MARK: Helpers

    private var isRealDrag: Bool { CGFloat(max(abs(cursor.x - anchor.x), abs(cursor.y - anchor.y))) >= 4 * scale }

    /// The window that a click would take.
    private var windowHere: PxRect? {
        guard area == nil, hasMouse, isShooting, !isSelectedElsewhere() else { return nil }
        return windows.first { $0.contains(cursor) }
    }

    /// The window that's lit up now. None while the mouse is on a toolbar.
    var pointedWindow: PxRect? { isOnToolbar ? nil : windowHere }

    private func measureHere() -> PxRect { EdgeFinder.measure(picture, at: cursor, tolerance: tolerance) }
    private func sizeText(_ r: PxRect) -> String { "\(r.width) x \(r.height)" }
    private func sizeLabel(_ r: PxRect) -> String { "\(r.width) × \(r.height)" }

    private func pixel(_ p: CGPoint) -> PxPoint {
        PxPoint(x: max(0, min(picture.width - 1, Int((p.x + 0.01).rounded(.down)))), y: max(0, min(picture.height - 1, Int((p.y + 0.01).rounded(.down)))))
    }

    private func points(_ r: PxRect) -> CGRect {
        CGRect(x: CGFloat(r.x) / scale, y: CGFloat(r.y) / scale, width: CGFloat(r.width) / scale, height: CGFloat(r.height) / scale)
    }
}

/// The keys that work the same in the overlay and in the editor.
@MainActor
enum Shortcuts {
    static func action(code: UInt16, character: Character?, _ mods: NSEvent.ModifierFlags) -> OverlayAction? {
        if code == 36 && mods.isEmpty { return .copy } // Return
        switch (character, mods) {
        case ("c", .command): return .copy
        case ("c", [.command, .shift]): return .copyPath
        case ("s", .command): return .save
        case ("g", []): return .grabText
        default: return nil
        }
    }

    /// How far an arrow key goes: a pixel, or 10 with ⌘. Nil for any other key.
    static func arrow(_ code: UInt16, _ mods: NSEvent.ModifierFlags) -> (x: Int, y: Int)? {
        let step = mods.contains(.command) ? 10 : 1
        switch code {
        case 123: return (-step, 0)
        case 124: return (step, 0)
        case 125: return (0, step)
        case 126: return (0, -step)
        default: return nil
        }
    }

    /// Undo, redo, the one-letter tool keys, and the keys for numbered steps and stamps.
    static func edit(code: UInt16, _ character: Character?, _ mods: NSEvent.ModifierFlags, _ drawing: Drawing, isRepeat: Bool) -> Bool {
        if character == "z" && mods == .command { drawing.undo(); return true }
        if character == "z" && mods == [.command, .shift] { drawing.redo(); return true }
        guard mods.isEmpty else { return false }
        if code == 51 || code == 117 { return drawing.eraseItem(orSelected: true) } // both delete keys
        if let character, let digit = Int(String(character)) { return isRepeat || drawing.typeDigit(digit) }
        if character == "v" { drawing.tool = nil; return true }
        guard let tool = Tool.allCases.first(where: { $0.key == character }) else { return false }
        drawing.toggle(tool)
        return true
    }
}
