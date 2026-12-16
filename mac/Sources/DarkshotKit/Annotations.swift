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
    private var points: [CGPoint]
    private let color: RGB, width: CGFloat, isHighlighter: Bool
    private var box: CGRect

    init(start: CGPoint, color: RGB, width: CGFloat, isHighlighter: Bool) {
        (points, self.color, self.width, self.isHighlighter) = ([start], color, width, isHighlighter)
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
        }
        box = box.union(CGRect(origin: points[points.count - 1], size: .zero))
    }

    override func draw(in c: CGContext) {
        if points.count == 1 {
            c.setFillColor(color.cgColor)
            c.fillEllipse(in: CGRect(x: points[0].x - width / 2, y: points[0].y - width / 2, width: width, height: width))
            return
        }
        let path = CGMutablePath()
        path.move(to: points[0])
        if points.count > 2 {
            for i in 1..<(points.count - 1) { // curve through the midpoints to smooth the hand jitter
                path.addQuadCurve(to: CGPoint(x: (points[i].x + points[i + 1].x) / 2, y: (points[i].y + points[i + 1].y) / 2), control: points[i])
            }
        }
        path.addLine(to: points[points.count - 1])
        c.setStrokeColor(color.cgColor(alpha: isHighlighter ? 0.42 : 1))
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

/// A numbered bubble.
final class StepAnnotation: Annotation {
    let number: Int
    private let center: CGPoint, color: RGB, radius: CGFloat

    init(center: CGPoint, number: Int, color: RGB, radius: CGFloat) {
        (self.center, self.number, self.color, self.radius) = (center, number, color, radius)
    }

    private var circle: CGRect { CGRect(x: center.x - radius, y: center.y - radius, width: radius * 2, height: radius * 2) }
    override var bounds: CGRect { circle.insetBy(dx: -radius * 0.2 - 2, dy: -radius * 0.2 - 2) }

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

    /// Plain averages can sometimes be worked back into the original text, because the same text always gives the same
    /// blocks. Mixing in a random neighbor and some noise breaks that link.
    static func blocks(_ source: PixelBuffer, _ area: PxRect, block: Int, seed: UInt64) -> PixelBuffer {
        let cols = (area.width + block - 1) / block, rows = (area.height + block - 1) / block
        var sums = Array(repeating: (r: 0, g: 0, b: 0, n: 0), count: cols * rows)
        for y in 0..<area.height {
            let line = y / block * cols
            for x in 0..<area.width {
                let p = source[area.x + x, area.y + y], i = line + x / block
                sums[i].r += Int(p >> 16)
                sums[i].g += Int(p >> 8 & 255)
                sums[i].b += Int(p & 255)
                sums[i].n += 1
            }
        }

        var random = SplitMix(state: seed)
        var colors = Array(repeating: UInt32(0), count: cols * rows)
        for r in 0..<rows {
            for c in 0..<cols {
                let nr = max(0, min(rows - 1, r + Int.random(in: -1...1, using: &random))), nc = max(0, min(cols - 1, c + Int.random(in: -1...1, using: &random)))
                let own = sums[r * cols + c], other = sums[nr * cols + nc]
                let noise = Int.random(in: -9...9, using: &random), mix = Double.random(in: 0.2...0.5, using: &random)
                func blend(_ a: Int, _ b: Int) -> UInt32 {
                    let v = Double(a) / Double(own.n) * (1 - mix) + Double(b) / Double(other.n) * mix
                    return UInt32(max(0, min(255, Int(v) + noise)))
                }
                colors[r * cols + c] = 0xFF000000 | blend(own.r, other.r) << 16 | blend(own.g, other.g) << 8 | blend(own.b, other.b)
            }
        }

        let result = PixelBuffer(width: area.width, height: area.height)
        for y in 0..<area.height {
            let row = result.row(y), line = y / block * cols
            for x in 0..<area.width { row[x] = colors[line + x / block] }
        }
        return result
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
