import AppKit

/// Scrolls whatever is under an area of the screen and captures it as one tall picture.
final class ScrollCapture: @unchecked Sendable {
    private static let maxHeight = 30_000, maxPixels = 60_000_000

    /// What came out. Without a picture, either nothing scrolled or the note says what went wrong.
    struct Outcome {
        var picture: PixelBuffer?
        /// Something worth telling the user.
        var note: String?
    }

    private let grab: @Sendable () async throws -> PixelBuffer
    private let size: CGSize, scale: CGFloat, mouse: CGPoint
    private let progress: @Sendable (Int) -> Void

    /// - Parameters:
    ///   - grab: takes a picture of the area.
    ///   - area: in points, in desktop coordinates that count from the top left of the main screen.
    ///   - progress: gets the height so far.
    init(area: CGRect, scale: CGFloat, grab: @escaping @Sendable () async throws -> PixelBuffer, progress: @escaping @Sendable (Int) -> Void) {
        (self.grab, self.size, self.scale, self.progress) = (grab, area.size, scale, progress)
        // Below the middle, because rows are taken from above it: a row highlighted by the mouse stays out of the picture.
        mouse = CGPoint(x: area.midX, y: area.minY + area.height * 0.62)
    }

    /// Cancelling the task ends the capture early and keeps what was collected.
    func run() async throws -> Outcome {
        let before = CGEvent(source: nil)?.location
        defer { if let before { CGWarpMouseCursorPosition(before) } }

        let first = try await grabSettled()
        let stitcher = Stitcher(width: first.width, height: first.height, scale: scale)
        _ = stitcher.add(first)
        CGWarpMouseCursorPosition(mouse)

        var note: String?
        // A Mac can scroll by exact distances. A small step first, to see how far this app really goes, then bigger ones.
        var step = min(80, size.height * 0.35), still = 0
        while !Task.isCancelled && still < 3 {
            if stitcher.totalHeight >= Self.maxHeight || stitcher.totalHeight * first.width >= Self.maxPixels {
                note = "Stopped at \(stitcher.totalHeight.formatted()) pixels, the longest picture Darkshot makes."
                break
            }
            CGWarpMouseCursorPosition(mouse)
            scroll(by: step)
            let expected = Int(step * scale)
            var result = stitcher.add(try await grabSettled(), expected: expected)
            var retries = 0
            while result != .moved && retries < (result == .lost ? 4 : 1) && !Task.isCancelled {
                await pause(150) // still loading, or still animating
                result = stitcher.add(try await grabSettled(), expected: expected)
                retries += 1
            }
            switch result {
            case .lost:
                if !Task.isCancelled { note = "Stopped early because the page changed while it scrolled." }
                still = .max
            case .still: still += 1
            case .moved:
                still = 0
                progress(stitcher.totalHeight)
                // Some apps go further or less far than asked. Aim for about a third of the area at a time.
                let ratio = max(0.2, min(5, CGFloat(abs(stitcher.lastShift)) / scale / step))
                step = max(10, size.height * 0.35 / ratio)
            }
        }
        guard stitcher.hasMoved else { return Outcome(note: note == nil ? nil : "It scrolled, but the pictures don't fit together. Try a bigger area, without a video or animation in it.") }
        if let before { CGWarpMouseCursorPosition(before) }
        _ = stitcher.add(try await grabSettled()) // once more without the mouse over it
        return Outcome(picture: stitcher.finish(), note: note)
    }

    /// Waits for smooth scrolling to finish. Gives up after a while, because a video never settles.
    private func grabSettled() async throws -> PixelBuffer {
        await pause(50)
        var before = try await grab()
        let clock = ContinuousClock(), start = clock.now
        while clock.now - start < .milliseconds(600) {
            await pause(25)
            let now = try await grab()
            if memcmp(now.pixels.baseAddress!, before.pixels.baseAddress!, now.pixels.count * 4) == 0 { return now }
            before = now
        }
        return before
    }

    /// Like `Task.sleep`, but a cancelled task still waits. The last frames matter after Stop too.
    private func pause(_ milliseconds: Int) async {
        await withCheckedContinuation { done in
            DispatchQueue.global(qos: .userInitiated).asyncAfter(deadline: .now() + .milliseconds(milliseconds)) { done.resume() }
        }
    }

    private func scroll(by points: CGFloat) {
        let event = CGEvent(scrollWheelEvent2Source: nil, units: .pixel, wheelCount: 1, wheel1: -Int32(points.rounded()), wheel2: 0, wheel3: 0)
        event?.location = mouse
        event?.post(tap: .cghidEventTap)
    }
}
