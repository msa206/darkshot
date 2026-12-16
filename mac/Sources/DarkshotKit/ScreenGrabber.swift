import AppKit
import ScreenCaptureKit

/// A frozen picture of one screen.
struct ScreenShot {
    let screen: NSScreen
    let picture: PixelBuffer
    /// Picture pixels per point: 2 on a Retina screen.
    let scale: CGFloat
}

/// Takes pictures of the screen. Darkshot's own windows are always left out.
@MainActor
enum ScreenGrabber {
    struct Failure: LocalizedError { let errorDescription: String? }

    /// Every screen at once.
    static func takeAll() async throws -> [ScreenShot] {
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        var shots: [ScreenShot] = []
        for screen in NSScreen.screens {
            guard let display = content.displays.first(where: { $0.displayID == screen.displayID }) else { continue }
            let image = try await grab(filter(display, content), CGRect(origin: .zero, size: screen.frame.size), scale: screen.backingScaleFactor)
            shots.append(ScreenShot(screen: screen, picture: PixelBuffer(image), scale: screen.backingScaleFactor))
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

    private static func filter(_ display: SCDisplay, _ content: SCShareableContent) -> SCContentFilter {
        let own = content.applications.filter { $0.processID == ProcessInfo.processInfo.processIdentifier }
        return SCContentFilter(display: display, excludingApplications: own, exceptingWindows: [])
    }

    private nonisolated static func grab(_ filter: SCContentFilter, _ area: CGRect, scale: CGFloat) async throws -> CGImage {
        let setup = SCStreamConfiguration()
        setup.sourceRect = area
        setup.width = Int((area.width * scale).rounded())
        setup.height = Int((area.height * scale).rounded())
        setup.showsCursor = false
        setup.captureResolution = .best
        setup.colorSpaceName = CGColorSpace.sRGB
        return try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: setup)
    }
}

extension NSScreen {
    var displayID: CGDirectDisplayID { deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID ?? 0 }

    static var withMouse: NSScreen { screens.first { $0.frame.contains(NSEvent.mouseLocation) } ?? main ?? screens[0] }
}
