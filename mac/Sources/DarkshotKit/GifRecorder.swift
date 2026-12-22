import Foundation

/// Films an area of the screen and makes a GIF of it on the way. Cancelling the task it runs in ends the recording.
struct GifRecorder: Sendable {
    /// GIFs get heavy fast. This is big enough to read, and small enough to send.
    static let longestSide = 1280

    private static let framesPerSecond = 20.0
    private static let longestTime: TimeInterval = 180
    private static let biggestFile = 100_000_000

    struct Outcome: Sendable {
        let gif: Data, width: Int, height: Int, length: TimeInterval
        /// Something worth telling the user, or nil when all went well.
        var note: String?
    }

    let width: Int, height: Int
    /// Takes a picture of the area, or gives nil when it still looks the same.
    let grab: @Sendable () async throws -> PixelBuffer?
    /// Gets how long it has been filming, in seconds, and the size of the file so far.
    var onProgress: @Sendable (TimeInterval, Int) -> Void = { _, _ in }

    static func size(for area: PxRect) -> (width: Int, height: Int) {
        let scale = min(1, Double(longestSide) / Double(max(area.width, area.height)))
        return (max(1, Int((Double(area.width) * scale).rounded())), max(1, Int((Double(area.height) * scale).rounded())))
    }

    func run() async throws -> Outcome {
        let gif = GifWriter(width: width, height: height), clock = ContinuousClock(), start = clock.now
        func elapsed() -> TimeInterval { (clock.now - start) / .seconds(1) }

        var note: String?, frame = 0.0
        var packing: Task<Void, Never>? // the last picture, while the next one is being taken
        while true {
            let at = frame == 0 ? 0 : elapsed()
            var picture: PixelBuffer?
            var isOver = false
            do { picture = try await grab() } catch where frame > 0 { isOver = true } // macOS has a stop button too. What's there is worth keeping.
            await packing?.value
            let size = gif.length // not later: the next picture is being added then
            onProgress(at, size)
            if let picture { packing = Task.detached(priority: .userInitiated) { gif.add(picture, at: at) } }
            if isOver || Task.isCancelled { break } // only now, so what was on the screen at the end is in it
            if at >= Self.longestTime { note = "Stopped at \(Int(Self.longestTime / 60)) minutes, the longest GIF Darkshot makes." }
            if size >= Self.biggestFile { note = "Stopped at \(Self.biggestFile / 1_000_000) MB, the biggest GIF Darkshot makes." }
            if note != nil { break }

            // Every frame has its own moment. When one took too long, the missed moments are skipped, not made up for.
            frame = max(frame + 1, (elapsed() * Self.framesPerSecond).rounded(.down))
            try? await clock.sleep(until: start + .seconds(frame / Self.framesPerSecond), tolerance: .zero)
        }
        await packing?.value
        let length = elapsed()
        return Outcome(gif: gif.finish(at: length), width: width, height: height, length: length, note: note)
    }
}
