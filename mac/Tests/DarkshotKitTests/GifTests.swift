import Foundation
import ImageIO
import XCTest
@testable import DarkshotKit

/// Recordings, read back with a small GIF player that follows the rules to the letter.
final class GifTests: XCTestCase {
    private let width = 320, height = 200

    /// Plays a GIF: what's on the screen during every frame, and for how many hundredths of a second.
    private func play(_ gif: Data) throws -> [(picture: [UInt32], delay: Int)] {
        struct Broken: Error { let at: Int }
        let bytes = [UInt8](gif)
        var at = 0
        func byte() throws -> Int { guard at < bytes.count else { throw Broken(at: at) }; at += 1; return Int(bytes[at - 1]) }
        func number() throws -> Int { let low = try byte(); return low + (try byte()) << 8 }

        XCTAssertEqual(String(decoding: bytes.prefix(6), as: UTF8.self), "GIF89a")
        at = 6
        let width = try number(), height = try number()
        XCTAssertEqual(try byte() & 0x80, 0, "every frame has its own colors")
        at += 2
        var screen = [UInt32](repeating: 0, count: width * height), frames: [(picture: [UInt32], delay: Int)] = []
        var delay = 0, clear = -1
        while true {
            switch try byte() {
            case 0x3B:
                XCTAssertEqual(at, bytes.count, "nothing after the end")
                return frames
            case 0x21 where bytes[at] == 0xF9:
                at += 2
                XCTAssertEqual(try byte(), 0b0101, "the frame stays, and has see-through pixels")
                delay = try number()
                clear = try byte()
                at += 1
            case 0x21:
                at += 1
                while case let size = try byte(), size > 0 { at += size }
            case 0x2C:
                let left = try number(), top = try number(), wide = try number(), high = try number()
                let bits = try byte() & 7 + 1
                let colors = try (0..<(1 << bits)).map { _ in UInt32(try byte() << 16 | (try byte()) << 8 | (try byte())) }
                let smallest = try byte()
                XCTAssertEqual(smallest, bits)
                var packed: [UInt8] = []
                while case let size = try byte(), size > 0 { packed += bytes[at..<(at + size)]; at += size }
                let pixels = try unpack(packed, bits: smallest)
                guard pixels.count == wide * high, left + wide <= width, top + high <= height else { throw Broken(at: at) }
                for (i, index) in pixels.enumerated() where Int(index) != clear { screen[(top + i / wide) * width + left + i % wide] = colors[Int(index)] }
                frames.append((screen, delay))
            default: throw Broken(at: at)
            }
        }
    }

    /// GIF's compression the other way around.
    private func unpack(_ packed: [UInt8], bits: Int) throws -> [UInt8] {
        struct BadCode: Error {}
        let clear = 1 << bits
        var pixels: [UInt8] = [], runs: [[UInt8]] = [], size = bits + 1, last: [UInt8]?
        var held = 0, heldBits = 0
        for byte in packed {
            held |= Int(byte) << heldBits
            heldBits += 8
            while heldBits >= size { // a byte can hold several short codes
                let code = held & (1 << size - 1)
                held >>= size
                heldBits -= size
                if code == clear {
                    runs = (0..<(clear + 2)).map { $0 < clear ? [UInt8($0)] : [] }
                    (size, last) = (bits + 1, nil)
                    continue
                }
                if code == clear + 1 { return pixels }
                guard code < runs.count || code == runs.count && last != nil else { throw BadCode() }
                let run = code < runs.count ? runs[code] : last! + [last![0]]
                if let last, runs.count < 4096 { runs.append(last + [run[0]]) }
                pixels += run
                last = run
                if runs.count == 1 << size && size < 12 { size += 1 }
            }
        }
        throw BadCode() // it has to end with the code for that
    }

    /// How far apart the pixels are that aren't the same, for each of red, green and blue.
    private func differences(_ picture: PixelBuffer, _ played: [UInt32]) -> [Int] {
        func channels(_ color: UInt32) -> [Int] { [Int(color >> 16 & 255), Int(color >> 8 & 255), Int(color & 255)] }
        var result: [Int] = []
        for (a, b) in zip(picture.pixels, played) where (a ^ b) & 0xFFFFFF != 0 || result.isEmpty { result += zip(channels(a), channels(b)).map { abs($0 - $1) } }
        return result
    }

    private func picture(_ width: Int, _ height: Int, _ color: (Int, Int) -> UInt32) -> PixelBuffer {
        let result = PixelBuffer(width: width, height: height)
        for y in 0..<height { for x in 0..<width { result.row(y)[x] = 0xFF000000 | color(x, y) } }
        return result
    }

