import Foundation

/// Takes the shake out of a hand-drawn line. It starts and ends exactly where the mouse did, so it never lags behind.
/// Distances are in points.
enum Stabilizer {
    private static let step: CGFloat = 2
    private static let light: CGFloat = 4, strong: CGFloat = 18 // how far along the line each point is averaged
    private static let reach: CGFloat = 3 // strong smoothing moves the line at most this far, so corners and letters keep their shape

    static func smooth(_ drawn: [CGPoint], scale: CGFloat) -> [CGPoint] {
        guard drawn.count > 2 else { return drawn }
        let (points, length) = space(drawn, step: step * scale)
        let most = length / 12 / (step * scale) // less on a short line, like a single letter
        guard most >= 0.3 else { return drawn }

        let lightly = filter(points, sigma: min(light / step, most))
        let strongly = filter(points, sigma: min(strong / step, most))
        return zip(lightly, strongly).map { a, b in
            let dx = b.x - a.x, dy = b.y - a.y
            let over: CGFloat = hypot(dx, dy) / (reach * scale)
            let shrink: CGFloat = pow(1 + pow(over, 4), 0.25)
            return CGPoint(x: a.x + dx / shrink, y: a.y + dy / shrink)
        }
    }

    /// The same line with its points evenly spaced, because a fast mouse leaves them far apart.
    private static func space(_ drawn: [CGPoint], step: CGFloat) -> (points: [CGPoint], length: CGFloat) {
        var points = [drawn[0]], walked: CGFloat = 0, next = step
        for (from, to) in zip(drawn, drawn.dropFirst()) {
            let dx = to.x - from.x, dy = to.y - from.y, part = hypot(dx, dy)
            while next <= walked + part {
                let along = (next - walked) / part
                points.append(CGPoint(x: from.x + dx * along, y: from.y + dy * along))
                next += step
            }
            walked += part
        }
        let end = drawn[drawn.count - 1]
        if points.count > 1, walked - (next - step) < step / 2 { points[points.count - 1] = end } else { points.append(end) }
        return (points, walked)
    }

    /// Averaging alone pulls curves inward. Adding back what a second pass takes away keeps their size.
    private static func filter(_ points: [CGPoint], sigma: CGFloat) -> [CGPoint] {
        let once = average(points, sigma: sigma), twice = average(once, sigma: sigma)
        return zip(once, twice).map { CGPoint(x: 2 * $0.x - $1.x, y: 2 * $0.y - $1.y) }
    }

    /// A weighted average of each point's neighbors. The line goes on mirrored past its ends, which keeps them in place.
    private static func average(_ points: [CGPoint], sigma: CGFloat) -> [CGPoint] {
        let last = points.count - 1, reach = min(Int((3 * sigma).rounded(.up)), last)
        let weights = (0...reach).map { i -> CGFloat in
            let distance = CGFloat(i) / sigma
            return exp(-distance * distance / 2)
        }
        let total: CGFloat = 2 * weights.reduce(0, +) - weights[0]

        func at(_ i: Int) -> CGPoint {
            if i < 0 { return CGPoint(x: 2 * points[0].x - points[-i].x, y: 2 * points[0].y - points[-i].y) }
            if i > last { return CGPoint(x: 2 * points[last].x - points[2 * last - i].x, y: 2 * points[last].y - points[2 * last - i].y) }
            return points[i]
        }
        return points.indices.map { i in
            var x = points[i].x * weights[0], y = points[i].y * weights[0]
            for j in stride(from: 1, through: reach, by: 1) {
                let a = at(i - j), b = at(i + j)
                x += (a.x + b.x) * weights[j]
                y += (a.y + b.y) * weights[j]
            }
            return CGPoint(x: x / total, y: y / total)
        }
    }
}
