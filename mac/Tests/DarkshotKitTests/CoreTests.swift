import AppKit
import XCTest
@testable import DarkshotKit

final class GeometryTests: XCTestCase {
    private let screen = PxRect(x: 0, y: 0, width: 1000, height: 800)

    func testSpanningIncludesBothPixels() {
        XCTAssertEqual(PxRect.spanning(PxPoint(x: 20, y: 25), PxPoint(x: 10, y: 20)), PxRect(x: 10, y: 20, width: 11, height: 6))
    }

    func testMovingAndFlipping() {
        let area = PxRect(x: 100, y: 100, width: 50, height: 50)
        XCTAssertEqual(Selection.adjust(area, .inside, dx: -500, dy: 5000, limits: screen), PxRect(x: 0, y: 750, width: 50, height: 50))
        XCTAssertEqual(Selection.adjust(area, .left, dx: 100, dy: 0, limits: screen), PxRect(x: 150, y: 100, width: 50, height: 50))
        XCTAssertEqual(Selection.adjust(area, [.right, .bottom], dx: -90, dy: -80, limits: screen), PxRect(x: 60, y: 70, width: 40, height: 30))
    }

    func testResizingNeverLeavesAnEmptySelection() {
        var random = SplitMix(state: 1)
        for _ in 0..<20_000 {
            let start = PxRect(x: .random(in: 0..<900, using: &random), y: .random(in: 0..<700, using: &random), width: .random(in: 1..<100, using: &random), height: .random(in: 1..<100, using: &random))
            let result = Selection.adjust(start, Grip(rawValue: .random(in: 1...16, using: &random)), dx: .random(in: -1500...1500, using: &random), dy: .random(in: -1500...1500, using: &random), limits: screen)
            XCTAssertFalse(result.isEmpty)
            XCTAssertEqual(result, result.intersection(screen))
        }
    }

    func testGrips() {
        let area = PxRect(x: 100, y: 100, width: 200, height: 100)
        XCTAssertEqual(Selection.hitTest(area, CGPoint(x: 97, y: 102), reach: 7), [.left, .top])
        XCTAssertEqual(Selection.hitTest(area, CGPoint(x: 303, y: 150), reach: 7), .right)
        XCTAssertEqual(Selection.hitTest(area, CGPoint(x: 200, y: 150), reach: 7), .inside)
        XCTAssertEqual(Selection.hitTest(area, CGPoint(x: 310, y: 150), reach: 7), [])
        XCTAssertEqual(Selection.hitTest(PxRect(x: 100, y: 100, width: 8, height: 8), CGPoint(x: 104, y: 104), reach: 7), .inside)
    }

    func testToolbarsStayOnScreenAndApart() {
        var random = SplitMix(state: 2)
        let tools = CGSize(width: 42, height: 420), actions = CGSize(width: 290, height: 42)
        for i in 0..<20_000 {
            let screen = CGRect(x: 0, y: 0, width: .random(in: 1024...3000, using: &random), height: .random(in: 700...1700, using: &random))
            let a = CGPoint(x: .random(in: 0...screen.maxX, using: &random), y: .random(in: 0...screen.maxY, using: &random)), b = CGPoint(x: .random(in: 0...screen.maxX, using: &random), y: .random(in: 0...screen.maxY, using: &random))
            let area = i % 50 == 0 ? screen : CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y))
            let placed = StripPlacement.place(area: area, screen: screen, tools: tools, actions: actions, gap: 10)
            let room = screen.insetBy(dx: -1, dy: -1)
            XCTAssertTrue(room.contains(placed.tools) && room.contains(placed.actions), "off screen: \(screen) \(area)")
            XCTAssertFalse(placed.tools.intersects(placed.actions), "overlap: \(screen) \(area)")
        }
    }

    func testRuler() {
        let picture = PixelBuffer(width: 200, height: 100, fill: 0xFFFFFF)
        for y in 30..<70 { for x in 50..<150 { picture.row(y)[x] = 0x2F6FEB } }
        picture.row(50)[120] = 0x3070EC // noise that should be ignored
        XCTAssertEqual(EdgeFinder.measure(picture, at: PxPoint(x: 80, y: 50), tolerance: 24), PxRect(x: 50, y: 30, width: 100, height: 40))
        XCTAssertEqual(EdgeFinder.measure(picture, at: PxPoint(x: 80, y: 50), tolerance: 0), PxRect(x: 50, y: 30, width: 70, height: 40))
        XCTAssertEqual(EdgeFinder.describe(PxRect(x: 0, y: 0, width: 300, height: 121), scale: 1), "300 × 121 px")
        XCTAssertEqual(EdgeFinder.describe(PxRect(x: 0, y: 0, width: 300, height: 121), scale: 2), "300 × 121 px   (150 × 60.5 at 200%)")
    }
}