    /// A window with a few plain colors, and a button that moves over it.
    private func scene(_ at: Int) -> PixelBuffer {
        picture(width, height) { x, y in y < 30 ? 0x4682B4 : (at..<(at + 60)).contains(x) && (90..<114).contains(y) ? 0xFFA500 : 0xFFFFFF }
    }

    func testPlaysBackExactlyWhatWasOnTheScreen() throws {
        let a = scene(20), b = scene(37), c = scene(200), gif = GifWriter(width: width, height: height)
        // b stays for a while. The second to last one is too soon for a frame of its own.
        for (picture, time) in [(a, 0), (b, 0.05), (b, 0.1), (b, 0.15), (c, 0.333), (a, 0.34), (a, 0.4)] { gif.add(picture, at: time) }
        let file = gif.finish(at: 1), played = try play(file)
        XCTAssertEqual(played.map(\.delay), [5, 28, 7, 60], "a still screen is one long frame, and together they last as long as the recording")
        for (i, expected) in [a, b, c, a].enumerated() { XCTAssertEqual(differences(expected, played[i].picture).max(), 0, "frame \(i)") }
        XCTAssertNotNil(file.range(of: Data("NETSCAPE2.0".utf8) + [3, 1, 0, 0, 0]), "it repeats forever")
    }

    func testOnlyChangesTakeUpSpace() {
        var random = SplitMix(state: 3)
        let grays = (0..<(width * height)).map { _ in UInt32.random(in: 10...240, using: &random) }
        let page = picture(width, height) { x, y in grays[y * width + x] * 0x010101 }
        let gif = GifWriter(width: width, height: height)
        gif.add(page, at: 0)
        let first = gif.length
        let changed = picture(width, height) { x, y in (100..<130).contains(x) && (40..<60).contains(y) ? 0x3DDC97 : page[x, y] }
        gif.add(changed, at: 0.05)
        XCTAssertLessThan(gif.length - first, 1000, "bytes for a small square")
        gif.add(picture(width, height) { x, y in changed[x, y] + (x % 3 == 0 ? 2 : 0) }, at: 0.1)
        XCTAssertEqual(gif.frames, 2, "differences nobody can see don't count")
    }

    func testMoreColorsThanFitStayClose() throws {
        func photo(_ turn: Double) -> PixelBuffer {
            picture(width, height) { x, y in
                let distance = Double(x) * cos(turn) + Double(y) * sin(turn), along = max(0, min(1, distance / 340))
                let round = max(0, 1 - hypot(Double(x - 160), Double(y - 110)) / 70)
                let sky = SIMD3<Double>(18 + 214 * along, 32 + 160 * along, 74 + 90 * (1 - along)), ball = SIMD3<Double>(63, 208, 124)
                let color = sky * (1 - round) + ball * round
                return UInt32(color.x) << 16 | UInt32(color.y) << 8 | UInt32(color.z)
            }
        }
        let pictures = (0..<5).map { photo(Double($0) * 0.3) }, gif = GifWriter(width: width, height: height)
        XCTAssertGreaterThan(Set(pictures[1].pixels).count, 2 * 255)
        for (i, picture) in pictures.enumerated() { gif.add(picture, at: Double(i) * 0.05) }
        let played = try play(gif.finish(at: 0.25))
        XCTAssertEqual(played.count, 5)
        for (i, picture) in pictures.enumerated() {
            let off = differences(picture, played[i].picture)
            XCTAssertLessThan(Double(off.reduce(0, +)) / Double(width * height * 3), 3, "frame \(i)")
        }
    }

    /// Noise fills the compression's table over and over, and every number of colors packs differently.
    func testAnyNumberOfColorsAndAnySizeCanBeReadBack() throws {
        var random = SplitMix(state: 5)
        for colors in [1, 2, 3, 4, 5, 15, 16, 17, 127, 128, 254, 255] as [UInt32] {
            for (width, height) in [(1, 1), (7, 3), (211, 173)] {
                func noise() -> PixelBuffer { picture(width, height) { _, _ in .random(in: 0..<colors, using: &random) * 0x010101 } }
                let a = noise(), b = noise(), gif = GifWriter(width: width, height: height)
                gif.add(a, at: 0)
                gif.add(b, at: 0.05)
                let played = try play(gif.finish(at: 0.1))
                XCTAssertEqual(differences(a, played[0].picture).max(), 0, "\(colors) colors at \(width) × \(height)")
                XCTAssertLessThanOrEqual(differences(b, played[played.count - 1].picture).max() ?? 9, 2, "\(colors) colors at \(width) × \(height), second frame")
            }
        }
    }

