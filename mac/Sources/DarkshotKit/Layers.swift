import AppKit

/// Something drawn over the screenshot that never gets in the way of the mouse.
class OverlayLayerView: NSView {
    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        layerContentsRedrawPolicy = .onSetNeedsDisplay
    }

    @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }
    override var isFlipped: Bool { true }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

/// Darkens everything outside the selection and draws its frame and handles. Before there's a selection, it lights up the
/// window that a click would take. Made of shapes, so the graphics card does the work.
final class SelectionView: OverlayLayerView {
    private let dim = CAShapeLayer(), frameLine = CAShapeLayer(), shade = CAShapeLayer(), handles = CAShapeLayer()
    private let sizeLabel = LabelView()

    override init(frame: NSRect) {
        super.init(frame: frame)
        dim.fillRule = .evenOdd
        for line in [shade, frameLine] {
            line.fillColor = nil
            line.lineWidth = 1
        }
        shade.strokeColor = CGColor(gray: 0, alpha: 0.55)
        frameLine.strokeColor = Theme.accent.cgColor
        handles.fillColor = Theme.accent.cgColor
        handles.strokeColor = Theme.surface.cgColor
        handles.lineWidth = 1.5
        for layer in [dim, shade, frameLine, handles] { self.layer?.addSublayer(layer) }
        addSubview(sizeLabel)
    }

    /// - Parameters:
    ///   - area: the selection in points, or nil when there's none yet.
    ///   - pointed: the window that a click would take.
    func show(_ area: CGRect?, size: String, handles showHandles: Bool, pointed: CGRect? = nil) {
        CATransaction.begin()
        CATransaction.setDisableActions(true) // no sliding and fading, it has to stick to the mouse
        defer { CATransaction.commit() }
        dim.fillColor = CGColor(gray: 0, alpha: area == nil ? 0.28 : 0.47)
        let outside = CGMutablePath()
        outside.addRect(bounds)
        if let lit = area ?? pointed { outside.addRect(lit) }
        dim.path = outside
        shade.isHidden = area == nil
        frameLine.isHidden = area == nil && pointed == nil
        frameLine.lineWidth = area == nil ? 2 : 1
        handles.isHidden = !showHandles
        sizeLabel.isHidden = area == nil
        guard let a = area else {
            // Inside the window, because many fill the whole screen.
            frameLine.path = pointed.map { CGPath(rect: $0.insetBy(dx: 1, dy: 1), transform: nil) }
            return
        }

        // The frame sits just outside, so every selected pixel stays visible.
        frameLine.path = CGPath(rect: a.insetBy(dx: -0.5, dy: -0.5), transform: nil)
        shade.path = CGPath(rect: a.insetBy(dx: -1.5, dy: -1.5), transform: nil)
        if showHandles {
            let dots = CGMutablePath(), r: CGFloat = 4.5
            for (column, x) in [a.minX, a.midX, a.maxX].enumerated() {
                for (row, y) in [a.minY, a.midY, a.maxY].enumerated() {
                    if column == 1 && (row == 1 || a.width <= 40) || row == 1 && a.height <= 40 { continue }
                    dots.addEllipse(in: CGRect(x: x - r, y: y - r, width: r * 2, height: r * 2))
                }
            }
            handles.path = dots
        }

        let label = Theme.label(size, size: 12.5, bold: true), box = Theme.pillSize(label), gap: CGFloat = 9
        let above = a.minY - gap - box.height >= 0
        // On a selection narrower than the label, grow to the left: the toolbar is on the right.
        let origin = above ? CGPoint(x: max(0, min(a.minX, a.maxX - box.width)), y: a.minY - gap - box.height) : CGPoint(x: a.minX + gap, y: a.minY + gap)
        sizeLabel.show(label, at: origin)
    }
}

/// A dark pill with text.
final class LabelView: OverlayLayerView {
    private var text = NSAttributedString()

    func show(_ text: NSAttributedString, at origin: CGPoint) {
        self.text = text
        frame = CGRect(origin: CGPoint(x: origin.x.rounded(), y: origin.y.rounded()), size: Theme.pillSize(text))
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) { Theme.pill(text, at: .zero) }
}

/// Zoomed-in pixels around the cursor, with the color under the crosshair, and the size while measuring.
final class MagnifierView: OverlayLayerView {
    static let size = CGSize(width: 130, height: 172)
    private static let cells = 15, cell: CGFloat = 8, pad: CGFloat = 5

    private let picture: PixelBuffer
    private var at = PxPoint(x: 0, y: 0)
    private var measured: String?

    init(_ picture: PixelBuffer) {
        self.picture = picture
        super.init(frame: CGRect(origin: .zero, size: Self.size))
    }

    /// - Parameter measured: the size while measuring, or nil in the color picker, which shows the color big instead.
    func show(_ at: PxPoint, measured: String?) {
        (self.at, self.measured) = (at, measured)
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let c = NSGraphicsContext.current?.cgContext else { return }
        let panel = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 9, yRadius: 9)
        Theme.surface.setFill()
        Theme.line.setStroke()
        panel.fill()
        panel.stroke()

