import AppKit

enum Tool: CaseIterable {
    case arrow, box, line, pen, highlighter, text, step, stamp, pixelate

    var label: String {
        switch self {
        case .arrow: "Arrow"
        case .box: "Box"
        case .line: "Line"
        case .pen: "Pen"
        case .highlighter: "Highlighter"
        case .text: "Text"
        case .step: "Numbered steps"
        case .stamp: "Stamps"
        case .pixelate: "Pixelate"
        }
    }

    var key: Character {
        switch self {
        case .arrow: "a"
        case .box: "r"
        case .line: "l"
        case .pen: "p"
        case .highlighter: "h"
        case .text: "t"
        case .step: "n"
        case .stamp: "i"
        case .pixelate: "b"
        }
    }

    var symbol: String {
        switch self {
        case .arrow: "arrow.up.right"
        case .box: "rectangle"
        case .line: "line.diagonal"
        case .pen: "pencil"
        case .highlighter: "highlighter"
        case .text: "textformat"
        case .step: "1.circle"
        case .stamp: "star"
        case .pixelate: "checkerboard.rectangle"
        }
    }

    /// Placed with a click instead of a drag.
    var isSingleClick: Bool { self == .text || self == .step || self == .stamp }
}

/// What's been drawn on a picture, with undo, and which tool, color and size are up next. Without a tool, what's already
/// drawn can be changed. It knows nothing about views: whoever shows it listens to `onChange` and `onRedraw`.
@MainActor
final class Drawing {
    static let sizes = 1...20

    let picture: PixelBuffer
    /// How many picture pixels a "point" is, so a 4 looks the same on every screen.
    let scale: CGFloat

    /// Everything undo brings back.
    private struct State { let items: [Annotation], typedNext: Int? }

    /// The drawing being dragged: the way it was, the way it is now, and where the mouse took it.
    private struct Held {
        let before: Annotation
        var now: Annotation
        let from: CGPoint
        /// The point of it being dragged, or nil when all of it moves.
        let handle: Int?
        var hasMoved: Bool { now !== before }
    }

    /// The last digit, in case more follow. Without a step, it was for the next one.
    private struct Typed { let before: StepAnnotation?, after: StepAnnotation?, number: Int, time: Date }

    private enum Edit { case resize, nudge }

    private(set) var items: [Annotation] = []
    private(set) var draft: Annotation?
    /// The step or stamp that a click would place. Shown faded, and never part of the picture.
    private(set) var preview: PlacedAnnotation?
    /// The crosshair at the mouse, around a dot as thick as the next line. Not outside the part that shows drawings.
    private(set) var brush: BrushTip?
    /// What's around the selected drawing.
    private(set) var marks: SelectionMarks?
    /// The mouse pointer while drawing.
    private var aim: BrushTip?
    private var past: [State] = [], future: [State] = []
    private var held: Held?
    /// A few of the same small changes in a row are one undo.
    private var lastEdit: (item: Annotation, edit: Edit)?
    private var typed: Typed?
    /// The number typed for the next step, until it's placed.
    private var typedNext: Int?
    /// The text that's being changed in a text box. It's not shown in the picture meanwhile.
    private(set) var retyped: TextAnnotation?
    private var textInk: Ink
    private var pen: RGB, marker = RGB(0xFFE000)
    private var nextSize = 4

    /// Something the toolbar shows has changed.
    var onChange: () -> Void = {}
    /// This part of the picture, in pixels, looks different now.
    var onRedraw: (CGRect) -> Void = { _ in }
    /// Someone wants to change this text. Typing needs a text field, so the view does that.
    var onRetype: (TextAnnotation) -> Void = { _ in }
    /// Whatever is being typed has to be done first.
    var finishTyping: () -> Void = {}

    init(picture: PixelBuffer, ink: RGB, scale: CGFloat) {
        (self.picture, pen, self.scale) = (picture, ink, scale)
        textInk = Ink(color: ink, size: 4, scale: scale)
    }

    var canUndo: Bool { !past.isEmpty }
    var canRedo: Bool { !future.isEmpty }