@MainActor
final class SmallThingsTests: XCTestCase {
    func testHexColors() {
        XCTAssertEqual(RGB(hex: " #1a2B3c ")?.hex, "#1A2B3C")
        XCTAssertEqual(RGB(hex: "abc")?.hex, "#AABBCC")
        for bad in ["", "#12", "#12345", "red", "#GGGGGG", "+12345"] { XCTAssertNil(RGB(hex: bad), bad) }
    }

    func testEverySymbolExists() {
        for name in Tool.allCases.map(\.symbol) + ["arrow.uturn.backward", "arrow.uturn.forward", "chevron.down.2", "text.viewfinder", "link", "square.and.arrow.down", "doc.on.doc", "xmark", "stop.fill", "cursorarrow", "video", "trash", "return", "stop.circle", "camera.viewfinder", "eyedropper", "ruler", "folder", "gearshape", "power"] {
            XCTAssertNotNil(NSImage(systemSymbolName: name, accessibilityDescription: nil), name)
        }
    }

    func testHotkeys() throws {
        let key = Hotkey(keyCode: 6, [.control, .shift, .capsLock], "Z")
        XCTAssertEqual(key.display, "⌃⇧Z")
        XCTAssertEqual(try JSONDecoder().decode(Hotkey.self, from: JSONEncoder().encode(key)), key)
        XCTAssertTrue(key.isAllowed)
        XCTAssertTrue(Hotkey(keyCode: 96, [], "F5").isAllowed)
        XCTAssertFalse(Hotkey(keyCode: 3, [.shift], "F").isAllowed)
        XCTAssertFalse(Hotkey(keyCode: 6, [.option], "Z").isAllowed)
    }

    func testScreenHotkeysCountScreensFromTheLeft() {
        let first = Hotkey(keyCode: 18, [.control, .option], "1")
        XCTAssertEqual(first.numbered(3).map(\.display), ["⌃⌥1", "⌃⌥2", "⌃⌥3"])
        XCTAssertEqual(first.numbered(3).map(\.keyCode), [18, 19, 20])
        XCTAssertEqual(first.numbered(12).count, 9, "there's no key for 10")
        XCTAssertEqual([1, 2, 3].map(first.numberedDisplay), ["⌃⌥1", "⌃⌥1 or 2", "⌃⌥1 to 3"])
        XCTAssertTrue(Hotkey(keyCode: 89, [.control], "7").isNumber, "on the keypad")
        XCTAssertFalse(Hotkey(keyCode: 6, [.control], "Z").isNumber)

        let frames = [0.0, 1920, -1920].map { CGRect(x: $0, y: 0, width: 1920, height: 1080) } + [CGRect(x: 0, y: 1080, width: 1920, height: 1080)]
        XCTAssertEqual(Overlay.leftToRight(frames), [2, 3, 0, 1], "the one on top comes first, and y goes up on a Mac")
    }

    func testSettingsAreRemembered() throws {
        let store = try XCTUnwrap(UserDefaults(suiteName: "darkshot-test"))
        store.removePersistentDomain(forName: "darkshot-test")
        let first = Settings(store: store)
        XCTAssertEqual(first.screenshotKey?.display, "⇧⌘2")
        XCTAssertEqual(first.screenKey?.display, "⌃⌥1")
        XCTAssertEqual(first.reopenKey?.display, "⌃⌥Z")
        XCTAssertEqual(first.recordKey?.display, "⌃⇧G")
        XCTAssertTrue(first.saveEverything)
        first.screenshotKey = nil
        first.rulerKey = Hotkey(keyCode: 40, [.command, .control], "K")
        first.recordKey = nil
        first.ink = RGB(0x0A84FF)
        first.folder = URL(fileURLWithPath: "/tmp/shots", isDirectory: true)
        first.saveEverything = false
        let second = Settings(store: store)
        XCTAssertNil(second.screenshotKey, "cleared stays cleared")
        XCTAssertEqual(second.rulerKey?.display, "⌃⌘K")
        XCTAssertNil(second.recordKey)
        XCTAssertEqual(second.ink, RGB(0x0A84FF))
        XCTAssertEqual(second.folder.path, "/tmp/shots")
        XCTAssertFalse(second.saveEverything)
    }

