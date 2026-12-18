import Foundation

/// Watches an area of the screen while the user scrolls it, and joins what goes by into one tall picture.
final class ScrollCapture: @unchecked Sendable {
    private static let maxHeight = 30_000, maxPixels = 60_000_000

    /// What came out. Without a picture, either nothing scrolled or the note says what went wrong.
    struct Outcome {
        var picture: PixelBuffer?
        /// Something worth telling the user.
        var note: String?
    }

    private let grab: @Sendable () async throws -> PixelBuffer
    private let scale: CGFloat
    private let progress: @Sendable (Int, Bool) -> Void
    private let clock = ContinuousClock()

    /// - Parameters:
    ///   - grab: takes a picture of the area.
    ///   - progress: gets the height so far, and whether it lost track of the page because that went by too fast.
    init(scale: CGFloat, grab: @escaping @Sendable () async throws -> PixelBuffer, progress: @escaping @Sendable (Int, Bool) -> Void) {
        (self.scale, self.grab, self.progress) = (scale, grab, progress)
    }

    /// Cancelling the task means the user has everything they want.
    func run() async throws -> Outcome {
        var before = try await grabSettled(250)
        let width = before.width, height = before.height
        let stitcher = Stitcher(width: width, height: height, scale: scale)
        _ = stitcher.add(before)

        var note: String?
        var wasSettled = true, lost = false
        var lostSince: ContinuousClock.Instant?
        var said = (height: height, lost: false)
        while !Task.isCancelled {
            if stitcher.totalHeight >= Self.maxHeight || stitcher.totalHeight * width >= Self.maxPixels {
                note = "Stopped at \(stitcher.totalHeight.formatted()) pixels, the longest picture Darkshot makes."
                break
            }
            let now = try await grab()
            let settled = Self.isSame(now, before)
            before = now
            if !settled || !wasSettled {
                lost = stitcher.add(now, settled: settled) == .lost
                lostSince = lost ? lostSince ?? clock.now : nil
            }
            wasSettled = settled
            // A page that's still loading can look lost for a moment.
            let isLost = lostSince.map { clock.now - $0 > .milliseconds(150) } ?? false
            let status = (height: stitcher.totalHeight, lost: isLost)
            if status != said { progress(status.height, status.lost) }
            said = status
            await pause(settled ? 20 : 5)
        }

        // Once more, in case the page was still moving or the mouse was over it.
        if note == nil { lost = stitcher.add(try await grabSettled(600), isEnd: true) == .lost }
        guard stitcher.totalHeight > height else { return Outcome(note: lost ? "It went by too fast. Try again and scroll slower." : nil) }
        if lost { note = "The end is missing, because the page went by too fast there." }
        return Outcome(picture: stitcher.finish(), note: note)
    }

    /// Waits for the page to stop moving. Gives up after a while, because a video never does.
    private func grabSettled(_ patience: Int) async throws -> PixelBuffer {
        await pause(50)
        var before = try await grab()
        let start = clock.now
        while clock.now - start < .milliseconds(patience) {
            await pause(25)
            let now = try await grab()
            if Self.isSame(now, before) { return now }
            before = now
        }
        return before
    }

    private static func isSame(_ a: PixelBuffer, _ b: PixelBuffer) -> Bool {
        memcmp(a.pixels.baseAddress!, b.pixels.baseAddress!, a.pixels.count * 4) == 0
    }

    /// Like `Task.sleep`, but a cancelled task still waits. The last frames matter after Done too.
    private func pause(_ milliseconds: Int) async {
        await withCheckedContinuation { done in
            DispatchQueue.global(qos: .userInitiated).asyncAfter(deadline: .now() + .milliseconds(milliseconds)) { done.resume() }
        }
    }
}
