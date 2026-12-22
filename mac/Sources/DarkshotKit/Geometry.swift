import CoreGraphics

/// One pixel of a picture.
struct PxPoint: Equatable {
    var x: Int
    var y: Int

    /// The middle of the pixel.
    var center: CGPoint { CGPoint(x: CGFloat(x) + 0.5, y: CGFloat(y) + 0.5) }
}

extension CGPoint {
    static func + (p: CGPoint, d: CGVector) -> CGPoint { CGPoint(x: p.x + d.dx, y: p.y + d.dy) }
    static func - (a: CGPoint, b: CGPoint) -> CGVector { CGVector(dx: a.x - b.x, dy: a.y - b.y) }

    func distance(to other: CGPoint) -> CGFloat { hypot(x - other.x, y - other.y) }

    /// How far it is from the line between two other points.
    func distance(from a: CGPoint, to b: CGPoint) -> CGFloat {
        let dx = b.x - a.x, dy = b.y - a.y, squared = dx * dx + dy * dy
        let along = squared == 0 ? 0 : max(0, min(1, ((x - a.x) * dx + (y - a.y) * dy) / squared))
        return hypot(x - a.x - dx * along, y - a.y - dy * along)
    }
}

extension CGRect {
    /// The rectangle between two corners.
    init(_ a: CGPoint, _ b: CGPoint) { self.init(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y)) }
}

/// A rectangle in picture pixels, counted from the top left. `right` and `bottom` are the first pixel outside it.
struct PxRect: Equatable {
    var x: Int
    var y: Int
    var width: Int
    var height: Int

    var right: Int { x + width }
    var bottom: Int { y + height }
    var isEmpty: Bool { width <= 0 || height <= 0 }
    var cgRect: CGRect { CGRect(x: x, y: y, width: max(0, width), height: max(0, height)) }

    /// The smallest rectangle that includes both pixels.
    static func spanning(_ a: PxPoint, _ b: PxPoint) -> PxRect {
        PxRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x) + 1, height: abs(a.y - b.y) + 1)
    }

    static func edges(_ left: Int, _ top: Int, _ right: Int, _ bottom: Int) -> PxRect {
        PxRect(x: left, y: top, width: right - left, height: bottom - top)
    }

    func contains(_ p: PxPoint) -> Bool { p.x >= x && p.x < right && p.y >= y && p.y < bottom }

    func intersection(_ o: PxRect) -> PxRect {
        let l = max(x, o.x), t = max(y, o.y)
        return PxRect(x: l, y: t, width: max(0, min(right, o.right) - l), height: max(0, min(bottom, o.bottom) - t))
    }
}

/// Which part of the selection the mouse is holding.
struct Grip: OptionSet, Equatable {
    let rawValue: Int
    static let left = Grip(rawValue: 1), top = Grip(rawValue: 2), right = Grip(rawValue: 4), bottom = Grip(rawValue: 8)
    static let inside = Grip(rawValue: 16)

    var isEdge: Bool { !isEmpty && self != .inside }
}

enum Selection {
    /// What a press at this point would grab. Edges win over the inside, corners win over edges.
    static func hitTest(_ area: PxRect, _ p: CGPoint, reach: CGFloat) -> Grip {
        let r = area.cgRect
        guard r.insetBy(dx: -reach, dy: -reach).contains(p) else { return [] }
        // The selection always keeps a grabbable middle, however small it is.
        let inX = min(reach, r.width / 4), inY = min(reach, r.height / 4)
        var grip: Grip = []
        if p.x <= r.minX + inX { grip.insert(.left) } else if p.x >= r.maxX - inX { grip.insert(.right) }
        if p.y <= r.minY + inY { grip.insert(.top) } else if p.y >= r.maxY - inY { grip.insert(.bottom) }
        return grip.isEmpty ? .inside : grip
    }

    /// The selection after dragging a grip by (dx, dy). Dragging an edge past the opposite one flips it.
    static func adjust(_ start: PxRect, _ grip: Grip, dx: Int, dy: Int, limits: PxRect) -> PxRect {
        func clamp(_ v: Int, _ low: Int, _ high: Int) -> Int { max(low, min(v, high)) }

        if grip == .inside {
            var moved = start
            moved.x = clamp(start.x + dx, limits.x, max(limits.x, limits.right - start.width))
            moved.y = clamp(start.y + dy, limits.y, max(limits.y, limits.bottom - start.height))
            return moved
        }
        var (l, t, r, b) = (start.x, start.y, start.right, start.bottom)
        if grip.contains(.left) { l = clamp(l + dx, limits.x, limits.right) }
        if grip.contains(.right) { r = clamp(r + dx, limits.x, limits.right) }
        if grip.contains(.top) { t = clamp(t + dy, limits.y, limits.bottom) }
        if grip.contains(.bottom) { b = clamp(b + dy, limits.y, limits.bottom) }
        if l > r { swap(&l, &r) }
        if t > b { swap(&t, &b) }
        if l == r { if r < limits.right { r += 1 } else { l -= 1 } }
        if t == b { if b < limits.bottom { b += 1 } else { t -= 1 } }
        return .edges(l, t, r, b)
    }
}