    var tool: Tool? {
        willSet { if newValue != tool { finishTyping() } }
        didSet {
            guard tool != oldValue else { return }
            selected = nil
            updatePreview()
            onChange()
        }
    }

    /// The drawing that the color, the size and the Delete key are for. Only while no tool is on.
    var selected: Annotation? {
        didSet {
            guard selected !== oldValue else { return }
            updatePreview()
            onChange()
        }
    }

    /// The stamp a click places.
    var stamp = Stamp.check {
        didSet {
            guard stamp != oldValue else { return }
            updatePreview()
            onChange()
        }
    }

    /// Where the mouse is, or nil when a click wouldn't land on the picture. Whoever shows the drawing keeps this up to date.
    var pointer: CGPoint? {
        didSet { if pointer != oldValue { updatePreview() } }
    }

    /// A text box is open. Nothing under the mouse reacts then.
    var isTyping = false {
        didSet { if isTyping != oldValue { updatePreview() } }
    }

    /// Drawings can't be dragged out of this part, or out of the picture when it's nil.
    var limits: CGRect?

    private var area: CGRect { limits ?? picture.bounds.cgRect }

    /// What the next drawing gets. The highlighter remembers its own color, because red ink and a yellow marker is what people want.
    private var nextInk: Ink { Ink(color: tool == .highlighter ? marker : pen, size: nextSize, scale: scale) }

    /// The color and size the toolbar shows: of the text being changed, the selected drawing, or else the next one.
    var shownInk: Ink {
        if retyped != nil { return textInk }
        guard let selected, var ink = selected.ink else { return nextInk }
        if !selected.hasColor { ink.color = pen }
        return ink
    }

    var color: RGB {
        get { shownInk.color }
        set {
            if retyped != nil {
                textInk.color = newValue
            } else if let selected, selected.hasColor, var ink = selected.ink {
                ink.color = newValue
                change(selected, selected.with(ink))
            } else if tool == .highlighter {
                marker = newValue
            } else {
                pen = newValue
            }
            updatePreview()
            onChange()
        }
    }

    var size: Int {
        get { shownInk.size }
        set {
            let value = max(Self.sizes.lowerBound, min(newValue, Self.sizes.upperBound))
            guard value != size else { return }
            if retyped != nil {
                textInk.size = value
            } else if let selected, var ink = selected.ink {
                ink.size = value
                change(selected, selected.with(ink), .resize)
            } else {
                nextSize = value
            }
            updatePreview()
            onChange()
        }
    }

    /// False when the scroll wheel has nothing to change: the blocks of the pixelate tool have one size.
    var hasSize: Bool { if let selected { selected.ink != nil } else { tool != .pixelate } }

    private var blockSize: Int { Int((14 * scale).rounded()) } // always the same, it has nothing to do with the line

    func toggle(_ other: Tool) { tool = tool == other ? nil : other }

    /// Starts with the drawings of a picture that was finished before.
    func load(_ items: [Annotation]) { show(items.map { ($0 as? PixelateAnnotation)?.on(picture) ?? $0 }) }

    // MARK: The mouse, in picture pixels

    /// - Parameter clicks: 2 for the second press of a double-click, which opens a text to change it.
    func press(_ p: CGPoint, clicks: Int = 1) {
        let handle = handle(at: p), item = handle != nil ? selected : item(at: p)
        if tool == nil { selected = item }
        if clicks == 2, let text = item as? TextAnnotation { onRetype(text); return }
        if let item {
            held = Held(before: item, now: item, from: p, handle: handle)
            updatePreview()
            return
        }
        switch tool {
        case .step:
            let step = StepAnnotation(center: p, number: nextNumber, ink: nextInk)
            remember()
            typedNext = nil
            show(items + [step])
        case .stamp: add(StampAnnotation(center: p, stamp: stamp, ink: nextInk))
        case .arrow: draft = ArrowAnnotation(start: p, end: p, ink: nextInk)
        case .box: draft = BoxAnnotation(start: p, end: p, ink: nextInk)
        case .line: draft = LineAnnotation(start: p, end: p, ink: nextInk)
        case .pen, .highlighter: draft = StrokeAnnotation(start: p, ink: nextInk, isHighlighter: tool == .highlighter)
        case .pixelate: draft = PixelateAnnotation(picture: picture, start: p, end: p, block: blockSize)
        case .text, nil: break // the view opens a text box
        }
        aim = nextBrush(at: p)?.drawing(at: p)
        updatePreview()
    }

