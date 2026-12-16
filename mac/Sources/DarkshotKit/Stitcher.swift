import Foundation

/// Joins pictures of a scrolling page into one tall picture. The Windows version has the same one, in Stitcher.cs.
///
/// Each frame is cut into a grid: one cell per pixel row, in a few dozen side-by-side strips. Comparing cells
/// between two frames shows how far the page moved, and it works strip by strip so that things that don't scroll
/// along (a sidebar, a chat bubble, the scroll bar) can't confuse it.
///
/// Rows are taken from the middle of each frame, never the bottom. That keeps sticky headers, sticky footers and
/// chat bubbles out of the result, and gives images that load late a moment to appear.
final class Stitcher {
    enum Step { case moved, still, lost }

    private let width: Int, height: Int, strips: Int, usableWidth: Int, scale: CGFloat
    private var slices: [PixelBuffer] = []
    private var last: Frame?

    /// Cells that stayed put the last time the page moved: headers, sidebars, chat bubbles.
    private var stuck: [Bool]

    /// How often each column, counted from the right edge, moved against the page. That's how a scroll bar gives itself away.
    private var offbeat: [Int]
    private var moves = 0

    /// Between these rows the page is visible. Above is a sticky header, below a sticky footer.
    private var top = 0, bottom: Int

    /// The row of the last frame up to which the result is complete. Can be past the frame after scrolling back up.
    private var done = 0

    /// Rows collected so far, counting the part of the last frame that will be added at the end.
    private(set) var totalHeight = 0

    /// How far the page moved between the last two frames.
    private(set) var lastShift = 0
    private(set) var hasMoved = false

    /// - Parameter scale: 2 on a Retina screen, to know how wide a scroll bar is.
    init(width: Int, height: Int, scale: CGFloat) {
        (self.width, self.height, self.scale) = (width, height, scale)
        usableWidth = width - min(Int(22 * scale), width / 8) // a scroll bar moves the wrong way
        strips = max(4, min(usableWidth / 48, 32))
        stuck = Array(repeating: false, count: height * strips)
        offbeat = Array(repeating: 0, count: width - usableWidth)
        bottom = height
    }

    /// - Parameter expected: how far the page should have moved, if known. Only used when the two frames share nothing but empty space.
    func add(_ picture: PixelBuffer, expected: Int = 0) -> Step {
        let next = Frame(picture, strips: strips, usableWidth: usableWidth)
        guard let old = last else {
            last = next
            done = height / 2
            take(next, 0, done)
            return .still
        }
        guard let shift = findShift(old, next, expected: expected) else { return .lost }
        if shift == 0 {
            last = next // same place, but maybe an image finished loading
            return .still
        }

        // Everything up to `done` is in the result already. In the new frame that spot is `shift` rows higher.
        // If that puts it behind a sticky header, take the hidden rows from the old frame first.
        findEdges(old, next, shift)
        watchScrollBar(old.picture, next.picture, shift)
        let shadow = top > 0 ? Int(12 * scale) : 0 // a sticky header often casts one on the page below it
        let hidden = top + shadow - (done - shift)
        if hidden > 0 && done < height {
            let upTo = min(done + hidden, height)
            take(old, done, upTo)
            done = upTo
        }
        done -= shift
        stuck = findStuck(old, next, shift)
        last = next
        if done < height / 2 {
            take(next, max(0, done), height / 2)
            done = height / 2
        }
        (lastShift, hasMoved) = (shift, true)
        totalHeight = slices.reduce(0) { $0 + $1.height } + max(0, height - done)
        return .moved
    }

    /// Adds the rest of the last frame and returns the whole picture, without the scroll bar if there was one.
    func finish() -> PixelBuffer {
        if let last, done < height { take(last, max(0, done), height) }
        done = height
        let result = PixelBuffer(width: width, height: max(1, slices.reduce(0) { $0 + $1.height }))
        var at = result.pixels.baseAddress!
        while !slices.isEmpty { // one at a time, because together they're as big as the result
            let slice = slices.removeFirst()
            at.update(from: slice.pixels.baseAddress!, count: slice.pixels.count)
            at += slice.pixels.count
        }
        let bar = scrollBarWidth()
        return bar == 0 ? result : result.crop(PxRect(x: 0, y: 0, width: width - bar, height: result.height))
    }

