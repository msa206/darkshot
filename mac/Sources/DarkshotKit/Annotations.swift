import AppKit

/// What something is drawn with. The size goes from 1 to 20, and each kind of drawing makes its own pixels out of it.
struct Ink: Equatable {
    var color: RGB
    var size: Int
    /// Picture pixels per point where it's drawn, so a 4 looks the same on every screen.
    var scale: CGFloat

    var line: CGFloat { CGFloat(size) * scale }
    var marker: CGFloat { (CGFloat(size) * 4 + 4) * scale }
    var text: CGFloat { (10 + CGFloat(size) * 2.5) * scale }
    var step: CGFloat { (8 + CGFloat(size) * 1.5) * scale }
    var stamp: CGFloat { (9 + CGFloat(size) * 2) * scale }
}

/// Anything that shows up on top of the picture. Coordinates are picture pixels from the top left.
class Drawable {
    func draw(in c: CGContext) {}

    /// Everything it covers, so only that part is redrawn.
    var bounds: CGRect { .null }
}

/// One thing drawn on a screenshot. The screen preview and the saved file both go through `draw`, so what you see is what
/// you get. Once it's finished it never changes: moving or resizing it makes a new one, so undo can keep the old one.
class Annotation: Drawable {
    /// The mouse moved while drawing. `straight` is Shift: snap to a tidy angle or a square.
    func drag(to p: CGPoint, straight: Bool) {}

    /// True when there's nothing worth keeping, like a click without a drag.
    var isEmpty: Bool { false }

    /// Its color and size, or nil when it has neither.
    var ink: Ink? { nil }

    /// False when the color is part of what it is, like a green check.
    var hasColor: Bool { ink != nil }

    /// The same thing in another color or size.
    func with(_ ink: Ink) -> Annotation { self }

    func moved(by distance: CGVector) -> Annotation { fatalError("Every kind has its own") }

    /// The space it takes up, give or take the thickness of a straight line.
    var outline: CGRect { .null }

    /// True when a press here grabs it. `reach` is how close is close enough for a thin line.
    func contains(_ p: CGPoint, reach: CGFloat) -> Bool { false }

    /// The points that change its shape, and which way each one goes. Inside means any way.
    var handles: [(at: CGPoint, grip: Grip)] { [] }

    /// The same thing after dragging one of its handles to a point.
    func reshaped(_ handle: Int, to p: CGPoint, straight: Bool) -> Annotation { self }
}

/// Anything defined by where the drag started and where it is now.
class TwoPointAnnotation: Annotation {
    let start: CGPoint
    private(set) var end: CGPoint

    fileprivate init(start: CGPoint, end: CGPoint) { (self.start, self.end) = (start, end) }

    /// The same thing somewhere else.
    fileprivate func between(_ start: CGPoint, _ end: CGPoint) -> TwoPointAnnotation { fatalError("Every kind has its own") }

    /// Where the end goes when it has to be tidy.
    fileprivate func snap(_ from: CGPoint, _ to: CGPoint) -> CGPoint { to }

    override var isEmpty: Bool { start.distance(to: end) < 3 }
    override var outline: CGRect { CGRect(start, end) }
    override func drag(to p: CGPoint, straight: Bool) { end = straight ? snap(start, p) : p }
    override func moved(by distance: CGVector) -> Annotation { between(start + distance, end + distance) }
}

/// Two ends that can each be dragged somewhere else.
class StraightAnnotation: TwoPointAnnotation {
    fileprivate let style: Ink

    init(start: CGPoint, end: CGPoint, ink: Ink) {
        style = ink
        super.init(start: start, end: end)
    }

    override var ink: Ink? { style }
    override var handles: [(at: CGPoint, grip: Grip)] { [(start, .inside), (end, .inside)] }

    override var bounds: CGRect {
        let room = style.line * 3 + 12 // the arrow head is the widest part
        return outline.insetBy(dx: -room, dy: -room)
    }