/// Where the two toolbars go: tools to the right of the selection and actions below it, moving to the other side or
/// inside the selection when the screen runs out of room. They never cover each other. Counted from the top left.
enum StripPlacement {
    static func place(area: CGRect, screen: CGRect, tools: CGSize, actions: CGSize, gap: CGFloat) -> (tools: CGRect, actions: CGRect) {
        func clamp(_ v: CGFloat, _ low: CGFloat, _ high: CGFloat) -> CGFloat { high < low ? low : max(low, min(v, high)) }

        var ty = clamp(area.maxY - tools.height, screen.minY + gap, screen.maxY - gap - tools.height)
        var tx = area.maxX + gap
        if tx + tools.width > screen.maxX { tx = area.minX - gap - tools.width }
        if tx < screen.minX { tx = area.maxX - gap - tools.width }
        tx = clamp(tx, screen.minX + gap, screen.maxX - gap - tools.width)

        var ax = clamp(area.maxX - actions.width, screen.minX + gap, screen.maxX - gap - actions.width)
        var ay = area.maxY + gap
        if ay + actions.height > screen.maxY { ay = area.minY - gap - actions.height }
        if ay < screen.minY { ay = area.maxY - gap - actions.height }
        ay = clamp(ay, screen.minY + gap, screen.maxY - gap - actions.height)

        if CGRect(origin: CGPoint(x: tx, y: ty), size: tools).intersects(CGRect(origin: CGPoint(x: ax, y: ay), size: actions)) {
            // First choice: lift the tools above the actions. Otherwise slide the actions aside.
            let lifted = ay - gap - tools.height
            if lifted >= screen.minY { ty = lifted }
            else if tx - gap - actions.width >= screen.minX { ax = tx - gap - actions.width }
            else { ax = min(tx + tools.width + gap, screen.maxX - actions.width) }
        }
        return (CGRect(origin: CGPoint(x: tx.rounded(), y: ty.rounded()), size: tools), CGRect(origin: CGPoint(x: ax.rounded(), y: ay.rounded()), size: actions))
    }
}

/// Finds how far the color under a pixel reaches before it changes. That's how the ruler measures gaps and boxes.
enum EdgeFinder {
    /// - Parameter tolerance: the biggest difference per color channel, 0 to 255, that still counts as the same color.
    /// - Returns: the run of similar pixels left and right of the pixel, and above and below it.
    static func measure(_ picture: PixelBuffer, at p: PxPoint, tolerance: Int) -> PxRect {
        let start = picture[p.x, p.y]
        func same(_ x: Int, _ y: Int) -> Bool {
            let c = picture[x, y]
            return abs(Int(c >> 16) - Int(start >> 16)) <= tolerance
                && abs(Int(c >> 8 & 255) - Int(start >> 8 & 255)) <= tolerance
                && abs(Int(c & 255) - Int(start & 255)) <= tolerance
        }
        var (left, right, top, bottom) = (p.x, p.x, p.y, p.y)
        while left > 0 && same(left - 1, p.y) { left -= 1 }
        while right < picture.width - 1 && same(right + 1, p.y) { right += 1 }
        while top > 0 && same(p.x, top - 1) { top -= 1 }
        while bottom < picture.height - 1 && same(p.x, bottom + 1) { bottom += 1 }
        return .edges(left, top, right + 1, bottom + 1)
    }

    /// "300 × 180 px", with the scaled size too on a Retina screen, because that's the number CSS uses.
    static func describe(_ span: PxRect, scale: CGFloat) -> String {
        let text = "\(span.width) × \(span.height) px"
        guard scale != 1 else { return text }
        func short(_ v: Int) -> String { String(format: "%g", (CGFloat(v) / scale * 10).rounded() / 10) }
        return "\(text)   (\(short(span.width)) × \(short(span.height)) at \(Int((scale * 100).rounded()))%)"
    }
}
