import AppKit
import ImageIO

/// The last finished screenshot, with its drawings still separate so they can be changed. Only in memory, and packed,
/// because a picture of a Retina screen takes tens of megabytes.
@MainActor
final class LastShot {
    let area: PxRect
    let scale: CGFloat
    private(set) var items: [Annotation]

    /// The screen it was taken on, or nil when it was in a window of its own.
    private let screen: (id: CGDirectDisplayID, frame: CGRect)?
    private let windows: [PxRect]
    private var unpacked: PixelBuffer?
    private var packed = Data()

    init(_ picture: PixelBuffer, scale: CGFloat, area: PxRect, items: [Annotation], from shot: ScreenShot?) {
        (unpacked, self.scale, self.area, self.items) = (picture, scale, area, items)
        screen = shot.map { ($0.screen.displayID, $0.screen.frame) }
        windows = shot?.windows ?? []
    }

    /// Takes a moment, so the picture itself is there until it's done.
    func pack() async {
        guard let picture = unpacked else { return }
        packed = await Task.detached(priority: .utility) { picture.png(scale: 1) }.value
        unpacked = nil
        items = items.map { ($0 as? PixelateAnnotation)?.on(nil) ?? $0 } // they hold on to the picture too
    }

    /// The whole picture that it was cut out of.
    var picture: PixelBuffer? {
        if let unpacked { return unpacked }
        return CGImageSourceCreateWithData(packed as CFData, nil).flatMap { CGImageSourceCreateImageAtIndex($0, 0, nil) }.map(PixelBuffer.init)
    }

    /// The frozen screen to show it on, or nil for a scrolling capture, or when that screen isn't the same anymore.
    func onScreen() -> ScreenShot? {
        guard let then = screen, let now = NSScreen.screens.first(where: { $0.displayID == then.id }),
              now.frame == then.frame, now.backingScaleFactor == scale, let picture else { return nil }
        return ScreenShot(screen: now, picture: picture, scale: scale, windows: windows)
    }
}
