import AppKit
import XCTest
@testable import DarkshotKit

/// A pretend browser window: a tall page with things that stay put while it scrolls.
@MainActor
private struct FakePage {
    static let width = 1000, view = 800

    let page: PixelBuffer
    var header = 0, footer = 0, sidebar = 0
    var bubble = false, scrollBar = false, hover = false, spinner = false, shadow = false

    var maxScroll: Int { page.height - Self.view }

    private static let chrome: PixelBuffer = {
        let p = PixelBuffer(width: width, height: 400, fill: 0xFFFFFF)
        p.draw { c in
            c.setFillColor(RGB(0x14213D).cgColor)
            c.fill(CGRect(x: 0, y: 0, width: width, height: 100))
            text("Print Nexus        Home    Models    Orders    Account", 17, .white).draw(at: CGPoint(x: 24, y: 18))
            c.setFillColor(RGB(0xF3F4F6).cgColor)
            c.fill(CGRect(x: 0, y: 100, width: width, height: 100))
            c.setFillColor(RGB(0xC0C0C0).cgColor)
            c.fill(CGRect(x: 0, y: 100, width: width, height: 1))
            text("We use cookies to make this page work.      Accept      Decline", 14, .black).draw(at: CGPoint(x: 24, y: 118))
            c.setFillColor(RGB(0x2E8B57).cgColor)
            c.fillEllipse(in: CGRect(x: 10, y: 230, width: 60, height: 60))
            text("?", 30, .white).draw(at: CGPoint(x: 32, y: 241))
        }
        return p
    }()

    private static let sidebarPicture: PixelBuffer = {
        let p = PixelBuffer(width: 220, height: view, fill: 0xDCDCDC)
        p.draw { _ in for i in 0..<20 { text("Section \(i + 1)", 14, .darkGray).draw(at: CGPoint(x: 20, y: 80 + i * 34)) } }
        return p
    }()

    static func text(_ s: String, _ size: CGFloat, _ color: NSColor, bold: Bool = false) -> NSAttributedString {
        NSAttributedString(string: s, attributes: [.font: NSFont.systemFont(ofSize: size, weight: bold ? .semibold : .regular), .foregroundColor: color])
    }

    func frame(_ scroll: Int, tick: Int = 0) -> PixelBuffer {
        let f = page.crop(PxRect(x: 0, y: scroll, width: Self.width, height: Self.view))
        if hover { // the row under the mouse is highlighted
            for y in (Self.view * 62 / 100 - 18)..<(Self.view * 62 / 100 + 18) { for x in 0..<Self.width where f[x, y] == 0xFFFFFF { f.row(y)[x] = 0xE8F0FE } }
        }
        func paste(_ from: PixelBuffer, _ part: PxRect, _ x: Int, _ y: Int) {
            for row in 0..<part.height { for column in 0..<part.width { f.row(y + row)[x + column] = from[part.x + column, part.y + row] } }
        }
        if sidebar > 0 { paste(Self.sidebarPicture, PxRect(x: 0, y: 0, width: sidebar, height: Self.view), 0, 0) }
        if bubble { paste(Self.chrome, PxRect(x: 10, y: 230, width: 60, height: 60), Self.width - 110, Self.view - 90 - footer) }
        if header > 0 { paste(Self.chrome, PxRect(x: 0, y: 0, width: Self.width, height: header), 0, 0) }
        if shadow { // the header darkens a few rows of the page below it
            for y in header..<(header + 8) {
                for x in 0..<Self.width {
                    let p = f[x, y], k = UInt32(200 + (y - header) * 6)
                    f.row(y)[x] = (p >> 16) * k / 255 << 16 | (p >> 8 & 255) * k / 255 << 8 | (p & 255) * k / 255
                }
            }
        }
        if footer > 0 { paste(Self.chrome, PxRect(x: 0, y: 100, width: Self.width, height: footer), 0, Self.view - footer) }
        if spinner { for y in 300..<340 { for x in 900..<940 { f.row(y)[x] = tick % 2 == 0 ? 0x112233 : 0x445566 } } }
        if scrollBar {
            let thumb = Self.view * Self.view / page.height, at = (Self.view - thumb) * scroll / max(1, maxScroll)
            for y in 0..<Self.view { for x in (Self.width - 15)..<Self.width { f.row(y)[x] = y >= at && y < at + thumb ? 0x888888 : 0xF0F0F0 } }
        }
        return f
    }

    private static let words = "the quick brown fox jumps over a lazy dog while seventeen printers hum in the workshop and someone measures keychains twice before cutting filament because good tools make small jobs feel calm and nobody likes a warped first layer on Monday".split(separator: " ")