    override func contains(_ p: CGPoint, reach: CGFloat) -> Bool { p.distance(from: start, to: end) <= style.line / 2 + reach }

    override fileprivate func snap(_ from: CGPoint, _ to: CGPoint) -> CGPoint {
        let d = to - from, step = CGFloat.pi / 4
        let angle = (atan2(d.dy, d.dx) / step).rounded() * step
        let along = d.dx * cos(angle) + d.dy * sin(angle)
        return CGPoint(x: from.x + cos(angle) * along, y: from.y + sin(angle) * along)
    }

    override func reshaped(_ handle: Int, to p: CGPoint, straight: Bool) -> Annotation {
        handle == 0 ? between(straight ? snap(end, p) : p, end) : between(start, straight ? snap(start, p) : p)
    }
}

/// Four sides and four corners that can be dragged.
class RectangleAnnotation: TwoPointAnnotation {
    private static let grips: [Grip] = [[.left, .top], .top, [.right, .top], .right, [.right, .bottom], .bottom, [.left, .bottom], .left]

    override var handles: [(at: CGPoint, grip: Grip)] { Self.grips.map { (corner($0), $0) } }

    override fileprivate func snap(_ from: CGPoint, _ to: CGPoint) -> CGPoint {
        let d = to - from, side = max(abs(d.dx), abs(d.dy))
        return CGPoint(x: from.x + (d.dx < 0 ? -side : side), y: from.y + (d.dy < 0 ? -side : side))
    }

    /// The point on the outline that a grip holds.
    private func corner(_ grip: Grip) -> CGPoint {
        let box = outline
        return CGPoint(x: grip.contains(.left) ? box.minX : grip.contains(.right) ? box.maxX : box.midX,
                       y: grip.contains(.top) ? box.minY : grip.contains(.bottom) ? box.maxY : box.midY)
    }

    override func reshaped(_ handle: Int, to p: CGPoint, straight: Bool) -> Annotation {
        let grip = Self.grips[handle], box = outline
        let isSideways = grip.contains(.left) || grip.contains(.right), isUpright = grip.contains(.top) || grip.contains(.bottom)
        let across = corner(Self.grips[(handle + 4) % 8]) // the one that stays where it is
        if isSideways && isUpright { return between(across, straight ? snap(across, p) : p) }
        return isSideways ? between(CGPoint(x: across.x, y: box.minY), CGPoint(x: p.x, y: box.maxY)) : between(CGPoint(x: box.minX, y: across.y), CGPoint(x: box.maxX, y: p.y))
    }
}

final class LineAnnotation: StraightAnnotation {
    override func with(_ ink: Ink) -> Annotation { LineAnnotation(start: start, end: end, ink: ink) }
    override fileprivate func between(_ start: CGPoint, _ end: CGPoint) -> TwoPointAnnotation { LineAnnotation(start: start, end: end, ink: style) }

    override func draw(in c: CGContext) {
        c.setStrokeColor(style.color.cgColor)
        c.setLineWidth(style.line)
        c.setLineCap(.round)
        c.strokeLineSegments(between: [start, end])
    }
}

final class ArrowAnnotation: StraightAnnotation {
    override func with(_ ink: Ink) -> Annotation { ArrowAnnotation(start: start, end: end, ink: ink) }
    override fileprivate func between(_ start: CGPoint, _ end: CGPoint) -> TwoPointAnnotation { ArrowAnnotation(start: start, end: end, ink: style) }

    private var head: CGFloat { min(style.line * 3.2 + 6, start.distance(to: end)) }

    /// A point next to the arrow, counted from its tip.
    private func point(back: CGFloat, side: CGFloat) -> CGPoint {
        let length = start.distance(to: end), ux = (end.x - start.x) / length, uy = (end.y - start.y) / length
        return CGPoint(x: end.x - ux * back - uy * side, y: end.y - uy * back + ux * side)
    }

