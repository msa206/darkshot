import Vision

/// Reads the text in a picture with the engine built into macOS. Nothing leaves the computer.
enum TextReader {
    /// A piece of text and where it is, in pixels. One line of a paragraph, or one cell of a table.
    struct Piece: Equatable {
        let text: String
        let left: CGFloat, top: CGFloat, height: CGFloat
        var middle: CGFloat { top + height / 2 }
    }

    /// The text, one line per line in the picture. Table cells are separated by tabs. Empty when there is no text.
    static func read(_ picture: PixelBuffer) async throws -> String {
        try await Task.detached(priority: .userInitiated) {
            var lines: [String] = []
            for slice in slices(picture) { lines += arrange(try recognize(picture.crop(slice))) }
            return lines.joined(separator: "\n")
        }.value
    }

    private static func recognize(_ picture: PixelBuffer) throws -> [Piece] {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.automaticallyDetectsLanguage = true
        request.usesLanguageCorrection = true
        request.minimumTextHeight = 0 // it skips small text by default
        try VNImageRequestHandler(cgImage: picture.cgImage()).perform([request])
        return (request.results ?? []).compactMap { found in
            guard let best = found.topCandidates(1).first else { return nil }
            let box = found.boundingBox // from 0 to 1, counted from the bottom left
            return Piece(text: best.string, left: box.minX * CGFloat(picture.width), top: (1 - box.maxY) * CGFloat(picture.height), height: box.height * CGFloat(picture.height))
        }
    }

    /// Long pictures are read in parts, cut at an empty row so no line of text is split.
    static func slices(_ picture: PixelBuffer, height: Int = 2400) -> [PxRect] {
        var result: [PxRect] = [], top = 0
        while picture.height - top > height * 5 / 4 {
            var cut = top + height
            for y in stride(from: cut, to: top + height / 2, by: -1) {
                let row = picture.row(y), first = row[0] & 0xFFFFFF
                if row.allSatisfy({ $0 & 0xFFFFFF == first }) { cut = y; break }
            }
            result.append(PxRect(x: 0, y: top, width: picture.width, height: cut - top))
            top = cut
        }
        return result + [PxRect(x: 0, y: top, width: picture.width, height: picture.height - top)]
    }

    /// Short pieces that sit side by side are a table, and are put in rows so they paste into a spreadsheet. Two columns
    /// of a newspaper are long lines, and those stay in the engine's order.
    static func arrange(_ pieces: [Piece]) -> [String] {
        var rows: [[Piece]] = []
        for piece in pieces.sorted(by: { $0.middle < $1.middle }) {
            if let row = rows.last, piece.middle - row.map(\.middle).reduce(0, +) / CGFloat(row.count) < min(piece.height, row[0].height) * 0.45 {
                rows[rows.count - 1].append(piece)
            } else {
                rows.append([piece])
            }
        }
        let sideBySide = rows.filter { $0.count > 1 }.joined().count
        let isTable = sideBySide * 2 > pieces.count && pieces.map(\.text.count).sorted()[pieces.count / 2] <= 25
        return isTable ? rows.map { $0.sorted { $0.left < $1.left }.map(\.text).joined(separator: "\t") } : pieces.map(\.text)
    }
}