    /// - Parameter dense: only text. A gap taller than the captured area would leave nothing to compare.
    static func article(_ height: Int, seed: UInt64 = 3, dark: Bool = false, nudge: CGFloat = 0, dense: Bool = false) -> PixelBuffer {
        var random = SplitMix(state: seed)
        func sentence(_ n: Int) -> String { (0..<n).map { _ in String(words.randomElement(using: &random)!) }.joined(separator: " ").capitalized(with: nil) + "." }
        let ink: NSColor = dark ? .lightGray : .black, p = PixelBuffer(width: width, height: height, fill: dark ? 0x181A1F : 0xFFFFFF)
        p.draw { c in
            var y = 90 + nudge
            while y < CGFloat(height - 60) {
                switch dense ? 9 : Int.random(in: 0..<10, using: &random) {
                case 0:
                    text(sentence(5), 26, ink, bold: true).draw(at: CGPoint(x: 240, y: y))
                    y += 56
                case 1: // a photo
                    let colors = [RGB(UInt32.random(in: 0...0xFFFFFF, using: &random)).cgColor, RGB(UInt32.random(in: 0...0xFFFFFF, using: &random)).cgColor] as CFArray
                    c.saveGState()
                    c.clip(to: CGRect(x: 240, y: y, width: 620, height: 260))
                    c.drawLinearGradient(CGGradient(colorsSpace: PixelBuffer.colorSpace, colors: colors, locations: nil)!, start: CGPoint(x: 240, y: y), end: CGPoint(x: 860, y: y + 260), options: [])
                    c.restoreGState()
                    y += 290
                case 2: y += CGFloat(Int.random(in: 60..<200, using: &random)) // empty space
                default:
                    text(sentence(12), 15, ink).draw(at: CGPoint(x: 240, y: y))
                    y += 24
                }
            }
        }
        return p
    }

    static func table(_ height: Int, numbered: Bool) -> PixelBuffer {
        let p = PixelBuffer(width: width, height: height, fill: 0xFFFFFF)
        p.draw { c in
            for i in 0..<((height - 100) / 40) {
                let y = 80 + i * 40
                c.setFillColor(RGB(0xD3D3D3).cgColor)
                c.fill(CGRect(x: 240, y: y, width: 660, height: 1))
                text(numbered ? "Order \(1000 + i)" : "Order", 14, .black).draw(at: CGPoint(x: 250, y: y + 10))
                text("Shipped      PLA, black      1 pc", 14, .black).draw(at: CGPoint(x: 420, y: y + 10))
            }
        }
        return p
    }

    func steps(_ step: Int) -> [Int] { Array(stride(from: 0, to: maxScroll, by: step)) + [maxScroll] }
}

@MainActor
final class StitcherTests: XCTestCase {
    private func stitch(_ page: FakePage, _ scrolls: [Int], repeated: Int = 0, file: StaticString = #filePath, line: UInt = #line) -> PixelBuffer {
        let stitcher = Stitcher(width: FakePage.width, height: FakePage.view, scale: 1)
        var tick = 0, last: Int?
        for scroll in scrolls {
            let moved = last.map { scroll - $0 } ?? 0
            let step = stitcher.add(page.frame(scroll, tick: tick), expected: moved)
            tick += 1
            if last != nil {
                XCTAssertEqual(step, moved == 0 ? .still : .moved, "to \(scroll)", file: file, line: line)
                if moved != 0 { XCTAssertEqual(stitcher.lastShift, moved, "to \(scroll)", file: file, line: line) }
            }
            for _ in 0..<repeated {
                XCTAssertEqual(stitcher.add(page.frame(scroll, tick: tick)), .still, file: file, line: line)
                tick += 1
            }
            last = scroll
        }
        return stitcher.finish()
    }

    /// The result must be the page itself, with the header once at the top and the footer once at the bottom.
    private func assertIsWholePage(_ page: FakePage, _ result: PixelBuffer, _ name: String, file: StaticString = #filePath, line: UInt = #line) {
        XCTAssertEqual(result.height, page.page.height, name, file: file, line: line)
        XCTAssertEqual(result.width, FakePage.width - (page.scrollBar ? 15 : 0), "\(name): the scroll bar is cut off and nothing else is", file: file, line: line)
        guard result.height == page.page.height else { return }
        let first = page.frame(0), last = page.frame(page.maxScroll)
        var bad = 0, firstBad = -1
        for y in 0..<result.height {
            // What's floating in the first and last frame belongs in the picture. Everything between is pure page.
            let (want, row) = y < FakePage.view / 2 ? (first, y) : y >= page.maxScroll + FakePage.view / 2 ? (last, y - page.maxScroll) : (page.page, y)
            if (page.sidebar..<result.width).contains(where: { want[$0, row] != result[$0, y] }) {
                bad += 1
                if firstBad < 0 { firstBad = y }
            }
        }
        XCTAssertEqual(bad, 0, "\(name): wrong rows, starting at \(firstBad)", file: file, line: line)
    }

