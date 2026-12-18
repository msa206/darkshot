import AppKit

/// One thing drawn on a screenshot. Coordinates are picture pixels from the top left, and the screen preview and the
/// saved file both go through `draw`, so what you see is what you get.
class Annotation {
    func draw(in c: CGContext) {}

    /// The mouse moved while drawing. `straight` is Shift: snap to a tidy angle or a square.
    func drag(to p: CGPoint, straight: Bool) {}

    /// True when there's nothing worth keeping, like a click without a drag.
    var isEmpty: Bool { false }

    /// Everything it covers, so only that part is redrawn.
    var bounds: CGRect { .null }
}

/// Anything defined by where the drag started and where it is now.
class TwoPointAnnotation: Annotation {
    let start: CGPoint
    fileprivate(set) var end: CGPoint
    fileprivate let width: CGFloat

    fileprivate init(start: CGPoint, width: CGFloat) {
        (self.start, end, self.width) = (start, start, width)
    }

    override var isEmpty: Bool { hypot(end.x - start.x, end.y - start.y) < 3 }

    override var bounds: CGRect {
        let room = width * 3 + 12 // the arrow head is the widest part
        return CGRect(x: min(start.x, end.x), y: min(start.y, end.y), width: abs(end.x - start.x), height: abs(end.y - start.y)).insetBy(dx: -room, dy: -room)
    }

    fileprivate static func snapAngle(_ from: CGPoint, _ to: CGPoint) -> CGPoint {
        let dx = to.x - from.x, dy = to.y - from.y, step = CGFloat.pi / 4
        let angle = (atan2(dy, dx) / step).rounded() * step
        let along = dx * cos(angle) + dy * sin(angle)
        return CGPoint(x: from.x + cos(angle) * along, y: from.y + sin(angle) * along)
    }

    fileprivate static func snapSquare(_ from: CGPoint, _ to: CGPoint) -> CGPoint {
        let dx = to.x - from.x, dy = to.y - from.y, side = max(abs(dx), abs(dy))
        return CGPoint(x: from.x + (dx < 0 ? -side : side), y: from.y + (dy < 0 ? -side : side))
    }
}

final class LineAnnotation: TwoPointAnnotation {
    private let color: RGB

    init(start: CGPoint, color: RGB, width: CGFloat) {
        self.color = color
        super.init(start: start, width: width)
    }

    override func drag(to p: CGPoint, straight: Bool) { end = straight ? Self.snapAngle(start, p) : p }

    override func draw(in c: CGContext) {
        c.setStrokeColor(color.cgColor)
        c.setLineWidth(width)
        c.setLineCap(.round)
        c.strokeLineSegments(between: [start, end])
    }
}

final class ArrowAnnotation: TwoPointAnnotation {
    private let color: RGB

    init(start: CGPoint, color: RGB, width: CGFloat) {
        self.color = color
        super.init(start: start, width: width)
    }

    override func drag(to p: CGPoint, straight: Bool) { end = straight ? Self.snapAngle(start, p) : p }

    override func draw(in c: CGContext) {
        let length = hypot(end.x - start.x, end.y - start.y)
        guard length >= 1 else { return }
        let ux = (end.x - start.x) / length, uy = (end.y - start.y) / length
        let head = min(width * 3.2 + 6, length), half = head * 0.46
        func point(back: CGFloat, side: CGFloat) -> CGPoint {
            CGPoint(x: end.x - ux * back - uy * side, y: end.y - uy * back + ux * side)
        }
        let neck = point(back: head * 0.72, side: 0) // the notch at the back of the head

        c.setStrokeColor(color.cgColor)
        c.setFillColor(color.cgColor)
        c.setLineCap(.round)
        c.setLineJoin(.round)
        c.setLineWidth(width)
        c.strokeLineSegments(between: [start, neck])
        c.setLineWidth(max(1, width * 0.35))
        c.addLines(between: [end, point(back: head, side: half), neck, point(back: head, side: -half)])
        c.closePath()
        c.drawPath(using: .fillStroke)
    }
}

