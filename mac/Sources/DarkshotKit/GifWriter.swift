import Foundation

/// Makes an animated GIF while the pictures come in, so a long recording doesn't need the memory for all of them. Each frame
/// only holds the pixels that changed, with up to 255 colors picked for just those pixels.
///
/// It can move between threads, but only one of them can use it at a time.
final class GifWriter: @unchecked Sendable {
    /// Pixels this close to what's already there stay. It's too little to see, and videos flicker by it all the time.
    private static let tolerance: Int32 = 2

    /// In hundredths of a second. Browsers slow down anything shorter.
    private static let shortestFrame = 2

    private static let unchanged: UInt32 = 0xFF000000

    private let width: Int, height: Int
    private var file = Data()
    private let palette = GifPalette(), packer = LzwPacker()
    private let shown: UnsafeMutablePointer<UInt32>, changes: UnsafeMutablePointer<UInt32>, indexes: UnsafeMutablePointer<UInt8>
    private var frameStart = 0
    /// Where the last frame's duration goes, once the next one says how long it was.
    private var delayAt: Int?

    private(set) var frames = 0

    /// The size of the file so far, in bytes.
    var length: Int { file.count }

    init(width: Int, height: Int) {
        (self.width, self.height) = (width, height)
        shown = .allocate(capacity: width * height)
        changes = .allocate(capacity: width * height)
        indexes = .allocate(capacity: width * height)

        file.append(contentsOf: Array("GIF89a".utf8))
        append(width)
        append(height)
        file.append(contentsOf: [0x70, 0, 0]) // no shared colors, every frame brings its own
        file.append(contentsOf: [0x21, 0xFF, 11] + Array("NETSCAPE2.0".utf8) + [3, 1, 0, 0, 0]) // plays forever
    }

    deinit {
        shown.deallocate()
        changes.deallocate()
        indexes.deallocate()
    }

    /// - Parameter time: when the picture was taken, in seconds from the start.
    func add(_ picture: PixelBuffer, at time: TimeInterval) {
        precondition(picture.width == width && picture.height == height, "Every frame has to be the same size.")
        let now = Self.hundredths(time)
        if frames > 0 && now - frameStart < Self.shortestFrame { return } // the next picture will have these changes too
        guard let area = frames == 0 ? picture.bounds : findChanges(picture) else { return } // the last frame just stays a bit longer

        collectChanges(picture, area)
        endFrame(now)
        writeFrame(area)
        frameStart = now
        frames += 1
    }

    /// - Parameter time: when the recording ended. The last frame stays until then.
    func finish(at time: TimeInterval) -> Data {
        endFrame(Self.hundredths(time))
        file.append(0x3B)
        return file
    }

    /// Always rounded from the start, so the rounding never adds up and the GIF plays at the right speed.
    private static func hundredths(_ time: TimeInterval) -> Int { Int((time * 100).rounded()) }

    /// The smallest box around everything that looks different now, or nil when nothing does.
    private func findChanges(_ picture: PixelBuffer) -> PxRect? {
        let width = width, pixels = UnsafePointer(picture.pixels.baseAddress!)
        var left = width, right = 0, top = -1, bottom = 0
        for y in 0..<height {
            let now = pixels + y * width, before = UnsafePointer(shown + y * width)
            if memcmp(now, before, width * 4) == 0 { continue }
            var first = 0
            while first < width && Self.looksSame(now[first], before[first]) { first += 1 }
            if first == width { continue }
            var last = width - 1
            while Self.looksSame(now[last], before[last]) { last -= 1 }
            (left, right) = (min(left, first), max(right, last + 1))
            if top < 0 { top = y }
            bottom = y + 1
        }
        return top < 0 ? nil : .edges(left, top, right, bottom)
    }

    @inline(__always)
    private static func looksSame(_ a: UInt32, _ b: UInt32) -> Bool {
        if (a ^ b) & 0xFFFFFF == 0 { return true }
        func isNear(_ shift: UInt32) -> Bool { abs(Int32(a >> shift & 255) - Int32(b >> shift & 255)) <= tolerance }
        return isNear(16) && isNear(8) && isNear(0)
    }

    private func collectChanges(_ picture: PixelBuffer, _ area: PxRect) {
        let isFirst = frames == 0
        var next = changes
        for y in area.y..<area.bottom {
            let now = UnsafePointer(picture.pixels.baseAddress!) + y * width + area.x, before = shown + y * width + area.x
            for x in 0..<area.width {
                if !isFirst && Self.looksSame(now[x], before[x]) {
                    next[x] = Self.unchanged
                } else {
                    before[x] = now[x]
                    next[x] = now[x] & 0xFFFFFF
                }
            }
            next += area.width
        }
    }