    override func contains(_ p: CGPoint, reach: CGFloat) -> Bool {
        if super.contains(p, reach: reach) { return true }
        return start.distance(to: end) >= 1 && p.distance(to: point(back: head / 2, side: 0)) <= head / 2 // the head is wider than the line
    }

    override func draw(in c: CGContext) {
        guard start.distance(to: end) >= 1 else { return }
        let head = head, half = head * 0.46
        let neck = point(back: head * 0.72, side: 0) // the notch at the back of the head

        c.setStrokeColor(style.color.cgColor)
        c.setFillColor(style.color.cgColor)
        c.setLineCap(.round)
        c.setLineJoin(.round)
        c.setLineWidth(style.line)
        c.strokeLineSegments(between: [start, neck])
        c.setLineWidth(max(1, style.line * 0.35))
        c.addLines(between: [end, point(back: head, side: half), neck, point(back: head, side: -half)])
        c.closePath()
        c.drawPath(using: .fillStroke)
    }
}

final class BoxAnnotation: RectangleAnnotation {
    private let style: Ink

    init(start: CGPoint, end: CGPoint, ink: Ink) {
        style = ink
        super.init(start: start, end: end)
    }

    private var width: CGFloat { style.line.rounded() }

    override var ink: Ink? { style }
    override func with(_ ink: Ink) -> Annotation { BoxAnnotation(start: start, end: end, ink: ink) }
    override fileprivate func between(_ start: CGPoint, _ end: CGPoint) -> TwoPointAnnotation { BoxAnnotation(start: start, end: end, ink: style) }
    override var bounds: CGRect { outline.insetBy(dx: -width - 2, dy: -width - 2) }

    /// Only its outline. What's inside the box can still be grabbed.
    override func contains(_ p: CGPoint, reach: CGFloat) -> Bool {
        let b = outline, corners = [CGPoint(x: b.minX, y: b.minY), CGPoint(x: b.maxX, y: b.minY), CGPoint(x: b.maxX, y: b.maxY), CGPoint(x: b.minX, y: b.maxY)]
        return (0..<4).contains { p.distance(from: corners[$0], to: corners[($0 + 1) % 4]) <= style.line / 2 + reach }
    }

    override func draw(in c: CGContext) {
        // Odd widths are centered on a pixel and even widths between two, which keeps the edges sharp.
        let shift: CGFloat = Int(width) % 2 == 0 ? 0 : 0.5
        let rect = CGRect(CGPoint(x: start.x.rounded(.down) + shift, y: start.y.rounded(.down) + shift), CGPoint(x: end.x.rounded(.down) + shift, y: end.y.rounded(.down) + shift))
        let corner = min(width, 5, rect.width / 2, rect.height / 2)
        c.setStrokeColor(style.color.cgColor)
        c.setLineWidth(width)
        c.setLineJoin(.round)
        c.addPath(CGPath(roundedRect: rect, cornerWidth: corner, cornerHeight: corner, transform: nil))
        c.strokePath()
    }
}

/// Freehand: the pen, and the see-through highlighter.
final class StrokeAnnotation: Annotation {
    static let highlighterOpacity: CGFloat = 0.42

    private var points: [CGPoint]
    /// The line as it's drawn. The pen's is stabilized.
    private(set) var line: [CGPoint]
    private let style: Ink, isHighlighter: Bool
    /// Around the middle of the line.
    private var box: CGRect

    init(start: CGPoint, ink: Ink, isHighlighter: Bool) {
        (points, line, style, self.isHighlighter) = ([start], [start], ink, isHighlighter)
        box = CGRect(origin: start, size: .zero)
    }

    private init(_ other: StrokeAnnotation, ink: Ink, movedBy d: CGVector) {
        (points, line) = (other.points.map { $0 + d }, other.line.map { $0 + d })
        (style, isHighlighter, box) = (ink, other.isHighlighter, other.box.offsetBy(dx: d.dx, dy: d.dy))
    }

