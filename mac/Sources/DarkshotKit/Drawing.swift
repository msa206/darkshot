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

/// What's been drawn on a picture, with undo, and which tool, color and size are up next.
/// It knows nothing about views: whoever shows it listens to `onChange` and `onRedraw`.
@MainActor
final class Drawing {
    static let sizes = 1...20

    let picture: PixelBuffer
    /// How many picture pixels a "point" is, so a 4 looks the same on every screen.
    var scale: CGFloat

    /// Everything undo brings back.
    private struct State { let items: [Annotation], typedNext: Int? }

    /// The step or stamp being dragged: where it was, where it is now, and where the mouse took it.
    private struct Held { let before: PlacedAnnotation; var now: PlacedAnnotation; let from: CGPoint }

    /// The last digit, in case more follow. Without a step, it was for the next one.
    private struct Typed { let before: StepAnnotation?, after: StepAnnotation?, number: Int, time: Date }

    private(set) var items: [Annotation] = []
    private(set) var draft: Annotation?
    /// The step or stamp that a click would place. Shown faded, and never part of the picture.
    private(set) var preview: PlacedAnnotation?
    /// The crosshair at the mouse, around a dot as thick as the next line. Not outside the part that shows drawings.
    private(set) var brush: BrushTip?
    /// The mouse pointer while drawing.
    private var aim: BrushTip?
    private var past: [State] = [], future: [State] = []
    private var held: Held?
    private var typed: Typed?
    /// The number typed for the next step, until it's placed.
    private var typedNext: Int?
    private var ink: RGB
    private var marker = RGB(0xFFE000)

    /// Something the toolbar shows has changed.
    var onChange: () -> Void = {}
    /// This part of the picture, in pixels, looks different now.
    var onRedraw: (CGRect) -> Void = { _ in }

    init(picture: PixelBuffer, ink: RGB, scale: CGFloat) {
        (self.picture, self.ink, self.scale) = (picture, ink, scale)
    }

    var canUndo: Bool { !past.isEmpty }
    var canRedo: Bool { !future.isEmpty }