    private func writeFrame(_ area: PxRect) {
        let count = area.width * area.height
        let colors = palette.fit(changes, count, skipping: Self.unchanged, indexes)
        let bits = max(2, Int.bitWidth - colors.leadingZeroBitCount) // room for one more, which means "unchanged"

        file.append(contentsOf: [0x21, 0xF9, 4, 0b0101]) // the frame stays when the next one comes, and it has see-through pixels
        delayAt = file.count
        append(0)
        file.append(contentsOf: [UInt8(colors), 0])

        file.append(0x2C)
        for number in [area.x, area.y, area.width, area.height] { append(number) }
        file.append(UInt8(0x80 | bits - 1))
        var table = [UInt8](repeating: 0, count: 3 << bits)
        for i in 0..<colors {
            let color = palette.colors[i]
            (table[i * 3], table[i * 3 + 1], table[i * 3 + 2]) = (UInt8(color >> 16 & 255), UInt8(color >> 8 & 255), UInt8(color & 255))
        }
        file.append(contentsOf: table)
        packer.write(indexes, count, bits: bits, to: &file)
    }

    private func endFrame(_ now: Int) {
        guard let at = delayAt else { return }
        let delay = max(Self.shortestFrame, min(now - frameStart, 0xFFFF))
        (file[at], file[at + 1]) = (UInt8(delay & 255), UInt8(delay >> 8))
        delayAt = nil
    }

    private func append(_ number: Int) { file.append(contentsOf: [UInt8(number & 255), UInt8(number >> 8 & 255)]) }
}

/// Picks the colors for a frame, and says which one each pixel gets.
private final class GifPalette {
    static let maxColors = 255

    private static let bins = 1 << 18 // similar colors are counted together, 64 steps each of red, green and blue
    private static let slots = 1024

    private struct Bin {
        var count: Int32 = 0, red: Int32 = 0, green: Int32 = 0, blue: Int32 = 0

        var color: SIMD4<Double> { SIMD4(Double(red), Double(green), Double(blue), 0) / Double(count) }
    }

    /// Some of the used bins: how different their colors are, and where to split them.
    private struct Group { let start: Int, end: Int, spread: Double, channel: Int, middle: Double }

    private let exact = UnsafeMutablePointer<UInt32>.allocate(capacity: slots), exactIndex = UnsafeMutablePointer<UInt8>.allocate(capacity: slots)
    private let bins = UnsafeMutablePointer<Bin>.allocate(capacity: bins), nearest = UnsafeMutablePointer<Int16>.allocate(capacity: bins)
    private let used = UnsafeMutablePointer<Int32>.allocate(capacity: bins)
    private var usedCount = 0

    let colors = UnsafeMutablePointer<UInt32>.allocate(capacity: maxColors)

    /// The colors once more, by channel, to compare a pixel with eight of them at a time.
    private typealias Eight = SIMD8<Int32>
    private let red = UnsafeMutablePointer<Eight>.allocate(capacity: 32), green = UnsafeMutablePointer<Eight>.allocate(capacity: 32)
    private let blue = UnsafeMutablePointer<Eight>.allocate(capacity: 32)

    init() { bins.initialize(repeating: Bin(), count: Self.bins) }

    deinit {
        exact.deallocate()
        exactIndex.deallocate()
        bins.deallocate()
        nearest.deallocate()
        used.deallocate()
        colors.deallocate()
        for channel in [red, green, blue] { channel.deallocate() }
    }

    /// - Returns: how many colors there are. That's also the index that the skipped pixels get.
    func fit(_ pixels: UnsafePointer<UInt32>, _ count: Int, skipping skip: UInt32, _ indexes: UnsafeMutablePointer<UInt8>) -> Int {
        fitExactly(pixels, count, skip, indexes) ?? fitClosely(pixels, count, skip, indexes)
    }