    private var width: CGFloat { isHighlighter ? style.marker : style.line }

    override var ink: Ink? { style }
    override func with(_ ink: Ink) -> Annotation { StrokeAnnotation(self, ink: ink, movedBy: CGVector(dx: 0, dy: 0)) }
    override func moved(by distance: CGVector) -> Annotation { StrokeAnnotation(self, ink: style, movedBy: distance) }
    override var isEmpty: Bool { isHighlighter && points.count < 2 }
    override var outline: CGRect { box.insetBy(dx: -width / 2, dy: -width / 2) }
    override var bounds: CGRect { box.insetBy(dx: -width, dy: -width) }

    override func contains(_ p: CGPoint, reach: CGFloat) -> Bool {
        guard outline.insetBy(dx: -reach, dy: -reach).contains(p) else { return false }
        let near = width / 2 + reach
        return line.count == 1 ? p.distance(to: line[0]) <= near : zip(line, line.dropFirst()).contains { p.distance(from: $0, to: $1) <= near }
    }

    override func drag(to p: CGPoint, straight: Bool) {
        let first = points[0]
        if straight {
            points = [first, abs(p.x - first.x) >= abs(p.y - first.y) ? CGPoint(x: p.x, y: first.y) : CGPoint(x: first.x, y: p.y)]
        } else if p.distance(to: points[points.count - 1]) >= 1.5 {
            points.append(p)
        } else {
            return
        }
        line = isHighlighter ? points : Stabilizer.smooth(points, scale: style.scale)
        box = line.reduce(CGRect(origin: first, size: .zero)) { $0.union(CGRect(origin: $1, size: .zero)) }
    }

    override func draw(in c: CGContext) {
        if points.count == 1 {
            let dot = CGRect(x: points[0].x - width / 2, y: points[0].y - width / 2, width: width, height: width)
            c.setFillColor(style.color.cgColor(alpha: isHighlighter ? Self.highlighterOpacity : 1))
            if isHighlighter { c.fill(dot) } else { c.fillEllipse(in: dot) }
            return
        }
        let path = CGMutablePath()
        path.move(to: line[0])
        if line.count > 2 {
            for i in 1..<(line.count - 1) { // curve through the midpoints, so there are no corners between points
                path.addQuadCurve(to: CGPoint(x: (line[i].x + line[i + 1].x) / 2, y: (line[i].y + line[i + 1].y) / 2), control: line[i])
            }
        }
        path.addLine(to: line[line.count - 1])
        c.setStrokeColor(style.color.cgColor(alpha: isHighlighter ? Self.highlighterOpacity : 1))
        c.setLineWidth(width)
        c.setLineCap(isHighlighter ? .butt : .round)
        c.setLineJoin(.round)
        c.addPath(path)
        c.strokePath()
    }
}

final class TextAnnotation: Annotation {
    /// Its top left corner.
    let origin: CGPoint
    let text: String
    private let style: Ink, letters: NSAttributedString, size: CGSize

    init(origin: CGPoint, text: String, ink: Ink) {
        (self.origin, self.text, style) = (origin, text, ink)
        letters = NSAttributedString(string: text, attributes: [.font: Self.font(ink.text), .foregroundColor: ink.color.nsColor])
        size = letters.boundingRect(with: CGSize(width: 100_000, height: 100_000), options: .usesLineFragmentOrigin).size
    }

    static func font(_ size: CGFloat) -> NSFont { .systemFont(ofSize: size, weight: .semibold) }

