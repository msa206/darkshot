import AppKit
import CoreVideo
import ImageIO
import UniformTypeIdentifiers

/// A color without transparency, 0xRRGGBB.
struct RGB: Hashable {
    let value: UInt32

    init(_ value: UInt32) { self.value = value & 0xFFFFFF }

    /// Reads "#1A2B3C", "1a2b3c" or "#abc".
    init?(hex: String) {
        var t = hex.trimmingCharacters(in: .whitespaces)
        if t.hasPrefix("#") { t.removeFirst() }
        if t.count == 3 { t = t.map { "\($0)\($0)" }.joined() }
        guard t.count == 6, t.allSatisfy(\.isHexDigit), let v = UInt32(t, radix: 16) else { return nil }
        self.init(v)
    }

    var red: Int { Int(value >> 16) }
    var green: Int { Int(value >> 8 & 255) }
    var blue: Int { Int(value & 255) }
    var hex: String { String(format: "#%06X", value) }
    var cgColor: CGColor { cgColor(alpha: 1) }
    var nsColor: NSColor { NSColor(srgbRed: CGFloat(red) / 255, green: CGFloat(green) / 255, blue: CGFloat(blue) / 255, alpha: 1) }

    func cgColor(alpha: CGFloat) -> CGColor {
        CGColor(srgbRed: CGFloat(red) / 255, green: CGFloat(green) / 255, blue: CGFloat(blue) / 255, alpha: alpha)
    }

    /// Black or white, whichever reads better on this color.
    var readableInk: RGB {
        0.299 * Double(red) + 0.587 * Double(green) + 0.114 * Double(blue) > 150 ? RGB(0x141416) : RGB(0xFFFFFF)
    }
}

/// A picture as plain sRGB pixels, 0xXXRRGGBB, from the top left. The top byte is ignored.
final class PixelBuffer: @unchecked Sendable {
    static let colorSpace = CGColorSpace(name: CGColorSpace.sRGB)!
    private static let layout = CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue

    let width: Int
    let height: Int
    let pixels: UnsafeMutableBufferPointer<UInt32>

    init(width: Int, height: Int, fill: UInt32 = 0) {
        precondition(width > 0 && height > 0)
        (self.width, self.height) = (width, height)
        // Straight from the system, and back to it right away. The usual allocator keeps freed pictures around on macOS 26,
        // hundreds of megabytes of them.
        let count = width * height
        guard let memory = mmap(nil, count * 4, PROT_READ | PROT_WRITE, MAP_ANON | MAP_PRIVATE, -1, 0), memory != MAP_FAILED else { fatalError("Out of memory") }
        pixels = UnsafeMutableBufferPointer(start: memory.bindMemory(to: UInt32.self, capacity: count), count: count)
        if fill != 0 { pixels.update(repeating: fill) }
    }

    convenience init(_ image: CGImage) {
        self.init(width: image.width, height: image.height)
        let context = makeContext()
        context.interpolationQuality = .none
        context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
    }

    /// A picture from a film of the screen, with blue, green, red and an unused byte for each pixel.
    convenience init(_ frame: CVPixelBuffer) {
        self.init(width: CVPixelBufferGetWidth(frame), height: CVPixelBufferGetHeight(frame))
        CVPixelBufferLockBaseAddress(frame, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(frame, .readOnly) }
        guard let from = CVPixelBufferGetBaseAddress(frame), let to = pixels.baseAddress else { return }
        let rowBytes = CVPixelBufferGetBytesPerRow(frame) // often a bit more than the row needs
        for y in 0..<height { memcpy(to + y * width, from + y * rowBytes, width * 4) }
    }

    deinit { munmap(pixels.baseAddress, pixels.count * 4) }

    var bounds: PxRect { PxRect(x: 0, y: 0, width: width, height: height) }

    subscript(x: Int, y: Int) -> UInt32 { pixels[y * width + x] & 0xFFFFFF }

    func color(at p: PxPoint) -> RGB { RGB(self[p.x, p.y]) }

    func row(_ y: Int) -> UnsafeMutableBufferPointer<UInt32> {
        UnsafeMutableBufferPointer(rebasing: pixels[(y * width)..<((y + 1) * width)])
    }

    func crop(_ area: PxRect) -> PixelBuffer {
        let a = area.intersection(bounds)
        let result = PixelBuffer(width: max(1, a.width), height: max(1, a.height))
        guard !a.isEmpty else { return result }
        for y in 0..<a.height {
            (result.pixels.baseAddress! + y * a.width).update(from: pixels.baseAddress! + (a.y + y) * width + a.x, count: a.width)
        }
        return result
    }

    /// Draws straight into the pixels, with the origin at the bottom left as Core Graphics likes it.
    private func makeContext() -> CGContext {
        CGContext(data: pixels.baseAddress, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4, space: Self.colorSpace, bitmapInfo: Self.layout)!
    }

    func cgImage() -> CGImage { makeContext().makeImage()! }

    /// Draws with the origin at the top left, like everything else in Darkshot.
    func draw(_ body: (CGContext) -> Void) {
        let context = makeContext()
        context.translateBy(x: 0, y: CGFloat(height))
        context.scaleBy(x: 1, y: -1)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: true)
        body(context)
        NSGraphicsContext.restoreGraphicsState()
    }

    /// Cuts the area out and draws the annotations on it. Pixels without an annotation stay exactly as they were.
    func composed(_ area: PxRect, _ annotations: [Annotation]) -> PixelBuffer {
        let result = crop(area)
        guard !annotations.isEmpty else { return result }
        result.draw { context in
            context.translateBy(x: -CGFloat(area.x), y: -CGFloat(area.y))
            for annotation in annotations { annotation.draw(in: context) }
        }
        return result
    }

    /// - Parameter scale: 2 on a Retina screen. It's stored in the file, so the picture isn't shown twice as big.
    func png(scale: CGFloat) -> Data {
        let data = NSMutableData()
        let destination = CGImageDestinationCreateWithData(data, UTType.png.identifier as CFString, 1, nil)!
        let dpi = 72 * scale
        CGImageDestinationAddImage(destination, cgImage(), [kCGImagePropertyDPIWidth: dpi, kCGImagePropertyDPIHeight: dpi] as CFDictionary)
        CGImageDestinationFinalize(destination)
        return data as Data
    }
}

extension CGContext {
    /// Images are upside down in a context that counts from the top. This draws one the right way up.
    func drawUpright(_ image: CGImage, in rect: CGRect) {
        saveGState()
        interpolationQuality = .none
        translateBy(x: rect.minX, y: rect.maxY)
        scaleBy(x: 1, y: -1)
        draw(image, in: CGRect(origin: .zero, size: rect.size))
        restoreGState()
    }
}