    /// Most of what moves on a screen is text and buttons, with few enough colors to keep every one as it is.
    /// - Returns: nil when there are too many.
    private func fitExactly(_ pixels: UnsafePointer<UInt32>, _ count: Int, _ skip: UInt32, _ indexes: UnsafeMutablePointer<UInt8>) -> Int? {
        let exact = exact, exactIndex = exactIndex
        exact.update(repeating: skip, count: Self.slots)
        var found = 0, last = skip, lastIndex: UInt8 = 0
        for i in 0..<count {
            let p = pixels[i]
            if p == skip { continue }
            if p != last {
                var slot = Int((p &* 0x9E3779B1) >> 22)
                while exact[slot] != p && exact[slot] != skip { slot = (slot + 1) & (Self.slots - 1) }
                if exact[slot] == skip {
                    if found == Self.maxColors { return nil }
                    (exact[slot], exactIndex[slot], colors[found]) = (p, UInt8(found), p)
                    found += 1
                }
                (last, lastIndex) = (p, exactIndex[slot])
            }
            indexes[i] = lastIndex
        }
        for i in 0..<count where pixels[i] == skip { indexes[i] = UInt8(found) }
        return found
    }

    private func fitClosely(_ pixels: UnsafePointer<UInt32>, _ count: Int, _ skip: UInt32, _ indexes: UnsafeMutablePointer<UInt8>) -> Int {
        let nearest = nearest
        countColors(pixels, count, skip)
        let found = split()
        // Every color moves to the middle of the pixels that are closest to it. Once gets most of the gain.
        moveToMiddle(found)
        nearest.update(repeating: -1, count: Self.bins)

        for i in 0..<count {
            let p = pixels[i]
            if p == skip { indexes[i] = UInt8(found); continue }
            let bin = Self.bin(p)
            if nearest[bin] < 0 { nearest[bin] = Int16(closest(Int32(p >> 16), Int32(p >> 8 & 255), Int32(p & 255), of: found)) }
            indexes[i] = UInt8(nearest[bin])
        }
        for i in 0..<usedCount { bins[Int(used[i])] = Bin() }
        return found
    }

    @inline(__always)
    private static func bin(_ p: UInt32) -> Int {
        let red = p >> 6 & 0x3F000, green = p >> 4 & 0xFC0, blue = p >> 2 & 0x3F
        return Int(red | green | blue)
    }

    private func countColors(_ pixels: UnsafePointer<UInt32>, _ count: Int, _ skip: UInt32) {
        let bins = bins, used = used
        var usedCount = 0
        for i in 0..<count {
            let p = pixels[i]
            if p == skip { continue }
            let at = Self.bin(p)
            if bins[at].count == 0 {
                used[usedCount] = Int32(at)
                usedCount += 1
            }
            bins[at].count &+= 1
            bins[at].red &+= Int32(p >> 16)
            bins[at].green &+= Int32(p >> 8 & 255)
            bins[at].blue &+= Int32(p & 255)
        }
        self.usedCount = usedCount
    }

    /// Starts with one group of all colors and keeps splitting the one with the biggest differences.
    private func split() -> Int {
        var groups = [look(0, usedCount)]
        while groups.count < Self.maxColors, let widest = groups.indices.max(by: { groups[$0].spread < groups[$1].spread }), groups[widest].spread > 0 {
            let group = groups[widest]
            var low = group.start, high = group.end - 1
            while low <= high {
                if bins[Int(used[low])].color[group.channel] <= group.middle {
                    low += 1
                } else {
                    (used[low], used[high]) = (used[high], used[low])
                    high -= 1
                }
            }
            if low == group.start || low == group.end { // too close to tell apart
                groups[widest] = Group(start: group.start, end: group.end, spread: 0, channel: 0, middle: 0)
            } else {
                groups[widest] = look(group.start, low)
                groups.append(look(low, group.end))
            }
        }

        for channel in [red, green, blue] { channel.update(repeating: Eight(repeating: 10_000), count: 32) } // never the closest
        for (index, group) in groups.enumerated() {
            var sum = SIMD4<Int64>()
            for i in group.start..<group.end { sum &+= Self.total(bins[Int(used[i])]) }
            setColor(index, sum)
        }
        return groups.count
    }

    /// Red, green and blue added up, and how many pixels that is.
    private static func total(_ bin: Bin) -> SIMD4<Int64> { SIMD4(Int64(bin.red), Int64(bin.green), Int64(bin.blue), Int64(bin.count)) }

