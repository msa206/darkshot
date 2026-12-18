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

    /// The frame after `last`, until the page has moved far enough to use it, and how far that is.
    private var held: Frame?
    private var heldShift = 0
    private var isLost = false

    /// The page looks exactly the same at every position. Some apps redraw text slightly differently.
    private var isExact = false

    /// The lowest frame so far. The result ends with its bottom half, also when the page went back up since.
    private var furthest: Frame?

    /// How far down the page the last and the lowest frame are, counted from the first.
    private var position = 0, reach = 0

    /// Cells that stayed put the last time the page moved: headers, sidebars, chat bubbles.
    private var stuck: [Bool]

    /// How often each column, counted from the right edge, moved against the page. That's how a scroll bar gives itself away.
    private var offbeat: [Int]
    private var moves = 0

    /// Between these rows the page is visible. Above is a sticky header, below a sticky footer.
    private var top = 0, bottom: Int

    /// The row of the last frame up to which the result is complete. Can be past the frame after scrolling back up.
    private var done = 0

    /// How tall the result would be now.
    var totalHeight: Int { max(reach, position + heldShift) + height }

    /// How far the page moved the last time it did.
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

    /// - Parameters:
    ///   - expected: how far the page should have moved, if known. Only used when the frames themselves can't tell.
    ///   - settled: false while the page is still moving. Rows are then only taken when waiting longer would lose them.
    ///   - isEnd: the user is done, so there won't be a better frame than this one.
    /// - Returns: what the page did since the previous frame. After lost, going back to a place it has seen picks it up again.
    func add(_ picture: PixelBuffer, expected: Int = 0, settled: Bool = true, isEnd: Bool = false) -> Step {
        let next = Frame(picture, strips: strips, usableWidth: usableWidth)
        guard let old = last else {
            (last, furthest) = (next, next)
            done = height / 2
            take(next, 0, done)
            return .still
        }

        // Compare with the frame just before it. In a table of identical rows, only that tells which way the page went.
        guard let moved = follow(held ?? old, next, expected: expected) else { isLost = true; return .lost }
        // Coming back after losing track: wait for a good overlap, or the bottom of the last frame is used up to where things
        // float over it.
        if isLost && !isEnd && Double(abs(moved)) > Double(height) * 0.5 { return .lost }
        isLost = false
        if moved != 0 { lastShift = moved }
        // Use the one before while it's still in reach, and when it's the lowest point before going back up.
        let turned = moved < 0 && position + heldShift > reach
        if let held, turned || Double(abs(heldShift + moved)) > Double(height) * 0.6 { use(held, heldShift) }

        // The first move is always used, because it shows what doesn't move along.
        var shift = heldShift + moved
        if shift == 0 || !hasMoved || Double(abs(shift)) >= Double(height) * (settled ? 0.1 : 0.3) {
            // Pages can move by half a pixel. Comparing directly keeps that from adding up.
            if held != nil, shift != 0, let last, let direct = findShift(last, next, guess: shift), abs(direct - shift) <= 3 { shift = direct }
            use(next, shift)
        } else {
            (held, heldShift) = (next, shift)
        }
        return moved == 0 ? .still : .moved
    }

    /// Takes the rows that `next` adds to the result, and continues from there.
    private func use(_ next: Frame, _ shift: Int) {
        guard let old = last, let lowest = furthest else { return }
        (last, held, heldShift) = (next, nil, 0)
        if shift != 0 {
            // Everything up to `done` is in the result already. In the new frame that spot is `shift` rows higher.
            // If that puts it behind a sticky header, take the hidden rows from the lowest frame first.
            findEdges(old, next, shift)
            watchScrollBar(old.picture, next.picture, shift)
            let shadow = top > 0 ? Int(12 * scale) : 0 // a sticky header often casts one on the page below it
            let hidden = top + shadow - (done - shift)
            if hidden > 0 {
                let above = reach - position, upTo = min(done - above + hidden, height)
                take(lowest, done - above, upTo)
                done = max(done, upTo + above)
            }
            done -= shift
            position += shift
            stuck = findStuck(old, next, shift)
            hasMoved = true
            if done < height / 2 {
                take(next, max(0, done), height / 2)
                done = height / 2
            }
        }
        // With a shift of 0 it's the same place, but maybe an image finished loading.
        if position >= reach { (furthest, reach) = (next, position) }
    }

    /// Adds the rest of the lowest frame and returns the whole picture, without the scroll bar if there was one.
    func finish() -> PixelBuffer {
        if let held { use(held, heldShift) }
        let above = reach - position
        if let furthest { take(furthest, done - above, height) }
        done = height + above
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

    /// How far the page moved since the previous frame, or nil when that's not certain. After a jump, and to find the way
    /// back, rows have to match from side to side: in a long page there's always another place that looks a bit like this one.
    private func follow(_ a: Frame, _ b: Frame, expected: Int) -> Int? {
        if let sure = findSameRows(a, b) {
            if sure != 0 { isExact = true }
            return sure
        }
        if isLost { return isExact ? nil : findSimilarRows(a, b) }

        guard let shift = findShift(a, b, guess: expected != 0 ? expected : lastShift) else { return nil }
        if expected == 0 && Double(abs(shift)) > Double(height) * 0.35 { return nil }
        // An image that loads changes one part of the page. With something different in nearly every row, it's another place.
        let rows = countRows(a, b, shift)
        return (shift == 0 ? hasMoved : isExact) && rows.run < min(24, rows.total / 4) ? nil : shift
    }

    /// The distance where the most rows match, as long as most of the rows in both frames do.
    private func findSameRows(_ a: Frame, _ b: Frame) -> Int? {
        let votes = countLandmarks(a, b).votes
        let popular = votes.indices.filter { votes[$0] > 0 }.sorted { votes[$0] > votes[$1] }.prefix(8)
        var best = 0, most = 0
        for d in [0] + popular.map({ $0 - height }) {
            let rows = countRows(a, b, d)
            let enough = isLost || Double(abs(d)) > Double(height) * 0.35 ? 24 : 8
            if rows.same >= enough && Double(rows.same) >= Double(rows.total) * 0.6 && rows.same > most { (best, most) = (d, rows.same) }
        }
        return most > 0 ? best : nil
    }

    /// The same for apps that redraw text slightly differently at every position. Only when no other place fits too.
    private func findSimilarRows(_ a: Frame, _ b: Frame) -> Int? {
        var best = 0, most = 0, lowest = height, highest = -height
        for d in (1 - height)..<height {
            let rows = countRows(a, b, d, tolerance: 6)
            if rows.same < 24 || Double(rows.same) < Double(rows.total) * 0.6 { continue }
            (lowest, highest) = (min(lowest, d), max(highest, d))
            if rows.same > most { (best, most) = (d, rows.same) }
        }
        return most > 0 && highest - best <= 3 && best - lowest <= 3 ? best : nil
    }

    /// Of the rows with something in them, how many look the same from side to side when the page moved this far, and how
    /// many of those follow each other. Leaves out what doesn't scroll along.
    /// - Parameter tolerance: the difference in brightness that still counts as the same.
    private func countRows(_ a: Frame, _ b: Frame, _ shift: Int, tolerance: Float = 0) -> (same: Int, total: Int, run: Int) {
        // Until the page has moved once, anything that's the same in both frames may be a sticky header.
        func isFixed(_ i: Int) -> Bool { hasMoved ? stuck[i] : a.hash[i] == b.hash[i] }

        var same = 0, total = 0, run = 0, longest = 0
        let from = max(top, top - shift), end = min(bottom, bottom - shift)
        guard from < end else { return (0, 0, 0) }
        for y in from..<end {
            var hasContent = false, isSame = true
            for s in 0..<strips {
                let now = y * strips + s, before = now + shift * strips
                let matches = a.hash[before] == b.hash[now]
                if matches && a.flat[before] && b.flat[now] { continue }
                if isFixed(now) || isFixed(before) { continue }
                hasContent = true
                isSame = matches || abs(a.light[before] - b.light[now]) < tolerance
                if !isSame { break }
            }
            if !hasContent { continue }
            total += 1
            run = isSame ? run + 1 : 0
            longest = max(longest, run)
            if isSame { same += 1 }
        }
        return (same, total, longest)
    }

    /// How many rows the page moved up from `a` to `b`, or nil when they don't seem related.
    private func findShift(_ a: Frame, _ b: Frame, guess: Int) -> Int? {
        var changed = 0, unchanged = 0, between = 0, unchangedBetween = 0, firstRow = 0, lastRow = 0
        for i in a.hash.indices where !(a.flat[i] && b.flat[i]) {
            if a.hash[i] != b.hash[i] {
                if changed == 0 { firstRow = i / strips } else { unchangedBetween += between }
                changed += 1
                (lastRow, between) = (i / strips, 0)
            } else if !stuck[i] {
                unchanged += 1
                if changed > 0 { between += 1 }
            }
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
        // Until the page has moved once, a sticky header looks like that too. But then nearly everything below it changed.
        let jumped = !hasMoved && Double(lastRow - firstRow) > Double(height) * 0.6 && unchangedBetween < changed
        if !jumped && (stayed >= 8 && stayed >= 3 * most || unchanged >= changed) { return 0 }

        // No landmarks, for example a table of identical rows. Try every distance. Several can fit about as well. Then the one
        // closest to how fast the page goes wins, or at the start the shortest way down, because that's where people scroll.
        var fits = Array(repeating: 0, count: height * 2 + 1)
        for d in (1 - height)..<height where d != 0 { fits[d + height] = countMoved(a, b, d).moved }
        let enough = max(1, (fits.max() ?? 0) * 9 / 10)
        func off(_ d: Int) -> Int { guess != 0 ? abs(d - guess) : d > 0 ? d : height - d }
        for d in (1 - height)..<height where fits[d + height] >= enough {
            if bestMoved == 0 || off(d) < off(best) { (best, bestMoved) = (d, fits[d + height]) }
        }
        if bestMoved >= 6 && Double(bestMoved) >= Double(countMoved(a, b, best).checked) * 0.35 { return best }

        if let rough = findRoughShift(a, b, guess: guess) { return rough }
        return guess != 0 && isOverlapEmpty(a, b, guess) ? guess : nil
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
    private func findRoughShift(_ a: Frame, _ b: Frame, guess: Int) -> Int? {
        var bestError = Double.greatestFiniteMagnitude, sum = 0.0
        var best = 0, tried = 0
        let reach = height - max(24, height / 6)
        guard reach > 0 else { return nil }
        var errors = Array(repeating: Double.greatestFiniteMagnitude, count: reach * 2 + 1)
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
            errors[d + reach] = error
            if error < bestError { (bestError, best) = (error, d) }
        }
        guard tried > 0, bestError * 3 < sum / Double(tried) else { return nil }
        if bestError < 3 { return best }

        // Some apps round the position of every line of text by itself, so no distance fits all of them. Then it has to be
        // clearly better than any other, and about what was expected.
        var nextBest = Double.greatestFiniteMagnitude
        for d in -reach...reach where abs(d - best) > 3 { nextBest = min(nextBest, errors[d + reach]) }
        return bestError < 8 && bestError * 1.4 < nextBest && abs(best - guess) < height / 4 ? best : nil
    }

    /// Finds the sticky header and footer: the rows at the top and bottom that didn't change although the page moved.
    private func findEdges(_ a: Frame, _ b: Frame, _ shift: Int) {
        // Only strips where the page visibly moves count. The others are sidebars or empty.
        var moving = Array(repeating: false, count: strips)
        let from = max(0, -shift), end = min(height, height - shift)
        if from < end {
            for i in (from * strips)..<(end * strips) where !b.flat[i] && a.hash[i] != b.hash[i] && a.hash[i + shift * strips] == b.hash[i] { moving[i % strips] = true }
        }
        if hasMoved && !moving.contains(true) { return } // nothing to tell them by, so they're where they were

        let move = shift * strips, count = a.hash.count
        // Content that moved along isn't part of an edge, however little of it there is in a row.
        func moved(_ y: Int) -> Bool {
            for i in (y * strips)..<((y + 1) * strips) where a.hash[i] != b.hash[i] {
                let from = i + move, to = i - move
                if from >= 0 && from < count {
                    if !b.flat[i] && a.hash[from] == b.hash[i] { return true }
                } else if to >= 0 && to < count && !a.flat[i] && b.hash[to] == a.hash[i] {
                    return true
                }
            }
            return false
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
        while above < height / 2 && same(above) && !moved(above) { above += 1 }
        while below > height / 2 && same(below - 1) && !moved(below - 1) { below -= 1 }

        // Identical rows that moved by a whole number of rows look like they didn't. They're not part of an edge.
        func stayed(_ y: Int) -> Bool {
            for i in (y * strips)..<((y + 1) * strips) where a.hash[i] == b.hash[i] {
                let from = i + move, to = i - move
                if from >= 0 && from < count {
                    if a.hash[from] != b.hash[i] { return true }
                } else if to >= 0 && to < count && b.hash[to] != a.hash[i] {
                    return true
                }
            }
            return false
        }
        var lastAbove = above, firstBelow = below
        while lastAbove > 0 && !stayed(lastAbove - 1) { lastAbove -= 1 }
        while firstBelow < height && !stayed(firstBelow) { firstBelow += 1 }
        if (lastAbove..<above).contains(where: hasContent) { above = lastAbove }
        if (below..<firstBelow).contains(where: hasContent) { below = firstBelow }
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
