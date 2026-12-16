import AppKit

enum Tool: CaseIterable {
    case arrow, box, line, pen, highlighter, text, step, pixelate

    var label: String {
        switch self {
        case .arrow: "Arrow"
        case .box: "Box"
        case .line: "Line"
        case .pen: "Pen"
        case .highlighter: "Highlighter"
        case .text: "Text"
        case .step: "Numbered steps"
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
        case .pixelate: "checkerboard.rectangle"
        }
    }

    /// Placed with a click instead of a drag.
    var isSingleClick: Bool { self == .text || self == .step }
}

/// What's been drawn on a picture, with undo, and which tool, color and size are up next.
/// It knows nothing about views: whoever shows it listens to `onChange` and `onRedraw`.
@MainActor
final class Drawing {
    static let sizes = 1...20

    let picture: PixelBuffer
    /// How many picture pixels a "point" is, so a 4 looks the same on every screen.
    var scale: CGFloat

    private(set) var items: [Annotation] = []
    private(set) var draft: Annotation?
    private var undone: [Annotation] = []
    private var ink: RGB
    private var marker = RGB(0xFFE000)

    /// Something the toolbar shows has changed.
    var onChange: () -> Void = {}
    /// This part of the picture, in pixels, looks different now.
    var onRedraw: (CGRect) -> Void = { _ in }

    init(picture: PixelBuffer, ink: RGB, scale: CGFloat) {
        (self.picture, self.ink, self.scale) = (picture, ink, scale)
    }

    var canUndo: Bool { !items.isEmpty }
    var canRedo: Bool { !undone.isEmpty }

    var tool: Tool? {
        didSet { if tool != oldValue { onChange() } }
    }

    /// The highlighter remembers its own color, because red ink and a yellow marker is what people want.
    var color: RGB {
        get { tool == .highlighter ? marker : ink }
        set {
            if tool == .highlighter { marker = newValue } else { ink = newValue }
            onChange()
        }
    }

    var size = 4 {
        didSet {
            size = max(Self.sizes.lowerBound, min(size, Self.sizes.upperBound))
            if size != oldValue { onChange() }
        }
    }

    var textSize: CGFloat { (10 + CGFloat(size) * 2.5) * scale }

    func toggle(_ other: Tool) { tool = tool == other ? nil : other }

    // MARK: The mouse, in picture pixels

    func press(_ p: CGPoint) {
        let line = CGFloat(size) * scale
        switch tool {
        case .step: add(StepAnnotation(center: p, number: items.filter { $0 is StepAnnotation }.count + 1, color: color, radius: (8 + CGFloat(size) * 1.5) * scale))
        case .arrow: draft = ArrowAnnotation(start: p, color: color, width: line)
        case .box: draft = BoxAnnotation(start: p, color: color, width: line)
        case .line: draft = LineAnnotation(start: p, color: color, width: line)
        case .pen: draft = StrokeAnnotation(start: p, color: color, width: line, isHighlighter: false)
        case .highlighter: draft = StrokeAnnotation(start: p, color: color, width: (CGFloat(size) * 4 + 4) * scale, isHighlighter: true)
        case .pixelate: draft = PixelateAnnotation(picture: picture, start: p, block: Int(((6 + CGFloat(size) * 2) * scale).rounded()))
        case .text, nil: break // typing needs a text field, so the view does that
        }
    }

    func drag(_ p: CGPoint, straight: Bool) {
        guard let draft else { return }
        onRedraw(draft.bounds)
        draft.drag(to: p, straight: straight)
        onRedraw(draft.bounds)
    }

    func release(_ p: CGPoint, straight: Bool) {
        guard let finished = draft else { return }
        finished.drag(to: p, straight: straight)
        cancelDraft()
        if !finished.isEmpty { add(finished) }
    }

    @discardableResult
    func cancelDraft() -> Bool {
        guard let dropped = draft else { return false }
        draft = nil
        onRedraw(dropped.bounds)
        return true
    }

    // MARK: The list

    func add(_ item: Annotation) {
        items.append(item)
        undone.removeAll()
        onRedraw(item.bounds)
        onChange()
    }

    func undo() {
        guard let item = items.popLast() else { return }
        undone.append(item)
        onRedraw(item.bounds)
        onChange()
    }

    func redo() {
        guard let item = undone.popLast() else { return }
        items.append(item)
        onRedraw(item.bounds)
        onChange()
    }
}