    private func look(_ start: Int, _ end: Int) -> Group {
        var sum = SIMD4<Double>(), squares = SIMD4<Double>(), total = 0.0
        for i in start..<end {
            let bin = bins[Int(used[i])], color = bin.color, count = Double(bin.count)
            total += count
            sum += color * count
            squares += color * color * count
        }
        let spread = squares - sum * sum / total
        let channel = spread[0] >= spread[1] && spread[0] >= spread[2] ? 0 : spread[1] >= spread[2] ? 1 : 2
        return Group(start: start, end: end, spread: end - start < 2 ? 0 : spread.sum(), channel: channel, middle: sum[channel] / total)
    }

    private func moveToMiddle(_ count: Int) {
        var sums = [SIMD4<Int64>](repeating: SIMD4(), count: count)
        for i in 0..<usedCount {
            let bin = bins[Int(used[i])]
            sums[closest(bin.red / bin.count, bin.green / bin.count, bin.blue / bin.count, of: count)] &+= Self.total(bin)
        }
        for (index, sum) in sums.enumerated() where sum[3] > 0 { setColor(index, sum) }
    }

    private func setColor(_ index: Int, _ sum: SIMD4<Int64>) {
        let count = sum[3], (r, g, b) = ((sum[0] + count / 2) / count, (sum[1] + count / 2) / count, (sum[2] + count / 2) / count)
        (red[index / 8][index % 8], green[index / 8][index % 8], blue[index / 8][index % 8]) = (Int32(r), Int32(g), Int32(b))
        colors[index] = UInt32(r << 16 | g << 8 | b)
    }

    private func closest(_ r: Int32, _ g: Int32, _ b: Int32, of count: Int) -> Int {
        var best = 0, least = Int32.max
        for group in 0..<(count + 7) / 8 {
            let dr = red[group] &- Eight(repeating: r), dg = green[group] &- Eight(repeating: g), db = blue[group] &- Eight(repeating: b)
            let distance = dr &* dr &+ dg &* dg &+ db &* db
            guard distance.min() < least else { continue }
            for lane in 0..<8 where distance[lane] < least { (least, best) = (distance[lane], group * 8 + lane) }
        }
        return best
    }
}

/// GIF's compression: numbers for runs of pixels that came before.
private final class LzwPacker {
    private static let maxCodes = 4096, slots = 16384

    private let runs = UnsafeMutablePointer<Int32>.allocate(capacity: slots), codes = UnsafeMutablePointer<Int16>.allocate(capacity: slots)
    private let block = UnsafeMutablePointer<UInt8>.allocate(capacity: 256)

    deinit {
        runs.deallocate()
        codes.deallocate()
        block.deallocate()
    }

    /// - Parameter bits: how many bits the biggest index needs, from 2 to 8.
    func write(_ pixels: UnsafePointer<UInt8>, _ count: Int, bits: Int, to file: inout Data) {
        let runs = runs, codes = codes, block = block
        var waiting: UInt32 = 0, waitingBits = 0, filled = 0

        func flush() {
            if filled == 0 { return }
            block[0] = UInt8(filled)
            file.append(block, count: filled + 1)
            filled = 0
        }
        func put(_ code: Int, _ size: Int) {
            waiting |= UInt32(code) << UInt32(waitingBits)
            waitingBits += size
            while waitingBits >= 8 {
                filled += 1
                block[filled] = UInt8(truncatingIfNeeded: waiting)
                if filled == 255 { flush() }
                waiting >>= 8
                waitingBits -= 8
            }
        }

        file.append(UInt8(bits))
        let clear = 1 << bits
        var size = bits + 1, next = clear + 2, run = Int32(pixels[0])
        runs.update(repeating: -1, count: Self.slots)
        put(clear, size)
        for i in 1..<max(1, count) {
            let longer = run << 8 | Int32(pixels[i])
            var slot = Int((UInt32(bitPattern: longer) &* 0x9E3779B1) >> 18)
            while runs[slot] != longer && runs[slot] >= 0 { slot = (slot + 1) & (Self.slots - 1) }
            if runs[slot] == longer { run = Int32(codes[slot]); continue }

            put(Int(run), size)
            if next == Self.maxCodes { // full, so start over
                put(clear, size)
                runs.update(repeating: -1, count: Self.slots)
                (size, next) = (bits + 1, clear + 2)
            } else {
                if next == 1 << size { size += 1 }
                (runs[slot], codes[slot]) = (longer, Int16(next))
                next += 1
            }
            run = Int32(pixels[i])
        }
        put(Int(run), size)
        if next == 1 << size && size < 12 { size += 1 }
        put(clear + 1, size) // the end
        if waitingBits > 0 { put(0, 8 - waitingBits) }
        flush()
        file.append(0)
    }
}