final class BoxAnnotation: TwoPointAnnotation {
    private let color: RGB

    init(start: CGPoint, color: RGB, width: CGFloat) {
        self.color = color
        super.init(start: start, width: width.rounded())
    }

    override func drag(to p: CGPoint, straight: Bool) { end = straight ? Self.snapSquare(start, p) : p }

    override func draw(in c: CGContext) {
        // Odd widths are centered on a pixel and even widths between two, which keeps the edges sharp.
        let shift: CGFloat = Int(width) % 2 == 0 ? 0 : 0.5
        let a = CGPoint(x: start.x.rounded(.down) + shift, y: start.y.rounded(.down) + shift)
        let b = CGPoint(x: end.x.rounded(.down) + shift, y: end.y.rounded(.down) + shift)
        let rect = CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y))
        let corner = min(width, 5, rect.width / 2, rect.height / 2)
        c.setStrokeColor(color.cgColor)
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
    private let color: RGB, width: CGFloat, isHighlighter: Bool, scale: CGFloat
    private var box: CGRect

    init(start: CGPoint, color: RGB, width: CGFloat, isHighlighter: Bool, scale: CGFloat) {
        (points, line) = ([start], [start])
        (self.color, self.width, self.isHighlighter, self.scale) = (color, width, isHighlighter, scale)
        box = CGRect(origin: start, size: .zero)
    }

    override var isEmpty: Bool { isHighlighter && points.count < 2 }
    override var bounds: CGRect { box.insetBy(dx: -width, dy: -width) }

    override func drag(to p: CGPoint, straight: Bool) {
        let first = points[0]
        if straight {
            points = [first, abs(p.x - first.x) >= abs(p.y - first.y) ? CGPoint(x: p.x, y: first.y) : CGPoint(x: first.x, y: p.y)]
        } else if hypot(p.x - points[points.count - 1].x, p.y - points[points.count - 1].y) >= 1.5 {
            points.append(p)
        } else {
            return
        }
        line = isHighlighter ? points : Stabilizer.smooth(points, scale: scale)
        box = line.reduce(CGRect(origin: first, size: .zero)) { $0.union(CGRect(origin: $1, size: .zero)) }
    }

    override func draw(in c: CGContext) {
        if points.count == 1 {
            let dot = CGRect(x: points[0].x - width / 2, y: points[0].y - width / 2, width: width, height: width)
            c.setFillColor(color.cgColor(alpha: isHighlighter ? Self.highlighterOpacity : 1))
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
        c.setStrokeColor(color.cgColor(alpha: isHighlighter ? Self.highlighterOpacity : 1))
        c.setLineWidth(width)
        c.setLineCap(isHighlighter ? .butt : .round)
        c.setLineJoin(.round)
        c.addPath(path)
        c.strokePath()
    }
}

final class TextAnnotation: Annotation {
    private let origin: CGPoint
    private let text: NSAttributedString

    init(origin: CGPoint, text: String, color: RGB, size: CGFloat) {
        self.origin = origin
        self.text = NSAttributedString(string: text, attributes: [.font: Self.font(size), .foregroundColor: color.nsColor])
    }

    static func font(_ size: CGFloat) -> NSFont { .systemFont(ofSize: size, weight: .semibold) }

    override var isEmpty: Bool { text.string.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    private var size: CGSize { text.boundingRect(with: CGSize(width: 100_000, height: 100_000), options: .usesLineFragmentOrigin).size }
    override var bounds: CGRect { CGRect(origin: origin, size: size).insetBy(dx: -8, dy: -8) }

    override func draw(in c: CGContext) {
        text.draw(with: CGRect(origin: origin, size: CGSize(width: 100_000, height: 100_000)), options: .usesLineFragmentOrigin)
    }
}

/// Something placed with a click, which can be dragged somewhere else or erased: a numbered step or a stamp. It never
/// changes: moving it makes a new one, so undo can keep the old one.
class PlacedAnnotation: Annotation {
    let center: CGPoint
    fileprivate let radius: CGFloat