    private func take(_ frame: Frame, _ from: Int, _ to: Int) {
        if to > from { slices.append(frame.picture.crop(PxRect(x: 0, y: from, width: width, height: to - from))) }
    }

    // MARK: The scroll bar

    private func watchScrollBar(_ a: PixelBuffer, _ b: PixelBuffer, _ shift: Int) {
        moves += 1
        for c in offbeat.indices {
            let x = width - 1 - c, from = max(top, top - shift), end = min(bottom, bottom - shift)
            let moved = (top..<bottom).contains { a[x, $0] != b[x, $0] }
            if moved && from < end && (from..<end).contains(where: { a[x, $0 + shift] != b[x, $0] }) { offbeat[c] += 1 } // it moves, but not along with the page
        }
    }

    private func scrollBarWidth() -> Int {
        func isBar(_ c: Int) -> Bool { offbeat[c] * 10 >= moves * 6 }
        guard moves >= 2, !offbeat.isEmpty else { return 0 }
        var from = 0
        while from < offbeat.count / 2 && !isBar(from) { from += 1 }
        guard isBar(from) else { return 0 }
        var to = from
        while to < offbeat.count && isBar(to) { to += 1 }
        guard to < offbeat.count, let picture = last?.picture else { return 0 } // the whole edge is busy, with a video or so, and that's not a scroll bar
        // The bar slides in a track of one solid color, which goes too.
        func isOneColor(_ x: Int) -> Bool { (1..<height).allSatisfy { picture[x, $0] == picture[x, 0] } }
        while to < min(offbeat.count, Int(17 * scale)) && isOneColor(width - 1 - to) { to += 1 }
        return to
    }

    // MARK: How far did it move

    /// How many rows the page moved up from `a` to `b`, or nil when they don't seem related.
    private func findShift(_ a: Frame, _ b: Frame, expected: Int) -> Int? {
        var changed = 0, unchanged = 0
        for i in a.hash.indices where !(a.flat[i] && b.flat[i]) {
            if a.hash[i] != b.hash[i] { changed += 1 } else if !stuck[i] { unchanged += 1 }
        }
        if changed == 0 { return 0 }

        // Rows that appear exactly once in both frames are landmarks: each one votes for a distance. A word that
        // happens to be in the same place twice votes too, so the top few are compared by what else they explain.
        let (votes, stayed) = countLandmarks(a, b)
        let popular = votes.indices.filter { votes[$0] > 0 }.sorted { votes[$0] > votes[$1] }.prefix(8)
        let most = popular.first.map { votes[$0] } ?? 0
        var best = 0, bestMoved = 0
        for index in popular {
            let distance = index - height
            let (moved, total) = countMoved(a, b, distance)
            let clear = votes[index] >= 8 && votes[index] == most
            if moved > bestMoved && moved >= 6 && Double(moved) >= Double(total) * (clear ? 0.2 : 0.35) && !isContradicted(a, b, distance, moved) {
                (best, bestMoved) = (distance, moved)
            }
        }
        if bestMoved > 0 { return best }

        // Nothing moved, but something changed where it is: a spinner, a blinking caret, an image that finished loading.
        if stayed >= 8 && stayed >= 3 * most || unchanged >= changed { return 0 }

        // No landmarks, for example a table of identical rows. Try every distance and prefer the usual one.
        for d in (1 - height)..<height where d != 0 {
            let moved = countMoved(a, b, d).moved
            if moved > bestMoved || moved == bestMoved && moved > 0 && abs(d - lastShift) < abs(best - lastShift) { (best, bestMoved) = (d, moved) }
        }
        if bestMoved >= 6 && Double(bestMoved) >= Double(countMoved(a, b, best).checked) * 0.35 { return best }

        if let rough = findRoughShift(a, b) { return rough }
        return expected != 0 && isOverlapEmpty(a, b, expected) ? expected : nil
    }