        let cells = Self.cells, cell = Self.cell, side = cell * CGFloat(cells)
        let zoom = CGRect(x: Self.pad, y: Self.pad, width: side, height: side)
        c.saveGState()
        NSBezierPath(roundedRect: zoom, xRadius: 5, yRadius: 5).addClip()
        for row in 0..<cells {
            for column in 0..<cells {
                let p = PxPoint(x: at.x + column - cells / 2, y: at.y + row - cells / 2)
                c.setFillColor(picture.bounds.contains(p) ? picture.color(at: p).cgColor : CGColor(gray: 0.06, alpha: 1))
                c.fill(CGRect(x: zoom.minX + CGFloat(column) * cell, y: zoom.minY + CGFloat(row) * cell, width: cell, height: cell))
            }
        }
        let middle = CGRect(x: zoom.minX + CGFloat(cells / 2) * cell, y: zoom.minY + CGFloat(cells / 2) * cell, width: cell, height: cell)
        c.setFillColor(Theme.accent.withAlphaComponent(0.35).cgColor)
        c.fill([
            CGRect(x: middle.minX, y: zoom.minY, width: cell, height: middle.minY - zoom.minY), CGRect(x: middle.minX, y: middle.maxY, width: cell, height: zoom.maxY - middle.maxY),
            CGRect(x: zoom.minX, y: middle.minY, width: middle.minX - zoom.minX, height: cell), CGRect(x: middle.maxX, y: middle.minY, width: zoom.maxX - middle.maxX, height: cell),
        ])
        c.setStrokeColor(CGColor(gray: 0, alpha: 1))
        c.stroke(middle.insetBy(dx: -1.5, dy: -1.5), width: 1)
        c.setStrokeColor(CGColor(gray: 1, alpha: 1))
        c.stroke(middle.insetBy(dx: -0.5, dy: -0.5), width: 1)
        c.restoreGState()

        let color = picture.color(at: at), x = zoom.minX + 4, y = zoom.maxY + 4
        Theme.label(measured ?? color.hex, size: 13, bold: true).draw(at: CGPoint(x: x, y: y))
        if measured == nil {
            Theme.label("\(color.red), \(color.green), \(color.blue)", size: 11, color: Theme.muted).draw(at: CGPoint(x: x, y: y + 18))
            let swatch = NSBezierPath(roundedRect: CGRect(x: zoom.maxX - 30, y: y + 3, width: 26, height: 26), xRadius: 5, yRadius: 5)
            color.nsColor.setFill() // after the labels, because drawing text changes it
            swatch.fill()
            swatch.stroke()
        } else {
            let swatch = NSBezierPath(roundedRect: CGRect(x: x + 0.5, y: y + 21.5, width: 9, height: 9), xRadius: 2, yRadius: 2)
            color.nsColor.setFill()
            swatch.fill()
            swatch.stroke()
            Theme.label(color.hex, size: 11, color: Theme.muted).draw(at: CGPoint(x: x + 15, y: y + 18))
        }
    }
}

/// The ruler: a live cross that stops at edges, or a box once you drag. All in points.
final class RulerView: OverlayLayerView {
    private var span = CGRect.zero, cross: CGPoint?, label: String?, anchor = CGPoint.zero

    /// - Parameters:
    ///   - cross: where the two lines meet, or nil to show a box.
    ///   - label: the size, next to `anchor`. Nil while the magnifier shows it.
    func show(_ span: CGRect, cross: CGPoint?, label: String?, anchor: CGPoint) {
        (self.span, self.cross, self.label, self.anchor) = (span, cross, label, anchor)
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        let path = NSBezierPath()
        if let cross {
            let cap: CGFloat = 5
            path.move(to: CGPoint(x: span.minX, y: cross.y)); path.line(to: CGPoint(x: span.maxX, y: cross.y))
            path.move(to: CGPoint(x: cross.x, y: span.minY)); path.line(to: CGPoint(x: cross.x, y: span.maxY))
            for x in [span.minX + 0.5, span.maxX - 0.5] { path.move(to: CGPoint(x: x, y: cross.y - cap)); path.line(to: CGPoint(x: x, y: cross.y + cap)) }
            for y in [span.minY + 0.5, span.maxY - 0.5] { path.move(to: CGPoint(x: cross.x - cap, y: y)); path.line(to: CGPoint(x: cross.x + cap, y: y)) }
        } else {
            path.appendRect(span.insetBy(dx: min(0.5, span.width / 2), dy: min(0.5, span.height / 2)))
            Theme.accent.withAlphaComponent(0.18).setFill()
            path.fill()
        }
        NSColor.black.withAlphaComponent(0.6).setStroke()
        path.lineWidth = 3
        path.stroke()
        Theme.accent.setStroke()
        path.lineWidth = 1
        path.stroke()

        guard let label else { return }
        let text = Theme.label(label, size: 13, bold: true), size = Theme.pillSize(text), gap: CGFloat = 14
        Theme.pill(text, at: CGPoint(
            x: anchor.x + gap + size.width <= bounds.maxX ? anchor.x + gap : anchor.x - gap - size.width,
            y: anchor.y + gap + size.height <= bounds.maxY ? anchor.y + gap : anchor.y - gap - size.height))
    }
}

/// What you can do right now, in a bar at the bottom of the screen.
final class HintView: FloatingView {
    private let text = NSTextField(labelWithString: "")

    override init() {
        super.init()
        addSubview(text)
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    func show(_ hints: [(keys: String, text: String)]) {
        let line = NSMutableAttributedString()
        for (i, hint) in hints.enumerated() {
            line.append(Theme.label((i == 0 ? "" : "      ") + hint.keys, size: 13, bold: true))
            line.append(Theme.label("  " + hint.text, size: 13, color: Theme.muted))
        }
        text.attributedStringValue = line
        text.sizeToFit()
        text.setFrameOrigin(CGPoint(x: 14, y: 9))
        setFrameSize(CGSize(width: ceil(text.frame.width) + 28, height: ceil(text.frame.height) + 18))
        isHidden = false
    }
}