    func testTheWindowsThatAClickCanTake() {
        func window(_ layer: Int, _ x: Double, _ y: Double, _ width: Double, _ height: Double, owner: Int = -1, alpha: Double = 1) -> [String: Any] {
            [kCGWindowLayer as String: layer, kCGWindowOwnerPID as String: owner, kCGWindowAlpha as String: alpha,
             kCGWindowBounds as String: ["X": x, "Y": y, "Width": width, "Height": height] as NSDictionary]
        }
        let own = Int(ProcessInfo.processInfo.processIdentifier)
        let list = [
            window(25, 1500, 0, 30, 24), window(24, 1440, 0, 1440, 24), // the menu bar
            window(101, 1500, 24, 200, 300), window(0, 1400, 100, 500, 400), // a menu, and a window partly on the other screen
            window(0, 1500, 200, 300, 200, owner: own), window(0, 1500, 200, 300, 200, alpha: 0), window(0, 1500, 200, 300, 8), window(20, 1440, 800, 1440, 100), // the Dock comes last
            window(0, 100, 100, 500, 400), // on the other screen
        ]
        let found = ScreenGrabber.windows(in: list, on: CGRect(x: 1440, y: 0, width: 1440, height: 900), scale: 2, picture: PxRect(x: 0, y: 0, width: 2880, height: 1800))
        XCTAssertEqual(found, [PxRect(x: 120, y: 48, width: 400, height: 600), PxRect(x: 0, y: 200, width: 920, height: 800)], "in pixels of this screen, the one in front first")
    }

    func testFilesInTheSameSecondGetDifferentNames() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("darkshot-\(UUID())/made/on demand", isDirectory: true)
        let files = try (0..<3).map { try Output.save(Data([UInt8($0)]), to: folder, at: Date(timeIntervalSince1970: 1_700_000_000)) }
        XCTAssertEqual(Set(files).count, 3)
        XCTAssertEqual(try Data(contentsOf: files[1]), Data([1]))
        XCTAssertTrue(files[1].lastPathComponent.hasSuffix("_2.png"))
        XCTAssertEqual(Output.pasteable(files[0]), "\"\(files[0].path)\"")
        let gif = try Output.save(Data([1]), to: folder, at: Date(timeIntervalSince1970: 1_700_000_000), extension: "gif")
        XCTAssertEqual(gif.deletingPathExtension(), files[0].deletingPathExtension())
        XCTAssertEqual(gif.pathExtension, "gif")
    }
}

@MainActor
final class PictureTests: XCTestCase {
    private func noise(_ w: Int, _ h: Int) -> PixelBuffer {
        var random = SplitMix(state: 7)
        let p = PixelBuffer(width: w, height: h)
        for i in p.pixels.indices { p.pixels[i] = UInt32.random(in: 0...0xFFFFFF, using: &random) }
        return p
    }