    func testPlainPage() {
        let page = FakePage(page: FakePage.article(5000))
        for step in [100, 280, 555] { assertIsWholePage(page, stitch(page, page.steps(step)), "step \(step)") }
    }

    func testEverythingAtOnce() {
        for seed in UInt64(10)..<18 {
            let page = FakePage(page: FakePage.article(6000, seed: seed, dark: seed % 2 == 0), header: 64, footer: 54, sidebar: seed % 3 == 0 ? 220 : 0, bubble: true, scrollBar: true)
            assertIsWholePage(page, stitch(page, page.steps(270)), "seed \(seed)")
        }
    }

    func testUnevenStepsAndScrollingBackUp() {
        for seed in UInt64(1)...8 {
            var random = SplitMix(state: seed)
            let page = FakePage(page: FakePage.article(5000, seed: seed), header: 60, scrollBar: true)
            var scrolls = [0]
            while scrolls.last! < page.maxScroll { scrolls.append(max(0, min(page.maxScroll, scrolls.last! + Int.random(in: -200...400, using: &random)))) }
            assertIsWholePage(page, stitch(page, scrolls), "seed \(seed)")
        }
    }

    func testHighlightedRowUnderTheMouseStaysOut() {
        let calm = FakePage(page: FakePage.article(5000, seed: 8))
        var hovering = calm
        hovering.hover = true
        let stitcher = Stitcher(width: FakePage.width, height: FakePage.view, scale: 1)
        _ = stitcher.add(calm.frame(0)) // the real capture takes the first and last frame with the mouse elsewhere
        for scroll in calm.steps(280).dropFirst() { _ = stitcher.add(hovering.frame(scroll)) }
        XCTAssertEqual(stitcher.add(calm.frame(calm.maxScroll)), .still)
        assertIsWholePage(calm, stitcher.finish(), "hover")
    }

    func testHeaderWithAShadow() {
        for seed in UInt64(40)..<44 {
            let page = FakePage(page: FakePage.article(5000, seed: seed), header: 100, shadow: true)
            for step in [200, 330, 380] { assertIsWholePage(page, stitch(page, page.steps(step)), "seed \(seed), step \(step)") }
        }
    }

    func testScrollBarIsCutOffWhereverTheCaptureStarts() {
        let page = FakePage(page: FakePage.article(6000, seed: 31), header: 64, footer: 54, scrollBar: true)
        for start in [0, 1500, 3000, 4200] {
            XCTAssertEqual(stitch(page, page.steps(270).filter { $0 >= start }).width, FakePage.width - 15, "starting at \(start)")
        }
    }

    func testTables() {
        let page = FakePage(page: FakePage.table(4000, numbered: true), header: 64, scrollBar: true)
        assertIsWholePage(page, stitch(page, page.steps(250)), "table")
    }

    func testSpinnerIsNotScrolling() {
        _ = stitch(FakePage(page: FakePage.article(3000, seed: 5), spinner: true), [0, 280, 560], repeated: 3)
    }

    func testDifferentPageIsNotGluedOn() {
        let stitcher = Stitcher(width: FakePage.width, height: FakePage.view, scale: 1)
        _ = stitcher.add(FakePage(page: FakePage.article(2000, seed: 20)).frame(0))
        XCTAssertEqual(stitcher.add(FakePage(page: FakePage.article(2000, seed: 21)).frame(700)), .lost)
    }

    func testTextDrawnSlightlyDifferentlyAtEveryPosition() {
        let exact = FakePage(page: FakePage.article(3000, seed: 9)), soft = FakePage(page: FakePage.article(3000, seed: 9, nudge: 0.4))
        let stitcher = Stitcher(width: FakePage.width, height: FakePage.view, scale: 1)
        _ = stitcher.add(exact.frame(0))
        for i in 1...6 {
            XCTAssertEqual(stitcher.add((i % 2 == 0 ? exact : soft).frame(i * 260)), .moved, "step \(i)")
            XCTAssertEqual(Double(stitcher.lastShift), 260, accuracy: 1, "step \(i)")
        }
    }

    func testNarrowAndShortAreas() {
        let article = FakePage.article(2000, seed: 14, dense: true)
        for (w, h, step) in [(90, 300, 100), (400, 130, 33), (760, 160, 33), (60, 500, 170)] {
            let stitcher = Stitcher(width: w, height: h, scale: 1), end = article.height - h
            for at in Array(stride(from: 0, to: end, by: step)) + [end] { _ = stitcher.add(article.crop(PxRect(x: 240, y: at, width: w, height: h))) }
            let result = stitcher.finish(), want = article.crop(PxRect(x: 240, y: 0, width: w, height: article.height))
            XCTAssertEqual(result.height, want.height, "\(w)x\(h)")
            XCTAssertTrue(result.pixels.elementsEqual(want.pixels), "\(w)x\(h)")
        }
    }
}
