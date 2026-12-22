import AppKit

/// The crosshair for picking an area: white with a dark edge around it, so it shows on anything.
enum Crosshair {
    private static let arm: CGFloat = 12, line: CGFloat = 1, edge: CGFloat = 1
    static let size = 2 * (arm + edge)

    static let cursor = NSCursor(image: NSImage(size: NSSize(width: size, height: size), flipped: false) { _ in draw(); return true }, hotSpot: NSPoint(x: size / 2, y: size / 2))

    static func draw() {
        let middle = size / 2
        for (color, grow) in [(NSColor.black.withAlphaComponent(0.8), edge), (.white, 0)] {
            let long = arm + grow, thin = line + grow, cross = NSBezierPath()
            // One outline instead of two bars, because the see-through edge would be darker where they overlap.
            let quarter: [(CGFloat, CGFloat)] = [(-thin, -thin), (-thin, -long), (thin, -long)]
            for turn in 0..<4 {
                for (i, (x, y)) in quarter.enumerated() {
                    let (dx, dy) = [(x, y), (-y, x), (-x, -y), (y, -x)][turn], at = NSPoint(x: middle + dx, y: middle + dy)
                    if turn == 0 && i == 0 { cross.move(to: at) } else { cross.line(to: at) }
                }
            }
            cross.close()
            color.setFill()
            cross.fill()
        }
    }
}

extension NSCursor {
    static let invisible = NSCursor(image: NSImage(size: NSSize(width: 16, height: 16), flipped: false) { _ in true }, hotSpot: NSPoint(x: 8, y: 8))

    /// The cursor over an edge or a corner, or nil when it's neither.
    static func resizing(_ grip: Grip) -> NSCursor? {
        switch grip {
        case .left, .right: resizeLeftRight
        case .top, .bottom: resizeUpDown
        case [.left, .top], [.right, .bottom]: resizeDiagonally(fallingRight: true)
        case [.right, .top], [.left, .bottom]: resizeDiagonally(fallingRight: false)
        default: nil
        }
    }

    /// The diagonal resize cursors only became public in macOS 15. Before that, the crosshair has to do.
    private static func resizeDiagonally(fallingRight: Bool) -> NSCursor {
        if #available(macOS 15, *) { return .frameResize(position: fallingRight ? .topLeft : .topRight, directions: .all) }
        return Crosshair.cursor
    }
}