    override var isEmpty: Bool { text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    override var ink: Ink? { style }
    override func with(_ ink: Ink) -> Annotation { TextAnnotation(origin: origin, text: text, ink: ink) }
    override func moved(by distance: CGVector) -> Annotation { TextAnnotation(origin: origin + distance, text: text, ink: style) }
    override var outline: CGRect { CGRect(origin: origin, size: size) }
    override var bounds: CGRect { outline.insetBy(dx: -8, dy: -8) }
    override func contains(_ p: CGPoint, reach: CGFloat) -> Bool { outline.insetBy(dx: -reach, dy: -reach).contains(p) }

    override func draw(in c: CGContext) {
        letters.draw(with: CGRect(origin: origin, size: CGSize(width: 100_000, height: 100_000)), options: .usesLineFragmentOrigin)
    }
}

/// Something placed with a click: a numbered step or a stamp.
class PlacedAnnotation: Annotation {
    let center: CGPoint
    fileprivate let style: Ink

    fileprivate init(center: CGPoint, ink: Ink) { (self.center, style) = (center, ink) }

    fileprivate var radius: CGFloat { 0 }
    fileprivate var circle: CGRect { CGRect(x: center.x - radius, y: center.y - radius, width: radius * 2, height: radius * 2) }

    override var ink: Ink? { style }
    override var outline: CGRect { circle }
    override var bounds: CGRect { outline.insetBy(dx: -radius * 0.2 - 2, dy: -radius * 0.2 - 2) }
    override func contains(_ p: CGPoint, reach: CGFloat) -> Bool { p.distance(to: center) <= radius * 1.06 } // with the white edge
}

/// A numbered bubble.
final class StepAnnotation: PlacedAnnotation {
    let number: Int

    init(center: CGPoint, number: Int, ink: Ink) {
        self.number = number
        super.init(center: center, ink: ink)
    }

    override fileprivate var radius: CGFloat { style.step }
    override func with(_ ink: Ink) -> Annotation { StepAnnotation(center: center, number: number, ink: ink) }
    override func moved(by distance: CGVector) -> Annotation { StepAnnotation(center: center + distance, number: number, ink: style) }
    func renumbered(_ other: Int) -> StepAnnotation { StepAnnotation(center: center, number: other, ink: style) }

    override func draw(in c: CGContext) {
        c.setFillColor(style.color.cgColor)
        c.setStrokeColor(CGColor(gray: 1, alpha: 1))
        c.setLineWidth(max(1.5, radius * 0.11))
        c.addEllipse(in: circle)
        c.drawPath(using: .fillStroke)
        let size = radius * (number < 10 ? 1.25 : number < 100 ? 1.05 : 0.8)
        let label = NSAttributedString(string: String(number), attributes: [.font: NSFont.systemFont(ofSize: size, weight: .bold), .foregroundColor: style.color.readableInk.nsColor])
        let box = label.size()
        label.draw(at: CGPoint(x: center.x - box.width / 2, y: center.y - box.height / 2))
    }
}

enum Stamp: CaseIterable {
    case check, cross, warning, question, star, pointer

    var name: String {
        switch self {
        case .check: "Check"
        case .cross: "Cross"
        case .warning: "Warning"
        case .question: "Question"
        case .star: "Star"
        case .pointer: "Mouse pointer"
        }
    }
}

/// A ready-made mark, each in its own color: a check, a cross, a warning, a question, a star, or a mouse pointer.
final class StampAnnotation: PlacedAnnotation {
    let stamp: Stamp

    /// The pointer's outline, with its tip at 0,0, on a grid 20 high.
    private static let arrow: [(x: CGFloat, y: CGFloat)] = [(0, 0), (0, 17), (4.5, 13), (7.5, 20), (10.2, 18.9), (7.3, 12.1), (12.8, 12.1)]

    init(center: CGPoint, stamp: Stamp, ink: Ink) {
        self.stamp = stamp
        super.init(center: center, ink: ink)
    }

    override fileprivate var radius: CGFloat { style.stamp }
    override var hasColor: Bool { false }
    override func with(_ ink: Ink) -> Annotation { StampAnnotation(center: center, stamp: stamp, ink: ink) }
    override func moved(by distance: CGVector) -> Annotation { StampAnnotation(center: center + distance, stamp: stamp, ink: style) }

