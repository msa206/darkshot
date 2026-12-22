import AppKit
import ScreenCaptureKit

/// A frozen picture of one screen.
struct ScreenShot {
    let screen: NSScreen
    let picture: PixelBuffer
    /// Picture pixels per point: 2 on a Retina screen.
    let scale: CGFloat
    /// The windows in it, in picture pixels. The one in front comes first.
    var windows: [PxRect] = []
}

/// Takes pictures of the screen. Darkshot's own windows are always left out.
@MainActor
enum ScreenGrabber {
    struct Failure: LocalizedError { let errorDescription: String? }

    /// Every screen at once.
    static func takeAll() async throws -> [ScreenShot] {
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
        var shots: [ScreenShot] = []
        for screen in NSScreen.screens {
            guard let display = content.displays.first(where: { $0.displayID == screen.displayID }) else { continue }
            let image = try await grab(filter(display, content), CGRect(origin: .zero, size: screen.frame.size), scale: screen.backingScaleFactor)
            let picture = PixelBuffer(image)
            shots.append(ScreenShot(screen: screen, picture: picture, scale: screen.backingScaleFactor, windows: Self.windows(
                in: windows, on: CGDisplayBounds(display.displayID), scale: screen.backingScaleFactor, picture: picture.bounds)))
        }
        if shots.isEmpty { throw Failure(errorDescription: "macOS reports no screens.") }
        return shots
    }

    /// For many pictures of the same area in a row. The area is in points, from the top left of the screen.
    static func repeated(_ screen: NSScreen, _ area: CGRect) async throws -> @Sendable () async throws -> PixelBuffer {
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        guard let display = content.displays.first(where: { $0.displayID == screen.displayID }) else { throw Failure(errorDescription: "That screen is gone.") }
        let filter = filter(display, content), scale = screen.backingScaleFactor
        return { PixelBuffer(try await grab(filter, area, scale: scale)) }
    }

    /// Films a part of the screen, with the mouse in it. The area is in points, from the top left of the screen.
    /// - Parameters:
    ///   - width: of the pictures, in pixels. macOS makes them that size.
    static func film(_ screen: NSScreen, _ area: CGRect, width: Int, height: Int) async throws -> ScreenFilm {
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        guard let display = content.displays.first(where: { $0.displayID == screen.displayID }) else { throw Failure(errorDescription: "That screen is gone.") }
        let setup = setup(area, width: width, height: height)
        setup.showsCursor = true
        setup.scalesToFit = true
        setup.preservesAspectRatio = false // it's off by less than a pixel, and keeping it would leave a black edge
        setup.pixelFormat = kCVPixelFormatType_32BGRA
        setup.minimumFrameInterval = CMTime(value: 1, timescale: 60)
        return try await ScreenFilm(filter(display, content), setup)
    }

    /// The windows on one screen that a click can take.
    /// - Parameters:
    ///   - list: what macOS says about every window, the one in front first.
    ///   - screen: where the screen is, in points that count from the top left of the main one.
    nonisolated static func windows(in list: [[String: Any]], on screen: CGRect, scale: CGFloat, picture: PxRect) -> [PxRect] {
        let layers = [0, 3, 8, 101] // normal, floating and dialog windows, and menus. The menu bar and the Dock have others.
        return list.compactMap { window in
            guard let layer = window[kCGWindowLayer as String] as? Int, layers.contains(layer),
                  window[kCGWindowOwnerPID as String] as? Int != Int(ProcessInfo.processInfo.processIdentifier),
                  window[kCGWindowAlpha as String] as? Double ?? 1 > 0,
                  let bounds = window[kCGWindowBounds as String] as? NSDictionary, let frame = CGRect(dictionaryRepresentation: bounds),
                  min(frame.width, frame.height) >= 16 else { return nil }
            func pixels(_ v: CGFloat) -> Int { Int((v * scale).rounded()) }
            let area = PxRect.edges(pixels(frame.minX - screen.minX), pixels(frame.minY - screen.minY), pixels(frame.maxX - screen.minX), pixels(frame.maxY - screen.minY))
            let seen = area.intersection(picture)
            return seen.isEmpty ? nil : seen
        }
    }

    private static func filter(_ display: SCDisplay, _ content: SCShareableContent) -> SCContentFilter {
        let own = content.applications.filter { $0.processID == ProcessInfo.processInfo.processIdentifier }
        return SCContentFilter(display: display, excludingApplications: own, exceptingWindows: [])
    }

    private nonisolated static func grab(_ filter: SCContentFilter, _ area: CGRect, scale: CGFloat) async throws -> CGImage {
        let setup = setup(area, width: Int((area.width * scale).rounded()), height: Int((area.height * scale).rounded()))
        return try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: setup)
    }

    private nonisolated static func setup(_ area: CGRect, width: Int, height: Int) -> SCStreamConfiguration {
        let setup = SCStreamConfiguration()
        setup.sourceRect = area
        (setup.width, setup.height) = (width, height)
        setup.showsCursor = false
        setup.captureResolution = .best
        setup.colorSpaceName = CGColorSpace.sRGB
        return setup
    }
}

/// Films a part of the screen. macOS makes a picture whenever something moves there, and this keeps the newest one.
final class ScreenFilm: NSObject, SCStreamOutput, SCStreamDelegate, @unchecked Sendable {
    private let lock = NSLock()
    private var stream: SCStream?
    /// The picture from before the film started, in case nothing moves.
    private var first: CGImage?
    private var newest: CVPixelBuffer?
    private var problem: Error?

    fileprivate init(_ filter: SCContentFilter, _ setup: SCStreamConfiguration) async throws {
        super.init()
        first = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: setup)
        let stream = SCStream(filter: filter, configuration: setup, delegate: self)
        try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: DispatchQueue(label: "Darkshot film", qos: .userInteractive))
        try await stream.startCapture()
        self.stream = stream
    }

    /// What it looks like now, or nil when that's still the same as last time.
    func next() throws -> PixelBuffer? {
        let (newest, first, problem) = lock.withLock {
            defer { (self.newest, self.first) = (nil, nil) }
            return (self.newest, self.first, self.problem)
        }
        if let newest { return PixelBuffer(newest) }
        if let first { return PixelBuffer(first) }
        if let problem { throw problem }
        return nil
    }

    func stop() { stream?.stopCapture { _ in } }

    func stream(_ stream: SCStream, didOutputSampleBuffer sample: CMSampleBuffer, of type: SCStreamOutputType) {
        let about = CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]]
        guard let status = about?.first?[.status] as? Int, [.complete, .started].contains(SCFrameStatus(rawValue: status)), let picture = sample.imageBuffer else { return }
        lock.withLock { newest = picture }
    }

    /// Someone pressed the stop button that macOS shows in the menu bar, or the screen is gone.
    func stream(_ stream: SCStream, didStopWithError error: Error) { lock.withLock { problem = error } }
}

extension NSScreen {
    var displayID: CGDirectDisplayID { deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID ?? 0 }

    static var withMouse: NSScreen { screens.first { $0.frame.contains(NSEvent.mouseLocation) } ?? main ?? screens[0] }
}