    private func isOverlapEmpty(_ a: Frame, _ b: Frame, _ shift: Int) -> Bool {
        let from = max(top, top - shift), end = min(bottom, bottom - shift)
        guard from < end else { return false }
        for y in from..<end {
            for s in 0..<strips {
                let now = y * strips + s, before = now + shift * strips
                if !b.flat[now] && a.hash[now] != b.hash[now] || !a.flat[before] && a.hash[before] != b.hash[before] { return false }
            }
        }
        return true
    }

    /// Votes per distance, where index 0 is a full frame up, and how many landmarks didn't move at all.
    private func countLandmarks(_ a: Frame, _ b: Frame) -> (votes: [Int], stayed: Int) {
        let nowhere = -1, repeated = -2
        var votes = Array(repeating: 0, count: height * 2 + 1)
        var stayed = 0
        var seen: [UInt64: (inA: Int, inB: Int)] = [:]
        seen.reserveCapacity(height)
        for s in 0..<strips {
            seen.removeAll(keepingCapacity: true)
            for y in 0..<height {
                let i = y * strips + s
                if !a.flat[i] { seen[a.hash[i]] = (seen[a.hash[i]] == nil ? y : repeated, nowhere) }
            }
            for y in 0..<height {
                let i = y * strips + s
                if !b.flat[i], let at = seen[b.hash[i]] { seen[b.hash[i]] = (at.inA, at.inB == nowhere ? y : repeated) }
            }
            for (inA, inB) in seen.values where inA >= 0 && inB >= 0 {
                if inA != inB { votes[inA - inB + height] += 1 } else if !stuck[inA * strips + s] { stayed += 1 }
            }
        }
        return (votes, stayed)
    }

    /// Of the cells that changed in place, how many are explained by the page moving this far.
    private func countMoved(_ a: Frame, _ b: Frame, _ shift: Int) -> (moved: Int, checked: Int) {
        let from = max(top, top - shift), end = min(bottom, bottom - shift)
        guard from < end else { return (0, 0) }
        var moved = 0, total = 0
        for i in (from * strips)..<(end * strips) where !b.flat[i] && a.hash[i] != b.hash[i] {
            total += 1
            if a.hash[i + shift * strips] == b.hash[i] { moved += 1 }
        }
        return (moved, total)
    }

    /// True when more of the page stayed where it was than moved, so only a part of it moved, like a news ticker.
    /// Needs to know what's stuck to the window, so it can't tell until the page has moved once.
    private func isContradicted(_ a: Frame, _ b: Frame, _ shift: Int, _ moved: Int) -> Bool {
        guard hasMoved else { return false }
        let from = max(0, -shift), end = min(height, height - shift)
        guard from < end else { return false }
        var stayed = 0
        for i in (from * strips)..<(end * strips) where !b.flat[i] && !stuck[i] && a.hash[i] == b.hash[i] && a.hash[i + shift * strips] != b.hash[i] { stayed += 1 }
        return stayed > moved
    }

    /// Cells that look the same in both frames although the page moved under them.
    private func findStuck(_ a: Frame, _ b: Frame, _ shift: Int) -> [Bool] {
        let move = shift * strips, count = a.hash.count
        return (0..<count).map { i in
            !b.flat[i] && a.hash[i] == b.hash[i] && (i + move < 0 || i + move >= count || a.hash[i + move] != b.hash[i])
        }
    }