    /// The pointer is placed by its tip, so it points at where you clicked.
    override var outline: CGRect { stamp == .pointer ? CGRect(x: center.x, y: center.y, width: radius * 1.3, height: radius * 2) : circle }

    override func contains(_ p: CGPoint, reach: CGFloat) -> Bool {
        stamp == .pointer ? outline.insetBy(dx: -3, dy: -3).contains(p) : super.contains(p, reach: reach)
    }

    private var color: RGB {
        switch stamp {
        case .check: RGB(0x22A54B)
        case .cross: RGB(0xE5302A)
        case .warning: RGB(0xFF9F0A)
        case .question: RGB(0x0A7AF0)
        case .star: RGB(0xFFC21A)
        case .pointer: RGB(0xFFFFFF)
        }
    }

    override func draw(in c: CGContext) {
        let white = CGColor(gray: 1, alpha: 1), r = radius
        func at(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: center.x + x * r, y: center.y + y * r) }
        c.setFillColor(color.cgColor)
        c.setStrokeColor(white)
        c.setLineWidth(max(1.5, r * 0.11))
        c.setLineCap(.round)
        c.setLineJoin(.round)
        switch stamp {
        case .pointer:
            c.setStrokeColor(RGB(0x141416).cgColor)
            c.setLineWidth(max(1, r * 0.1))
            c.addLines(between: Self.arrow.map { at($0.x / 10, $0.y / 10) })
            c.closePath()
        case .star:
            c.addLines(between: (0..<10).map { i -> CGPoint in
                let angle = CGFloat(i) * .pi / 5 - .pi / 2, reach: CGFloat = i % 2 == 0 ? 1.08 : 0.47
                return at(cos(angle) * reach, sin(angle) * reach)
            })
            c.closePath()
        default:
            c.addEllipse(in: circle)
        }
        c.drawPath(using: .fillStroke)

        c.setLineWidth(r * 0.2)
        switch stamp {
        case .check:
            c.addLines(between: [at(-0.42, 0.03), at(-0.13, 0.32), at(0.43, -0.28)])
            c.strokePath()
        case .cross:
            c.strokeLineSegments(between: [at(-0.3, -0.3), at(0.3, 0.3), at(0.3, -0.3), at(-0.3, 0.3)])
        case .warning:
            c.strokeLineSegments(between: [at(0, -0.46), at(0, 0.1)])
            c.setFillColor(white)
            c.fillEllipse(in: CGRect(x: center.x - r * 0.12, y: center.y + r * 0.31, width: r * 0.24, height: r * 0.24))
        case .question:
            let label = NSAttributedString(string: "?", attributes: [.font: NSFont.systemFont(ofSize: r * 1.35, weight: .bold), .foregroundColor: NSColor.white])
            let box = label.size()
            label.draw(at: CGPoint(x: center.x - box.width / 2, y: center.y - box.height / 2))
        case .star, .pointer: break
        }
    }
}

/// The mouse pointer for tools that draw lines: a crosshair around a dot as thick as the line, like the brush in a paint
/// app. The highlighter has flat ends, so its dot is a square. Never part of the picture.
final class BrushTip: Drawable {
    let center: CGPoint, width: CGFloat
    private let color: RGB, isHighlighter: Bool, scale: CGFloat, isDrawing: Bool

    init(center: CGPoint, width: CGFloat, color: RGB, isHighlighter: Bool, scale: CGFloat, isDrawing: Bool = false) {
        (self.center, self.width, self.color, self.isHighlighter, self.scale, self.isDrawing) = (center, width, color, isHighlighter, scale, isDrawing)
    }

    /// The same crosshair while the button is down. The line is there instead of the dot.
    func drawing(at p: CGPoint) -> BrushTip { BrushTip(center: p, width: width, color: color, isHighlighter: isHighlighter, scale: scale, isDrawing: true) }

    private var dot: CGRect { CGRect(x: center.x - width / 2, y: center.y - width / 2, width: width, height: width) }
    override var bounds: CGRect { dot.insetBy(dx: -14 * scale, dy: -14 * scale) }