    func testPngKeepsEveryPixelAndTheScale() throws {
        let picture = noise(173, 91)
        let source = try XCTUnwrap(CGImageSourceCreateWithData(picture.png(scale: 2) as CFData, nil))
        let back = PixelBuffer(try XCTUnwrap(CGImageSourceCreateImageAtIndex(source, 0, nil)))
        for y in 0..<91 { for x in 0..<173 { XCTAssertEqual(back[x, y], picture[x, y]) } }
        let info = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any]
        XCTAssertEqual(try XCTUnwrap(info?[kCGImagePropertyDPIWidth] as? Double), 144, accuracy: 0.1)
    }

    func testPixelsWithoutAnAnnotationStayExact() {
        let picture = noise(400, 300), corner = CGPoint(x: 120, y: 120), box = BoxAnnotation(start: corner, end: corner, ink: Ink(color: RGB(0xFF0000), size: 4, scale: 1))
        box.drag(to: CGPoint(x: 200, y: 180), straight: false)
        let result = picture.composed(PxRect(x: 50, y: 40, width: 300, height: 200), [box])
        XCTAssertEqual(result[0, 0], picture[50, 40])
        XCTAssertEqual(result[110, 110], picture[160, 150], "inside the box is untouched")
        XCTAssertEqual(result[70, 100], 0xFF0000, "the left edge is drawn, and the right way up")
        XCTAssertEqual(result[70, 30], picture[120, 70], "nothing above it")
    }

    func testPixelatingMakesSolidBlocksThatDifferEveryTime() {
        func page(_ secret: String) -> PixelBuffer {
            let picture = PixelBuffer(width: 300, height: 60, fill: 0xFFFFFF)
            picture.draw { _ in NSAttributedString(string: secret, attributes: [.font: NSFont.systemFont(ofSize: 20)]).draw(at: CGPoint(x: 10, y: 15)) }
            return picture
        }
        let text = page("secret-password-123"), area = PxRect(x: 5, y: 10, width: 250, height: 40)
        let one = PixelateAnnotation.blocks(text, area, block: 14, seed: 1), two = PixelateAnnotation.blocks(text, area, block: 14, seed: 2)
        XCTAssertFalse(one.pixels.elementsEqual(two.pixels))
        let other = PixelateAnnotation.blocks(page("something else"), area, block: 14, seed: 1)
        XCTAssertTrue(one.pixels.elementsEqual(other.pixels), "the blocks say nothing about what's under them")
        _ = PixelateAnnotation.blocks(text, text.bounds, block: 14, seed: 1) // nothing around it to take a color from
        let annotation = PixelateAnnotation(picture: text, start: CGPoint(x: 5, y: 10), end: CGPoint(x: 5, y: 10), block: 14)
        annotation.drag(to: CGPoint(x: 254, y: 49), straight: false)
        let result = text.composed(text.bounds, [annotation])
        for y in 11..<49 { for x in 7..<253 { XCTAssertEqual(result[x, y], result[(x - 5) / 14 * 14 + 6, (y - 10) / 14 * 14 + 11]) } }
    }

    func testReadingText() async throws {
        let lines = ["Order 1042 ships on Monday, December 21", "Total: $38.50 with free returns", "Questions? Write to help@example.com"]
        for (size, dark) in [(12.0, false), (14.0, true), (28.0, false)] {
            let picture = PixelBuffer(width: Int(size * 26), height: Int(size * 7), fill: dark ? 0x1E1F24 : 0xFFFFFF)
            picture.draw { _ in
                for (i, line) in lines.enumerated() {
                    NSAttributedString(string: line, attributes: [.font: NSFont.systemFont(ofSize: size), .foregroundColor: dark ? NSColor.white : .black]).draw(at: CGPoint(x: 6, y: 5 + Double(i) * size * 1.9))
                }
            }
            let text = try await TextReader.read(picture)
            XCTAssertEqual(text, lines.joined(separator: "\n"), "size \(size)")
        }
        let empty = try await TextReader.read(PixelBuffer(width: 300, height: 200, fill: 0xFFFFFF))
        XCTAssertEqual(empty, "")
    }

    func testTablesAreReadInRows() async throws {
        let table = [["Item", "Color", "Price"], ["Keychain", "Black", "$6.00"], ["Cake topper", "Gold", "$12.50"], ["Bookmark", "Blue", "$4.25"]]
        let picture = PixelBuffer(width: 560, height: 170, fill: 0xFFFFFF)
        picture.draw { _ in
            for (r, row) in table.enumerated() { for (c, cell) in row.enumerated() { NSAttributedString(string: cell, attributes: [.font: NSFont.systemFont(ofSize: 15)]).draw(at: CGPoint(x: 20 + c * 190, y: 14 + r * 36)) } }
        }
        let text = try await TextReader.read(picture)
        XCTAssertEqual(text, table.map { $0.joined(separator: "\t") }.joined(separator: "\n"))
    }
}