    func drag(_ p: CGPoint, straight: Bool) {
        if held != nil { moveHeld(to: p, straight: straight); return }
        guard let draft else {
            if pointer != nil { pointer = p } // Esc dropped the drawing, and the button is still down
            return
        }
        onRedraw(draft.bounds)
        draft.drag(to: p, straight: straight)
        onRedraw(draft.bounds)
        aim = aim?.drawing(at: p)
        updatePreview()
    }

    func release(_ p: CGPoint, straight: Bool) {
        if held != nil {
            moveHeld(to: p, straight: straight)
            let released = held
            held = nil
            updatePreview()
            // With the text tool, a click on a text opens it.
            if tool == .text, let released, !released.hasMoved, let text = released.now as? TextAnnotation { onRetype(text) }
            return
        }
        guard let finished = draft else { return }
        finished.drag(to: p, straight: straight)
        cancelDraft()
        if !finished.isEmpty { add(finished) }
    }

    /// Drops what's being drawn, or puts the drawing being dragged back.
    @discardableResult
    func cancelDraft() -> Bool {
        if let held {
            self.held = nil
            if held.hasMoved, let state = past.popLast() { restore(state) } else { updatePreview() }
            return true
        }
        guard let dropped = draft else { return false }
        draft = nil
        onRedraw(dropped.bounds)
        updatePreview()
        return true
    }

    // MARK: The list

    private func add(_ item: Annotation) {
        remember()
        show(items + [item])
    }

    private var current: State { State(items: items, typedNext: typedNext) }

    /// Call this before changing the items.
    private func remember() {
        past.append(current)
        future.removeAll()
        (typed, lastEdit) = (nil, nil)
    }

    private func restore(_ state: State) {
        // What was selected stays selected, the way it was then. When something was added or erased, it may be gone.
        let index = items.count == state.items.count ? items.firstIndex { $0 === selected } : nil
        (typedNext, typed, held, lastEdit) = (state.typedNext, nil, nil, nil)
        show(state.items)
        selected = index.map { state.items[$0] }
    }

    func undo() {
        if retyped != nil { finishTyping() }
        guard let state = past.popLast() else { return }
        future.append(current)
        restore(state)
    }

    func redo() {
        if retyped != nil { finishTyping() }
        guard let state = future.popLast() else { return }
        past.append(current)
        restore(state)
    }

    /// Puts a changed drawing in the place of the old one.
    /// - Parameter edit: when the last change was the same kind of small step, undo takes them back together.
    private func change(_ item: Annotation, _ changed: Annotation, _ edit: Edit? = nil) {
        let isMore = edit != nil && lastEdit?.item === item && lastEdit?.edit == edit
        if !isMore { remember() }
        replace(item, with: changed)
        lastEdit = edit.map { (changed, $0) }
    }

    private func replace(_ item: Annotation, with changed: Annotation) {
        let wasSelected = selected === item
        show(items.map { $0 === item ? changed : $0 })
        if wasSelected { selected = changed }
    }

    /// Swaps the items, and redraws only what's different.
    private func show(_ next: [Annotation]) {
        let before = items
        items = next
        for item in before where !next.contains(where: { $0 === item }) { onRedraw(item.bounds) }
        for item in next where !before.contains(where: { $0 === item }) { onRedraw(item.bounds) }
        updatePreview()
        onChange()
    }

    // MARK: Changing what's drawn

    /// The drawing under the mouse, or the one being dragged. The tools that draw lines go over them instead.
    var pointedItem: Annotation? {
        if let held { return held.now }
        guard let pointer, !isTyping else { return nil }
        return handle(at: pointer) != nil ? selected : item(at: pointer)
    }