    fileprivate init(center: CGPoint, radius: CGFloat) { (self.center, self.radius) = (center, radius) }

    fileprivate var circle: CGRect { CGRect(x: center.x - radius, y: center.y - radius, width: radius * 2, height: radius * 2) }
    override var bounds: CGRect { circle.insetBy(dx: -radius * 0.2 - 2, dy: -radius * 0.2 - 2) }

    func contains(_ p: CGPoint) -> Bool { hypot(p.x - center.x, p.y - center.y) <= radius * 1.06 } // with the white edge
    func moved(to p: CGPoint) -> PlacedAnnotation { fatalError("Every kind has its own") }
}

/// A numbered bubble.
final class StepAnnotation: PlacedAnnotation {
    let number: Int
    private let color: RGB

    init(center: CGPoint, number: Int, color: RGB, radius: CGFloat) {
        (self.number, self.color) = (number, color)
        super.init(center: center, radius: radius)
    }

    override func moved(to p: CGPoint) -> PlacedAnnotation { StepAnnotation(center: p, number: number, color: color, radius: radius) }
    func renumbered(_ other: Int) -> StepAnnotation { StepAnnotation(center: center, number: other, color: color, radius: radius) }

    override func draw(in c: CGContext) {
        c.setFillColor(color.cgColor)
        c.setStrokeColor(CGColor(gray: 1, alpha: 1))
        c.setLineWidth(max(1.5, radius * 0.11))
        c.addEllipse(in: circle)
        c.drawPath(using: .fillStroke)
        let size = radius * (number < 10 ? 1.25 : number < 100 ? 1.05 : 0.8)
        let label = NSAttributedString(string: String(number), attributes: [.font: NSFont.systemFont(ofSize: size, weight: .bold), .foregroundColor: color.readableInk.nsColor])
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

    init(center: CGPoint, stamp: Stamp, radius: CGFloat) {
        self.stamp = stamp
        super.init(center: center, radius: radius)
    }

    /// The pointer is placed by its tip, so it points at where you clicked.
    private var arrowBox: CGRect { CGRect(x: center.x, y: center.y, width: radius * 1.3, height: radius * 2) }
    override var bounds: CGRect { stamp == .pointer ? arrowBox.insetBy(dx: -radius * 0.2 - 2, dy: -radius * 0.2 - 2) : super.bounds }

    override func contains(_ p: CGPoint) -> Bool { stamp == .pointer ? arrowBox.insetBy(dx: -3, dy: -3).contains(p) : super.contains(p) }
    override func moved(to p: CGPoint) -> PlacedAnnotation { StampAnnotation(center: p, stamp: stamp, radius: radius) }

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
final class BrushTip: Annotation {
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

/// Covers an area with big blocks so private details can't be read.
final class PixelateAnnotation: TwoPointAnnotation {
    private let picture: PixelBuffer
    private let block: Int
    private let seed = UInt64.random(in: 1...UInt64.max)
    private var area = PxRect(x: 0, y: 0, width: 0, height: 0)
    private var mosaic: CGImage?

    init(picture: PixelBuffer, start: CGPoint, block: Int) {
        (self.picture, self.block) = (picture, block)
        super.init(start: start, width: 1)
    }

    override var isEmpty: Bool { area.width < 3 || area.height < 3 }

    override func drag(to p: CGPoint, straight: Bool) {
        end = straight ? Self.snapSquare(start, p) : p
        func pixel(_ p: CGPoint) -> PxPoint { PxPoint(x: Int(p.x.rounded(.down)), y: Int(p.y.rounded(.down))) }
        let next = PxRect.spanning(pixel(start), pixel(end)).intersection(picture.bounds)
        guard next != area else { return }
        area = next
        mosaic = area.isEmpty ? nil : Self.blocks(picture, area, block: block, seed: seed).cgImage()
    }

    override func draw(in c: CGContext) {
        if let mosaic { c.drawUpright(mosaic, in: area.cgRect) }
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
