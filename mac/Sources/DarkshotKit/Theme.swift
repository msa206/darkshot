import AppKit

/// Colors and text styles for everything that floats on top of a screenshot. Settings uses the normal Mac look.
enum Theme {
    static let surface = RGB(0x1B1C20).nsColor
    static let raised = RGB(0x26282D).nsColor
    static let hover = RGB(0x34373D).nsColor
    static let line = RGB(0x3B3E45).nsColor
    static let text = RGB(0xF1F2F4).nsColor
    static let muted = RGB(0xA3A8B1).nsColor
    static let accent = RGB(0x3DDC97).nsColor
    static let accentHover = RGB(0x62E8B0).nsColor
    static let onAccent = RGB(0x071A11).nsColor
    static let warning = RGB(0xFFB340).nsColor
    static let recording = RGB(0xFF4D42).nsColor

    /// The ink colors offered in the toolbar and in Settings.
    static let inks: [(name: String, color: RGB)] = [
        ("Red", RGB(0xFF3B30)), ("Orange", RGB(0xFF9500)), ("Yellow", RGB(0xFFE000)), ("Green", RGB(0x2FC258)), ("Blue", RGB(0x0A84FF)),
        ("Purple", RGB(0xA550E6)), ("Pink", RGB(0xFF3D9A)), ("White", RGB(0xFFFFFF)), ("Gray", RGB(0x8E8E93)), ("Black", RGB(0x141416)),
    ]

    static func label(_ text: String, size: CGFloat, color: NSColor = Theme.text, bold: Bool = false) -> NSAttributedString {
        NSAttributedString(string: text, attributes: [.font: NSFont.monospacedDigitSystemFont(ofSize: size, weight: bold ? .semibold : .regular), .foregroundColor: color])
    }

    /// White-on-dark label.
    static func pill(_ text: NSAttributedString, at origin: CGPoint) {
        let size = pillSize(text)
        surface.setFill()
        NSBezierPath(roundedRect: CGRect(origin: origin, size: size), xRadius: 6, yRadius: 6).fill()
        text.draw(at: CGPoint(x: origin.x + 8, y: origin.y + (size.height - text.size().height) / 2))
    }

    static func pillSize(_ text: NSAttributedString) -> CGSize {
        let size = text.size()
        return CGSize(width: ceil(size.width) + 16, height: ceil(size.height) + 7)
    }
}