    /// Which way the point under the mouse goes, or the one being dragged. Nil when it would move the whole drawing.
    var pointedGrip: Grip? {
        if let held { return held.handle.map { held.now.handles[$0].grip } }
        guard let pointer, !isTyping, let handle = handle(at: pointer) else { return nil }
        return selected?.handles[handle].grip
    }

    var isHolding: Bool { held != nil }
    /// True once the drawing being dragged is somewhere else. Until then, it may just be a click.
    var isMoving: Bool { held?.hasMoved == true }

    /// True while the canvas draws the mouse pointer itself, as the next step or stamp, or the next line's thickness.
    var replacesCursor: Bool { showsNextItem || brush != nil }

    /// True while the next step or stamp follows the mouse.
    var showsNextItem: Bool { preview != nil }

    /// Without a tool, everything can be changed. With steps, stamps or text, only that kind.
    private func item(at p: CGPoint) -> Annotation? {
        items.last { item in
            switch tool {
            case nil: break
            case .step: guard item is StepAnnotation else { return false }
            case .stamp: guard item is StampAnnotation else { return false }
            case .text: guard item is TextAnnotation else { return false }
            default: return false
            }
            return item.contains(p, reach: 5 * scale)
        }
    }

    /// The point of the selected drawing that a press would drag.
    private func handle(at p: CGPoint) -> Int? {
        guard let selected else { return nil }
        let reach = min(8 * scale, max(selected.outline.width, selected.outline.height) / 4) // leaves room to grab a small one in between
        let near = selected.handles.enumerated().map { (index: $0, distance: $1.at.distance(to: p)) }.filter { $0.distance <= reach }
        return near.min { $0.distance < $1.distance }?.index
    }

    private func nextBrush(at p: CGPoint) -> BrushTip? {
        switch tool {
        case .arrow, .box, .line, .pen: BrushTip(center: p, width: nextInk.line, color: color, isHighlighter: false, scale: scale)
        case .highlighter: BrushTip(center: p, width: nextInk.marker, color: color, isHighlighter: true, scale: scale)
        case .text, .step, .stamp, .pixelate, nil: nil
        }
    }

    private func updatePreview() {
        let old = brush
        if draft == nil { brush = pointer.flatMap { nextBrush(at: $0) } } else { brush = aim.flatMap { area.contains($0.center) ? $0 : nil } }
        if let old { onRedraw(old.bounds) }
        if let brush { onRedraw(brush.bounds) }

        let before = preview
        preview = nil
        if let pointer, !isTyping, pointedItem == nil {
            if tool == .step { preview = StepAnnotation(center: pointer, number: nextNumber, ink: nextInk) }
            if tool == .stamp { preview = StampAnnotation(center: pointer, stamp: stamp, ink: nextInk) }
        }
        if let before { onRedraw(before.bounds) }
        if let preview { onRedraw(preview.bounds) }

        let marked = retyped == nil ? selected : nil
        guard marks?.item !== marked else { return }
        if let marks { onRedraw(marks.bounds) }
        marks = marked.map { SelectionMarks($0, scale: scale) }
        if let marks { onRedraw(marks.bounds) }
    }

    private func moveHeld(to p: CGPoint, straight: Bool) {
        guard let held else { return }
        let by = p - held.from
        if !held.hasMoved && hypot(by.dx, by.dy) < 3 * scale { return } // a click that slipped a little
        let moved = if let handle = held.handle { held.before.reshaped(handle, to: held.before.handles[handle].at + by, straight: straight) }
            else { held.before.moved(by: keepInside(held.before, by)) }
        if moved.isEmpty { return } // squeezed to nothing
        if !held.hasMoved { remember() }
        self.held?.now = moved
        replace(held.now, with: moved)
    }

    /// The middle can't leave the part that shows drawings, or there would be nothing left to grab.
    private func keepInside(_ item: Annotation, _ by: CGVector) -> CGVector {
        let x = item.outline.midX, y = item.outline.midY
        return CGVector(dx: max(min(0, area.minX - x), min(by.dx, max(0, area.maxX - x))), dy: max(min(0, area.minY - y), min(by.dy, max(0, area.maxY - y))))
    }