    override func draw(in c: CGContext) {
        if !isDrawing {
            c.setFillColor(color.cgColor(alpha: isHighlighter ? StrokeAnnotation.highlighterOpacity : 1))
            if isHighlighter { c.fill(dot) } else { c.fillEllipse(in: dot) }
        }
        let shape = CGMutablePath()
        for (x, y) in [(1, 0), (-1, 0), (0, 1), (0, -1)] as [(CGFloat, CGFloat)] { // outside the dot, so thin ones aren't covered
            let from = width / 2 + 4 * scale, to = width / 2 + 12 * scale
            shape.move(to: CGPoint(x: center.x + x * from, y: center.y + y * from))
            shape.addLine(to: CGPoint(x: center.x + x * to, y: center.y + y * to))
        }
        c.setLineCap(.square)
        c.setLineWidth(3 * scale)
        c.setStrokeColor(CGColor(gray: 0, alpha: 0.65)) // dark around light shows on anything
        c.addPath(shape)
        c.strokePath()
        c.setLineCap(.butt)
        c.setLineWidth(scale)
        c.setStrokeColor(CGColor(gray: 1, alpha: 1))
        c.addPath(shape)
        c.strokePath()
    }
}

/// What's around the selected drawing: a dot at each point that changes its shape, or a dashed frame when there are none.
/// Never part of the picture.
final class SelectionMarks: Drawable {
    let item: Annotation
    private let scale: CGFloat

    init(_ item: Annotation, scale: CGFloat) { (self.item, self.scale) = (item, scale) }

    override var bounds: CGRect { item.outline.insetBy(dx: -8 * scale, dy: -8 * scale) }

    override func draw(in c: CGContext) {
        let dark = RGB(0x1B1C20).cgColor, white = CGColor(gray: 1, alpha: 1), handles = item.handles
        c.setStrokeColor(dark)
        c.setFillColor(white)
        c.setLineWidth(1.5 * scale)
        for handle in handles {
            c.addEllipse(in: CGRect(x: handle.at.x, y: handle.at.y, width: 0, height: 0).insetBy(dx: -4.5 * scale, dy: -4.5 * scale))
            c.drawPath(using: .fillStroke)
        }
        guard handles.isEmpty else { return }

        let frame = CGPath(roundedRect: item.outline.insetBy(dx: -5 * scale, dy: -5 * scale), cornerWidth: 3 * scale, cornerHeight: 3 * scale, transform: nil)
        c.setLineWidth(3 * scale)
        c.addPath(frame)
        c.strokePath()
        c.setStrokeColor(white)
        c.setLineWidth(scale)
        c.setLineCap(.butt)
        c.setLineDash(phase: 0, lengths: [4 * scale, 3 * scale])
        c.addPath(frame)
        c.strokePath()
        c.setLineDash(phase: 0, lengths: [])
    }
}

/// Covers an area with big blocks so private details can't be read.
final class PixelateAnnotation: RectangleAnnotation {
    /// The picture it's on, or nil while the picture is put away. See `on`.
    private let picture: PixelBuffer?
    private let block: Int
    /// Makes the same blocks again, so they don't change while it's moved.
    private let seed: UInt64
    private var shown: (area: PxRect, mosaic: CGImage)?

    init(picture: PixelBuffer?, start: CGPoint, end: CGPoint, block: Int, seed: UInt64 = .random(in: 1...UInt64.max)) {
        (self.picture, self.block, self.seed) = (picture, block, seed)
        super.init(start: start, end: end)
    }

    /// The same blocks on another picture, or on none, so the picture's memory can be freed.
    func on(_ picture: PixelBuffer?) -> PixelateAnnotation { PixelateAnnotation(picture: picture, start: start, end: end, block: block, seed: seed) }