    var tool: Tool? {
        didSet {
            guard tool != oldValue else { return }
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

    /// Steps and stamps can't be dragged out of this part, or out of the picture when it's nil.
    var limits: CGRect?

    private var area: CGRect { limits ?? picture.bounds.cgRect }

    /// The highlighter remembers its own color, because red ink and a yellow marker is what people want.
    var color: RGB {
        get { tool == .highlighter ? marker : ink }
        set {
            if tool == .highlighter { marker = newValue } else { ink = newValue }
            updatePreview()
            onChange()
        }
    }

    var size = 4 {
        didSet {
            size = max(Self.sizes.lowerBound, min(size, Self.sizes.upperBound))
            guard size != oldValue else { return }
            updatePreview()
            onChange()
        }
    }

    private var lineWidth: CGFloat { CGFloat(size) * scale }
    private var markerWidth: CGFloat { (CGFloat(size) * 4 + 4) * scale }
    private var blockSize: Int { Int((14 * scale).rounded()) } // always the same, it has nothing to do with the line
    var textSize: CGFloat { (10 + CGFloat(size) * 2.5) * scale }

    func toggle(_ other: Tool) { tool = tool == other ? nil : other }

    // MARK: The mouse, in picture pixels

    func press(_ p: CGPoint) {
        if let item = item(at: p) {
            held = Held(before: item, now: item, from: p)
            updatePreview()
            return
        }
        let line = lineWidth
        switch tool {
        case .step:
            let step = nextStep(at: p)
            remember()
            typedNext = nil
            show(items + [step])
        case .stamp: add(nextStamp(at: p))
        case .arrow: draft = ArrowAnnotation(start: p, color: color, width: line)
        case .box: draft = BoxAnnotation(start: p, color: color, width: line)
        case .line: draft = LineAnnotation(start: p, color: color, width: line)
        case .pen: draft = StrokeAnnotation(start: p, color: color, width: line, isHighlighter: false, scale: scale)
        case .highlighter: draft = StrokeAnnotation(start: p, color: color, width: markerWidth, isHighlighter: true, scale: scale)
        case .pixelate: draft = PixelateAnnotation(picture: picture, start: p, block: blockSize)
        case .text, nil: break // typing needs a text field, so the view does that
        }
        aim = nextBrush(at: p)?.drawing(at: p)
        updatePreview()
    }

    func drag(_ p: CGPoint, straight: Bool) {
        if held != nil { moveHeld(to: p); return }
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
            moveHeld(to: p)
            held = nil
            updatePreview()
            return
        }
        guard let finished = draft else { return }
        finished.drag(to: p, straight: straight)
        cancelDraft()
        if !finished.isEmpty { add(finished) }
    }

    /// Drops what's being drawn, or puts the step or stamp being dragged back.
    @discardableResult
    func cancelDraft() -> Bool {
        if let held {
            self.held = nil
            if held.now !== held.before, let state = past.popLast() { restore(state) } else { updatePreview() }
            return true
        }
        guard let dropped = draft else { return false }
        draft = nil
        onRedraw(dropped.bounds)
        updatePreview()
        return true
    }

    // MARK: The list

    func add(_ item: Annotation) {
        remember()
        show(items + [item])
    }

    private var current: State { State(items: items, typedNext: typedNext) }

    /// Call this before changing the items.
    private func remember() {
        past.append(current)
        future.removeAll()
        typed = nil
    }

    private func restore(_ state: State) {
        (typedNext, typed, held) = (state.typedNext, nil, nil)
        show(state.items)
    }

    func undo() {
        guard let state = past.popLast() else { return }
        future.append(current)
        restore(state)
    }

    func redo() {
        guard let state = future.popLast() else { return }
        past.append(current)
        restore(state)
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

    // MARK: Numbered steps and stamps

    private var steps: [StepAnnotation] { items.compactMap { $0 as? StepAnnotation } }

    /// The step or stamp under the mouse, or the one being dragged. Other tools draw over them instead.
    var pointedItem: PlacedAnnotation? { held?.now ?? pointer.flatMap { item(at: $0) } }

    /// True while the canvas draws the mouse pointer itself, as the next step or stamp, or the next line's thickness.
    var replacesCursor: Bool { showsNextItem || brush != nil }

    /// True while the next step or stamp follows the mouse.
    var showsNextItem: Bool { preview != nil }

    /// The typed number, or else the first one that's free after the last step placed.
    var nextNumber: Int {
        if let typedNext { return typedNext }
        let taken = steps.map(\.number)
        var next = (taken.last ?? 0) + 1
        while taken.contains(next) { next += 1 }
        return next
    }

    private func nextStep(at p: CGPoint) -> StepAnnotation {
        StepAnnotation(center: p, number: nextNumber, color: color, radius: (8 + CGFloat(size) * 1.5) * scale)
    }

    private func nextStamp(at p: CGPoint) -> StampAnnotation {
        StampAnnotation(center: p, stamp: stamp, radius: (9 + CGFloat(size) * 2) * scale)
    }

    /// With no tool, steps and stamps can be moved. With one of them, only that kind.
    private func item(at p: CGPoint) -> PlacedAnnotation? {
        let placed = items.compactMap { $0 as? PlacedAnnotation }
        switch tool {
        case nil: return placed.last { $0.contains(p) }
        case .step: return placed.last { $0 is StepAnnotation && $0.contains(p) }
        case .stamp: return placed.last { $0 is StampAnnotation && $0.contains(p) }
        default: return nil
        }
    }

    private func nextBrush(at p: CGPoint) -> BrushTip? {
        switch tool {
        case .arrow, .box, .line, .pen: BrushTip(center: p, width: lineWidth, color: color, isHighlighter: false, scale: scale)
        case .highlighter: BrushTip(center: p, width: markerWidth, color: color, isHighlighter: true, scale: scale)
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
        if let pointer, pointedItem == nil {
            if tool == .step { preview = nextStep(at: pointer) } else if tool == .stamp { preview = nextStamp(at: pointer) }
        }
        if let before { onRedraw(before.bounds) }
        if let preview { onRedraw(preview.bounds) }
    }

    private func moveHeld(to p: CGPoint) {
        guard let held else { return }
        let dx = p.x - held.from.x, dy = p.y - held.from.y
        if held.now === held.before {
            if hypot(dx, dy) < 3 * scale { return } // a click that slipped a little
            remember()
        }
        let center = held.before.center
        let moved = held.before.moved(to: CGPoint(x: min(max(center.x + dx, area.minX), area.maxX), y: min(max(center.y + dy, area.minY), area.maxY)))
        self.held?.now = moved
        show(items.map { item -> Annotation in item === held.now ? moved : item })
    }

    /// Removes the step or stamp under the mouse. The steps that count on from it move up, so 1 2 3 4 without the 2 is
    /// 1 2 3. Numbers after a gap stay as they are, because that gap was made on purpose.
    @discardableResult
    func eraseItem() -> Bool {
        guard let erased = pointedItem else { return false }
        remember()
        held = nil
        let rest = items.filter { $0 !== erased }
        guard let step = erased as? StepAnnotation else { show(rest); return true }
        let taken = Set(rest.compactMap { ($0 as? StepAnnotation)?.number })
        var last = step.number
        if !taken.contains(last) { while taken.contains(last + 1) { last += 1 } }
        show(rest.map { item -> Annotation in
            guard let other = item as? StepAnnotation, other.number > step.number, other.number <= last else { return item }
            return other.renumbered(other.number - 1)
        })
        return true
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
                remember()
                show(items.map { item -> Annotation in item === old ? changed : item })
                after = changed
            }
        } else {
            typedNext = number
            updatePreview()
        }
        typed = Typed(before: before, after: after, number: number, time: time)
        return true
    }
}