    /// Moves the selected drawing by a few pixels.
    func nudge(_ dx: Int, _ dy: Int) -> Bool {
        guard let selected, held == nil else { return false }
        let by = keepInside(selected, CGVector(dx: dx, dy: dy))
        if by.dx != 0 || by.dy != 0 { change(selected, selected.moved(by: by), .nudge) }
        return true
    }

    /// Removes the drawing under the mouse. The steps that count on from a step move up, so 1 2 3 4 without the 2 is
    /// 1 2 3. Numbers after a gap stay as they are, because that gap was made on purpose.
    /// - Parameter orSelected: when there's nothing under the mouse, remove the selected one.
    @discardableResult
    func eraseItem(orSelected: Bool = false) -> Bool {
        guard let erased = pointedItem ?? (orSelected ? selected : nil) else { return false }
        remember()
        held = nil
        if selected === erased { selected = nil }
        let rest = items.filter { $0 !== erased }
        guard let step = erased as? StepAnnotation else { show(rest); return true }
        let taken = Set(rest.compactMap { ($0 as? StepAnnotation)?.number })
        var last = step.number
        if !taken.contains(last) { while taken.contains(last + 1) { last += 1 } }
        let index = rest.firstIndex { $0 === selected }
        show(rest.map { item -> Annotation in
            guard let other = item as? StepAnnotation, other.number > step.number, other.number <= last else { return item }
            return other.renumbered(other.number - 1)
        })
        if let index { selected = items[index] }
        return true
    }

    // MARK: Numbered steps and stamps

    /// The typed number, or else the first one that's free after the last step placed.
    var nextNumber: Int {
        if let typedNext { return typedNext }
        let taken = items.compactMap { ($0 as? StepAnnotation)?.number }
        var next = (taken.last ?? 0) + 1
        while taken.contains(next) { next += 1 }
        return next
    }

    /// Changes the number under the mouse, or else the next one. Digits typed quickly make one number. With stamps,
    /// picks one of them.
    @discardableResult
    func typeDigit(_ digit: Int) -> Bool {
        if tool == .stamp {
            if Stamp.allCases.indices.contains(digit - 1) { stamp = Stamp.allCases[digit - 1] }
            return true
        }
        let step = pointedItem as? StepAnnotation
        guard step != nil || tool == .step else { return false }
        if held != nil { return true } // not halfway through a drag

        let time = Date()
        var before = step, number = digit
        if let typed, typed.after === step, typed.number < 100, time.timeIntervalSince(typed.time) < 1 {
            (before, number) = (typed.before, typed.number * 10 + digit)
            if step !== before, let state = past.popLast() { restore(state) } // "1" and then "2" is one change, to 12
        }

        var after = before
        if let old = before {
            if old.number != number {
                let changed = old.renumbered(number)
                change(old, changed)
                after = changed
            }
        } else {
            typedNext = number
            updatePreview()
        }
        typed = Typed(before: before, after: after, number: number, time: time)
        return true
    }

    // MARK: Typing

    /// A text is open in a text box. The color and size are for that one until `place` puts it back.
    func retype(_ text: TextAnnotation) {
        (retyped, textInk) = (text, text.ink ?? nextInk)
        onRedraw(text.bounds)
        updatePreview()
        onChange()
    }

    /// Puts what was typed in the picture: as a new text, or in the place of the one that was opened.
    func place(_ text: TextAnnotation) {
        guard let old = retyped else {
            if text.isEmpty { onChange() } else { add(text) }
            return
        }
        retyped = nil
        if text.isEmpty { // without letters it's gone
            remember()
            if selected === old { selected = nil }
            show(items.filter { $0 !== old })
        } else if text.text != old.text || text.ink != old.ink {
            change(old, text)
        } else {
            onRedraw(old.bounds)
            updatePreview()
            onChange()
        }
    }
}