    /// The Mac's own reader has to agree, because that's what shows them in Messages and Preview.
    func testTheMacReadsIt() throws {
        let gif = GifWriter(width: width, height: height)
        for i in 0..<4 { gif.add(scene(20 + i * 50), at: Double(i) * 0.05) }
        let source = try XCTUnwrap(CGImageSourceCreateWithData(gif.finish(at: 0.2) as CFData, nil))
        XCTAssertEqual(CGImageSourceGetCount(source), 4)
        let last = PixelBuffer(try XCTUnwrap(CGImageSourceCreateImageAtIndex(source, 3, nil)))
        XCTAssertEqual([last[175, 100], last[25, 100], last[25, 10]], [0xFFA500, 0xFFFFFF, 0x4682B4])
        let about = CGImageSourceCopyPropertiesAtIndex(source, 1, nil) as? [CFString: Any], times = about?[kCGImagePropertyGIFDictionary] as? [CFString: Any]
        XCTAssertEqual(try XCTUnwrap(times?[kCGImagePropertyGIFUnclampedDelayTime] as? Double), 0.05, accuracy: 0.001)
    }

    func testBigOnesAreShrunk() {
        for (width, height, expected) in [(640, 360, [640, 360]), (2560, 1440, [1280, 720]), (486, 1440, [432, 1280]), (7680, 20, [1280, 3])] {
            let size = GifRecorder.size(for: PxRect(x: 0, y: 0, width: width, height: height))
            XCTAssertEqual([size.width, size.height], expected)
        }
        XCTAssertEqual([0, 450_000, 1_250_000].map(RecordHud.sizeText), ["1 KB", "450 KB", "1.2 MB"])
    }

    /// Hands out one scene after the other, and remembers what was reported.
    private actor Stage {
        struct Gone: Error {}
        let scenes: [PixelBuffer?], lastsUntil: Int
        private(set) var taken = 0

        init(_ scenes: [PixelBuffer?], lastsUntil: Int = .max) { (self.scenes, self.lastsUntil) = (scenes, lastsUntil) }

        func next() throws -> PixelBuffer? {
            if taken == lastsUntil { throw Gone() }
            taken += 1
            return scenes[taken - 1]
        }
    }

    /// When each picture was taken, in seconds. The recorder reports them one after the other.
    private final class Times: @unchecked Sendable { var all: [TimeInterval] = [] }

    /// The scenes that get a frame of their own. On a busy Mac a picture can come late, and the next one, on time again, is
    /// too soon after it for a GIF. That one is left out, because the one after it has the same changes.
    private func withFrames(_ scenes: [PixelBuffer?], _ times: Times) -> [PixelBuffer] {
        var kept: [PixelBuffer] = [], last = -100
        for (scene, time) in zip(scenes, times.all) {
            let now = Int((time * 100).rounded())
            guard let scene, now - last >= 2 else { continue }
            kept.append(scene)
            last = now
        }
        return kept
    }

    func testRecordingUntilStopped() async throws {
        let scenes = (0..<200).map { $0 % 10 == 4 ? nil : scene($0) }, stage = Stage(scenes), times = Times()
        let made = try await GifRecorder(width: width, height: height) {
            if await stage.taken == 20 { withUnsafeCurrentTask { $0?.cancel() } }
            return try await stage.next()
        } onProgress: { time, _ in times.all.append(time) }.run()
        let taken = await stage.taken
        XCTAssertNil(made.note)
        XCTAssertEqual(taken, 21, "the picture during which it was stopped is the last one")
        XCTAssertGreaterThan(made.length, 0.9)
        XCTAssertLessThan(made.length, 3, "20 waits of 50 ms")
        let played = try play(made.gif), expected = withFrames(scenes, times)
        XCTAssertGreaterThan(expected.count, 9)
        XCTAssertEqual(played.count, expected.count, "nothing new isn't a frame")
        for (i, (scene, frame)) in zip(expected, played).enumerated() { XCTAssertEqual(differences(scene, frame.picture).max(), 0, "frame \(i)") }
        XCTAssertEqual(Double(played.map(\.delay).reduce(0, +)), made.length * 100, accuracy: 3, "it plays at the speed it was recorded")
    }

    func testWhatWasRecordedIsKeptWhenTheScreenGoesAway() async throws {
        let scenes = (0..<5).map { scene($0) }, stage = Stage(scenes, lastsUntil: 5), times = Times()
        let made = try await GifRecorder(width: width, height: height) { try await stage.next() } onProgress: { time, _ in times.all.append(time) }.run()
        XCTAssertEqual(try play(made.gif).count, withFrames(scenes, times).count)

        let nothing = Stage([], lastsUntil: 0)
        do {
            _ = try await GifRecorder(width: width, height: height) { try await nothing.next() }.run()
            XCTFail("without a single picture it's an error")
        } catch is Stage.Gone {}
    }
}