    override fileprivate func between(_ start: CGPoint, _ end: CGPoint) -> TwoPointAnnotation {
        PixelateAnnotation(picture: picture, start: start, end: end, block: block, seed: seed)
    }

    private var area: PxRect {
        func pixel(_ p: CGPoint) -> PxPoint { PxPoint(x: Int(p.x.rounded(.down)), y: Int(p.y.rounded(.down))) }
        return PxRect.spanning(pixel(start), pixel(end)).intersection(picture?.bounds ?? PxRect(x: 0, y: 0, width: 0, height: 0))
    }

    override var isEmpty: Bool { area.width < 3 || area.height < 3 }
    override var bounds: CGRect { outline.insetBy(dx: -2, dy: -2) }
    override func contains(_ p: CGPoint, reach: CGFloat) -> Bool { outline.contains(p) }

    override func draw(in c: CGContext) {
        let area = area
        guard let picture, !area.isEmpty else { return }
        let mosaic = shown.flatMap { $0.area == area ? $0.mosaic : nil } ?? Self.blocks(picture, area, block: block, seed: seed).cgImage()
        shown = (area, mosaic)
        c.drawUpright(mosaic, in: area.cgRect)
    }

    /// Looks pixelated, but every block is made up. Real averages can be matched against guesses until the text is found,
    /// even with noise on top. So this never looks inside the area, only at the color around it.
    static func blocks(_ source: PixelBuffer, _ area: PxRect, block: Int, seed: UInt64) -> PixelBuffer {
        let around = colorAround(source, area)
        let ink: Double = 0.299 * Double(around.red) + 0.587 * Double(around.green) + 0.114 * Double(around.blue) > 128 ? 0 : 255

        let cols = (area.width + block - 1) / block, rows = (area.height + block - 1) / block
        var colors = Array(repeating: UInt32(0), count: cols * rows)
        for r in 0..<rows {
            for c in 0..<cols {
                // From the block's own position, so the blocks don't shimmer while you drag.
                var random = SplitMix(state: seed &+ UInt64(r * 65_537 + c))
                let strength = Double.random(in: 0...0.6, using: &random)
                func mix(_ from: Int) -> UInt32 { UInt32(Double(from) + (ink - Double(from)) * strength) }
                colors[r * cols + c] = 0xFF000000 | mix(around.red) << 16 | mix(around.green) << 8 | mix(around.blue)
            }
        }

        let result = PixelBuffer(width: area.width, height: area.height)
        for y in 0..<area.height {
            let row = result.row(y), line = y / block * cols
            for x in 0..<area.width { row[x] = colors[line + x / block] }
        }
        return result
    }

    /// Roughly the most common color right outside the area, or gray when there's nothing outside it.
    private static func colorAround(_ source: PixelBuffer, _ area: PxRect) -> RGB {
        let outer = PxRect.edges(area.x - 4, area.y - 4, area.right + 4, area.bottom + 4).intersection(source.bounds)
        var counts: [UInt32: Int] = [:], common: UInt32 = 0x808080, most = 0
        for y in outer.y..<outer.bottom {
            let isBeside = y >= area.y && y < area.bottom
            for columns in isBeside ? [outer.x..<area.x, area.right..<outer.right] : [outer.x..<outer.right] {
                for x in columns {
                    let color = source[x, y] & 0xF0F0F0 | 0x080808, count = counts[color, default: 0] + 1
                    counts[color] = count
                    if count > most { (most, common) = (count, color) }
                }
            }
        }
        return RGB(common)
    }
}

/// A small random generator that can start from a seed, so the blocks don't shimmer while you drag.
struct SplitMix: RandomNumberGenerator {
    var state: UInt64

    mutating func next() -> UInt64 {
        state &+= 0x9E3779B97F4A7C15
        var z = state
        z = (z ^ (z >> 30)) &* 0xBF58476D1CE4E5B9
        z = (z ^ (z >> 27)) &* 0x94D049BB133111EB
        return z ^ (z >> 31)
    }
}