    /// For apps that redraw text slightly differently at every position: compare brightness instead of exact pixels.
    private func findRoughShift(_ a: Frame, _ b: Frame) -> Int? {
        var bestError = Double.greatestFiniteMagnitude, sum = 0.0
        var best = 0, tried = 0
        let reach = height - max(24, height / 6)
        guard reach > 0 else { return nil }
        for d in -reach...reach {
            var error = 0.0
            var count = 0
            let from = max(0, -d), end = min(height, height - d)
            guard from < end else { continue }
            for i in (from * strips)..<(end * strips) where !(b.flat[i] && a.flat[i + d * strips]) && a.hash[i] != b.hash[i] {
                error += Double(min(40, abs(a.light[i + d * strips] - b.light[i])))
                count += 1
            }
            guard count >= 40 else { continue }
            error /= Double(count)
            sum += error
            tried += 1
            if error < bestError { (bestError, best) = (error, d) }
        }
        return tried > 0 && bestError < 3 && bestError * 3 < sum / Double(tried) ? best : nil
    }

    /// Finds the sticky header and footer: the rows at the top and bottom that didn't change although the page moved.
    private func findEdges(_ a: Frame, _ b: Frame, _ shift: Int) {
        // Only strips where the page visibly moves count. The others are sidebars or empty.
        var moving = Array(repeating: false, count: strips)
        let from = max(0, -shift), end = min(height, height - shift)
        if from < end {
            for i in (from * strips)..<(end * strips) where !b.flat[i] && a.hash[i] != b.hash[i] && a.hash[i + shift * strips] == b.hash[i] { moving[i % strips] = true }
        }
        // One changed cell in a row is allowed, for things like a progress bar in the header.
        func same(_ y: Int) -> Bool {
            var different = 0
            for s in 0..<strips where moving[s] && a.hash[y * strips + s] != b.hash[y * strips + s] { different += 1 }
            return different <= 1
        }
        func hasContent(_ y: Int) -> Bool {
            (0..<strips).contains { !b.flat[y * strips + $0] && a.hash[y * strips + $0] == b.hash[y * strips + $0] }
        }
        // An empty margin is the same in both frames too, so it only counts with something in it.
        var above = 0, below = height
        while above < height / 2 && same(above) { above += 1 }
        while below > height / 2 && same(below - 1) { below -= 1 }
        top = (0..<above).contains(where: hasContent) ? above : 0
        bottom = (below..<height).contains(where: hasContent) ? below : height
    }

    /// A picture with a fingerprint of every cell.
    private struct Frame {
        let picture: PixelBuffer
        let hash: [UInt64]
        /// The cell is one solid color, so it says nothing about movement.
        let flat: [Bool]
        /// Average brightness, 0 to 255.
        let light: [Float]

        init(_ picture: PixelBuffer, strips: Int, usableWidth: Int) {
            let cells = picture.height * strips
            var hash = [UInt64](repeating: 0, count: cells)
            var flat = [Bool](repeating: false, count: cells)
            var light = [Float](repeating: 0, count: cells)
            let edges = (0...strips).map { usableWidth * $0 / strips }
            hash.withUnsafeMutableBufferPointer { hashes in
                flat.withUnsafeMutableBufferPointer { flats in
                    light.withUnsafeMutableBufferPointer { lights in
                        // Every row writes only its own cells, so they can all run at the same time.
                        let (hash, flat, light) = (hashes, flats, lights)
                        DispatchQueue.concurrentPerform(iterations: picture.height) { y in
                            let row = picture.pixels.baseAddress! + y * picture.width
                            for s in 0..<strips {
                                let first = row[edges[s]] & 0xFFFFFF
                                var h: UInt64 = 14695981039346656037
                                var sameColor = true
                                var sum = 0
                                for x in edges[s]..<edges[s + 1] {
                                    let p = row[x] & 0xFFFFFF
                                    h = (h ^ UInt64(p)) &* 1099511628211
                                    if p != first { sameColor = false }
                                    sum += Int(p >> 16) + 2 * Int(p >> 8 & 255) + Int(p & 255)
                                }
                                let i = y * strips + s
                                hash[i] = h
                                flat[i] = sameColor
                                light[i] = Float(sum) / 4 / Float(max(1, edges[s + 1] - edges[s]))
                            }
                        }
                    }
                }
            }
            (self.picture, self.hash, self.flat, self.light) = (picture, hash, flat, light)
        }
    }
}
