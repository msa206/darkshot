import AppKit
import XCTest
@testable import DarkshotKit

/// Uses the overlay the way a person would, without showing it. Points are picture pixels.
@MainActor
final class OverlayTests: XCTestCase {
    private final class Session {
        let view: OverlayView
        var results: [OverlayResult] = []
        private let window: OverlayWindow

        @MainActor
        init(_ mode: OverlayMode = .screenshot, scale: CGFloat = 1) {
            let picture = PixelBuffer(width: 1280, height: 800, fill: 0xFFFFFF)
            for y in 640..<676 { for x in 820..<960 { picture.row(y)[x] = 0x2F6FEB } } // a blue button, 140 x 36
            view = OverlayView(picture: picture, scale: scale, mode: mode, ink: Theme.inks[0].color)
            window = OverlayWindow(view, on: NSScreen.screens[0]) // never ordered in
            view.frame = CGRect(x: 0, y: 0, width: 1280 / scale, height: 800 / scale)
            view.onFinish = { [weak self] in self?.results.append($0) }
        }

        @discardableResult @MainActor
        func drag(_ x1: CGFloat, _ y1: CGFloat, _ x2: CGFloat, _ y2: CGFloat, shift: Bool = false) -> Session {
            view.press(at: CGPoint(x: x1, y: y1))
            for i in 1...10 { view.move(to: CGPoint(x: x1 + (x2 - x1) * CGFloat(i) / 10, y: y1 + (y2 - y1) * CGFloat(i) / 10), straight: shift) }
            view.release(at: CGPoint(x: x2, y: y2), straight: shift)
            return self
        }

        @discardableResult @MainActor
        func click(_ x: CGFloat, _ y: CGFloat) -> Session {
            view.press(at: CGPoint(x: x, y: y))
            view.release(at: CGPoint(x: x, y: y), straight: false)
            return self
        }

        @discardableResult @MainActor
        func key(_ character: Character, _ mods: NSEvent.ModifierFlags = []) -> Session {
            view.pressKey(character: character, mods)
            return self
        }
    }

    func testSelectingResizingAndMoving() {
        let s = Session()
        s.drag(200, 150, 699, 449)
        XCTAssertEqual(s.view.area, PxRect(x: 200, y: 150, width: 500, height: 300))
        s.drag(700, 450, 760, 490) // corner
        XCTAssertEqual(s.view.area, PxRect(x: 200, y: 150, width: 560, height: 340))
        s.drag(400, 300, 420, 290) // inside
        XCTAssertEqual(s.view.area, PxRect(x: 220, y: 140, width: 560, height: 340))
        s.view.pressKey(code: 124)
        s.view.pressKey(code: 126, .command)
        s.view.pressKey(code: 124, .shift)
        XCTAssertEqual(s.view.area, PxRect(x: 221, y: 130, width: 561, height: 340))
        s.drag(1000, 600, 1099, 699) // outside starts over
        XCTAssertEqual(s.view.area, PxRect(x: 1000, y: 600, width: 100, height: 100))
        s.click(300, 300)
        XCTAssertNil(s.view.area)
        s.key("c", .command)
        XCTAssertTrue(s.results.isEmpty, "nothing to copy without a selection")
    }

    func testEveryOutputKeyReportsTheSelection() {
        let keys: [(Character?, UInt16, NSEvent.ModifierFlags, OverlayAction)] = [
            ("c", 8, .command, .copy), ("\r", 36, [], .copy), ("s", 1, .command, .save), ("c", 8, [.command, .shift], .copyPath),
            ("g", 5, [], .grabText), ("s", 1, [], .scroll), (nil, 53, [], .cancel),
        ]
        for (character, code, mods, action) in keys {
            let s = Session()
            s.drag(100, 100, 299, 199)
            s.view.pressKey(code: code, character: character, mods)
            XCTAssertEqual(s.results.map(\.action), [action])
            XCTAssertEqual(s.results.first?.area, PxRect(x: 100, y: 100, width: 200, height: 100))
        }
    }

    func testDrawingWithEveryToolThenUndoAndRedo() {
        for scale in [1, 2] as [CGFloat] {
            let s = Session(scale: scale)
            s.drag(100, 70, 979, 689)
            s.key("a").drag(560, 330, 420, 250)
            s.key("r").drag(130, 130, 480, 170)
            s.key("l").drag(520, 160, 800, 190, shift: true)
            s.key("p").drag(620, 420, 860, 440)
            s.key("h").drag(130, 259, 400, 259)
            s.key("n").click(140, 420).click(140, 470)
            s.key("b").drag(180, 400, 460, 440)
            s.key("t").click(620, 520)
            XCTAssertTrue(s.view.canvas.isTyping)
            s.view.canvas.type("Check this one\nbefore Friday")
            s.click(900, 600) // finishes the text, and doesn't start another
            XCTAssertFalse(s.view.canvas.isTyping)
            XCTAssertEqual(s.view.drawing.items.count, 9)
            XCTAssertEqual(s.view.drawing.items.compactMap { ($0 as? StepAnnotation)?.number }, [1, 2])
            for _ in 0..<12 { s.key("z", .command) }
            XCTAssertEqual(s.view.drawing.items.count, 0)
            for _ in 0..<12 { s.key("z", [.command, .shift]) }
            XCTAssertEqual(s.view.drawing.items.count, 9)
            s.key("t").key("c", .command)
            XCTAssertEqual(s.results.first?.annotations.count, 9)
        }
    }

    func testColorAndSize() {
        let s = Session()
        s.drag(100, 100, 900, 600)
        s.key("h")
        XCTAssertEqual(s.view.drawing.color.hex, "#FFE000", "the highlighter starts yellow")
        s.view.drawing.color = RGB(0x00FF00)
        s.key("a")
        XCTAssertEqual(s.view.drawing.color, Theme.inks[0].color, "and doesn't change the ink")
        for _ in 0..<40 { s.view.turnWheel(1) }
        XCTAssertEqual(s.view.drawing.size, 20)
        for _ in 0..<40 { s.view.turnWheel(-1) }
        XCTAssertEqual(s.view.drawing.size, 1)
    }

    func testColorPickerTextAndRuler() {
        XCTAssertEqual(Session(.pickColor).click(900, 660).results.first?.value, "#2F6FEB")
        XCTAssertEqual(Session().key("c").click(900, 660).results.first?.value, "#2F6FEB", "from the screenshot overlay")
        XCTAssertEqual(Session(.grabText).drag(100, 100, 500, 300).results.first?.area, PxRect(x: 100, y: 100, width: 401, height: 201))
        XCTAssertEqual(Session(.ruler).click(900, 660).results.first?.value, "140 x 36")
        let box = Session(.ruler).drag(200, 200, 519, 379)
        XCTAssertTrue(box.results.isEmpty, "the box stays on screen")
        XCTAssertEqual(box.key("c", .command).results.first?.value, "320 x 180")
    }

    func testCOpensTheColorPickerAndGoesBack() {
        let s = Session()
        s.view.setHasMouse(true, at: CGPoint(x: 100, y: 100))
        s.view.press(at: CGPoint(x: 100, y: 100))
        s.view.move(to: CGPoint(x: 900, y: 600), straight: false)
        XCTAssertTrue(s.view.magnifier.isHidden, "not while selecting")
        s.view.release(at: CGPoint(x: 900, y: 600), straight: false)
        s.key("a").drag(300, 300, 500, 400)
        let area = s.view.area
        s.view.press(at: CGPoint(x: 300, y: 450)) // halfway through another arrow
        s.view.move(to: CGPoint(x: 500, y: 500), straight: false)
        s.key("c")
        XCTAssertEqual(s.view.mode, .pickColor)
        XCTAssertFalse(s.view.magnifier.isHidden)
        s.view.pressKey(character: "c", isRepeat: true)
        XCTAssertEqual(s.view.mode, .pickColor, "holding C doesn't flip back")
        s.view.release(at: CGPoint(x: 500, y: 500), straight: false)
        s.key("c")
        XCTAssertEqual(s.view.mode, .screenshot)
        XCTAssertTrue(s.view.magnifier.isHidden)
        XCTAssertEqual(s.view.area, area)
        XCTAssertEqual(s.view.drawing.items.count, 1, "the finished arrow is still there")
        XCTAssertNil(s.view.drawing.draft)

        XCTAssertEqual(Session(.ruler).key("c").key("c").view.mode, .ruler)
        XCTAssertEqual(Session(.pickColor).key("c").view.mode, .pickColor, "nothing to go back to")
    }

    func testTheMagnifierShowsASampleOfTheColor() {
        let s = Session(.pickColor), button = PxPoint(x: 890, y: 658), size = MagnifierView.size
        for (measured, x, y) in [(nil, 108, 145), ("140 × 36", 14, 155)] as [(String?, Int, Int)] {
            s.view.magnifier.show(button, measured: measured)
            let shown = PixelBuffer(width: Int(size.width), height: Int(size.height), fill: 0xFFFFFF)
            shown.draw { _ in s.view.magnifier.draw(s.view.magnifier.bounds) }
            XCTAssertEqual(shown.color(at: PxPoint(x: x, y: y)).hex, "#2F6FEB")
        }
    }

    private func numbers(_ s: Session) -> [Int] { s.view.drawing.items.compactMap { ($0 as? StepAnnotation)?.number } }

    private func center(_ s: Session, _ number: Int) -> CGPoint? {
        s.view.drawing.items.compactMap { $0 as? StepAnnotation }.first { $0.number == number }?.center
    }

    /// A selection with steps 100 apart, starting at 200, 300.
    private func withSteps(_ count: Int) -> Session {
        let s = Session()
        s.view.setHasMouse(true, at: CGPoint(x: 100, y: 100))
        s.drag(100, 100, 1100, 700).key("n")
        for i in 0..<count { s.click(200 + CGFloat(i) * 100, 300) }
        s.view.move(to: CGPoint(x: 600, y: 600), straight: false)
        return s
    }

    func testStepsCanBeMoved() {
        let s = withSteps(3), old = CGPoint(x: 300.5, y: 300.5), new = CGPoint(x: 400.5, y: 400.5)
        XCTAssertTrue(s.view.drawing.showsNextItem)
        s.drag(305, 302, 405, 402)
        XCTAssertEqual(center(s, 2), new, "it keeps its distance to the mouse")
        XCTAssertEqual(numbers(s), [1, 2, 3], "no new one was placed")
        s.key("z", .command)
        XCTAssertEqual(center(s, 2), old, "a move is one undo")
        s.key("z", [.command, .shift])
        XCTAssertEqual(center(s, 2), new)

        s.drag(400, 400, 401, 401)
        XCTAssertEqual(center(s, 2), new, "a click that slips a pixel isn't a move")
        s.drag(400, 400, 1250, 400)
        XCTAssertEqual(center(s, 2)?.x, 1101, "it can't get lost outside the selection")
        s.key("z", .command)

        s.view.press(at: CGPoint(x: 400, y: 400))
        s.view.move(to: CGPoint(x: 500, y: 500), straight: false)
        s.view.pressKey(code: 53)
        s.view.release(at: CGPoint(x: 500, y: 500), straight: false)
        XCTAssertEqual(center(s, 2), new, "Esc puts it back")
        XCTAssertTrue(s.results.isEmpty)

        let area = s.view.area
        s.key("n").drag(400, 400, 450, 450) // the tool is put away now
        XCTAssertEqual(center(s, 2), CGPoint(x: 450.5, y: 450.5))
        XCTAssertEqual(s.view.area, area)
        s.drag(700, 600, 710, 610)
        XCTAssertNotEqual(s.view.area, area, "next to a step, dragging still moves the selection")
        s.key("a").drag(450, 450, 600, 500)
        XCTAssertEqual(s.view.drawing.items.count, 4, "arrows can start on a step")
    }

    func testStampsArePlacedMovedAndErased() throws {
        let s = Session(), drawing = s.view.drawing
        var stamps: [Stamp] { drawing.items.compactMap { ($0 as? StampAnnotation)?.stamp } }
        s.view.setHasMouse(true, at: CGPoint(x: 100, y: 100))
        s.drag(100, 70, 979, 689).key("i")
        s.view.move(to: CGPoint(x: 300, y: 300), straight: false)
        XCTAssertTrue(drawing.showsNextItem, "the next stamp is the pointer")

        s.click(300, 300).key("2").click(400, 300)
        let star = try XCTUnwrap(s.view.tools.stamps.first { $0.stamp == .star }?.button)
        XCTAssertTrue(star.accessibilityPerformPress())
        s.click(500, 300)
        XCTAssertEqual(stamps, [.check, .cross, .star])
        XCTAssertTrue(star.isActive)

        s.view.move(to: CGPoint(x: 405, y: 303), straight: false)
        XCTAssertFalse(drawing.showsNextItem)
        s.drag(405, 303, 455, 353)
        XCTAssertEqual((drawing.items[1] as? StampAnnotation)?.center, CGPoint(x: 450.5, y: 350.5))
        XCTAssertEqual(drawing.items.count, 3, "moved, not placed")
        s.view.rightClick(at: CGPoint(x: 450, y: 350))
        XCTAssertEqual(stamps, [.check, .star])
        s.key("z", .command)
        XCTAssertEqual(drawing.items.count, 3, "erasing is one undo")

        s.key("n").click(600, 300) // steps don't pick up stamps, and the other way round
        XCTAssertEqual(drawing.items.count, 4)
        s.key("i").click(600, 300)
        XCTAssertEqual(drawing.items.count, 5)
        s.key("i").drag(300, 300, 300, 400)
        XCTAssertEqual((drawing.items[0] as? StampAnnotation)?.center, CGPoint(x: 300.5, y: 400.5), "without a tool, stamps move too")
    }

    private func button(_ label: String, in view: NSView) -> IconButton? {
        if let button = view as? IconButton, button.label == label { return button }
        for child in view.subviews { if let found = button(label, in: child) { return found } }
        return nil
    }

    func testTheToolbarMakesRoomForTheStamps() throws {
        for vertical in [true, false] {
            let drawing = Drawing(picture: PixelBuffer(width: 100, height: 100), ink: RGB(0xFF3B30), scale: 1)
            let strip = ToolStrip(drawing, vertical: vertical) {}, closed = strip.frame.size
            let window = NSWindow(contentRect: CGRect(x: 0, y: 0, width: 900, height: 900), styleMask: .borderless, backing: .buffered, defer: true)
            window.isReleasedWhenClosed = false
            window.contentView?.addSubview(strip)
            drawing.onChange = { [weak strip] in strip?.refresh() }
            for isOpen in [false, true, false] {
                drawing.tool = isOpen ? .stamp : .arrow
                strip.layoutSubtreeIfNeeded()
                let length = vertical ? strip.frame.height : strip.frame.width, before = vertical ? closed.height : closed.width
                XCTAssertEqual(length, before + (isOpen ? 6 * 34 : 0))
                let redo = try XCTUnwrap(button("Redo", in: strip)), end = redo.convert(redo.bounds, to: strip)
                XCTAssertEqual(vertical ? end.maxY : end.maxX, length - 5, accuracy: 0.5, "the buttons fill it")
                XCTAssertEqual(end.size, CGSize(width: 32, height: 32))
            }
        }
    }

    func testStampsAreDrawnWhereTheyArePlaced() {
        // A spot next to the white mark, and the color there. For the pointer it's the dark outline below its tip.
        let spots: [(stamp: Stamp, y: Int, color: UInt32)] = [
            (.check, 129, 0x22A54B), (.cross, 129, 0xE5302A), (.warning, 129, 0xFF9F0A), (.question, 129, 0x0A7AF0), (.star, 100, 0xFFC21A), (.pointer, 120, 0x141416),
        ]
        XCTAssertEqual(spots.map(\.stamp), Stamp.allCases)
        for (stamp, y, color) in spots {
            let item = StampAnnotation(center: CGPoint(x: 100, y: 100), stamp: stamp, radius: 40)
            let picture = PixelBuffer(width: 200, height: 200, fill: 0xFFFFFF)
            picture.draw { item.draw(in: $0) }
            XCTAssertEqual(picture[100, y], color, "\(stamp)")
            var outside = 0
            for y in 0..<200 { for x in 0..<200 where picture[x, y] != 0xFFFFFF && !item.bounds.contains(CGPoint(x: x, y: y)) { outside += 1 } }
            XCTAssertEqual(outside, 0, "\(stamp) draws outside its bounds, so parts of it would stay on screen")
        }
    }

    func testStepsCanBeErased() {
        var s = withSteps(4)
        s.view.rightClick(at: CGPoint(x: 300, y: 300))
        XCTAssertEqual(numbers(s), [1, 2, 3], "the rest moves up")
        XCTAssertEqual(s.view.drawing.tool, .step)
        XCTAssertEqual(s.view.drawing.nextNumber, 4)
        s.key("z", .command)
        XCTAssertEqual(numbers(s), [1, 2, 3, 4])
        s.view.move(to: CGPoint(x: 500, y: 300), straight: false)
        s.view.pressKey(code: 51)
        XCTAssertEqual(numbers(s), [1, 2, 3])
        s.view.rightClick(at: CGPoint(x: 600, y: 600))
        XCTAssertNil(s.view.drawing.tool, "next to a step it's a step back")
        s.view.rightClick(at: CGPoint(x: 200, y: 300))
        XCTAssertEqual(numbers(s), [1, 2], "also without the tool")

        s = withSteps(3)
        s.key("7").click(500, 300).click(600, 300)
        s.view.rightClick(at: CGPoint(x: 300, y: 300))
        XCTAssertEqual(numbers(s), [1, 2, 7, 8], "a gap made on purpose stays")

        s = withSteps(3)
        s.key("2").click(500, 300)
        s.view.rightClick(at: CGPoint(x: 300, y: 300))
        XCTAssertEqual(numbers(s), [1, 3, 2], "there's still a 2")
    }

    func testStepNumbersCanBeTyped() {
        let s = withSteps(2)
        s.key("5").click(400, 300).click(500, 300)
        XCTAssertEqual(numbers(s), [1, 2, 5, 6])
        s.key("z", .command).key("z", .command)
        XCTAssertEqual(s.view.drawing.nextNumber, 5, "undo brings the typed number back")
        s.key("z", [.command, .shift]).key("z", [.command, .shift])

        s.view.move(to: CGPoint(x: 600, y: 600), straight: false)
        s.key("4").click(600, 300)
        XCTAssertEqual(s.view.drawing.nextNumber, 7, "5 and 6 are taken")
        s.view.move(to: CGPoint(x: 600, y: 600), straight: false)
        s.key("1").key("2")
        XCTAssertEqual(s.view.drawing.nextNumber, 12)
        Thread.sleep(forTimeInterval: 1.1)
        s.key("3")
        XCTAssertEqual(s.view.drawing.nextNumber, 3, "after a pause it's a new number")

        s.view.move(to: CGPoint(x: 300, y: 300), straight: false) // the 2
        s.key("1").key("5")
        XCTAssertEqual(numbers(s), [1, 15, 5, 6, 4])
        s.key("z", .command)
        XCTAssertEqual(numbers(s), [1, 2, 5, 6, 4], "two digits are one change")
        s.key("2").key("0") // starts with the number it already has
        XCTAssertEqual(numbers(s), [1, 20, 5, 6, 4])
        s.key("z", .command)
        XCTAssertEqual(numbers(s), [1, 2, 5, 6, 4])
    }

    func testTheNextStepOnlyShowsWhereAClickPlacesIt() {
        let s = withSteps(2), drawing = s.view.drawing
        XCTAssertEqual((drawing.preview as? StepAnnotation)?.number, 3)
        XCTAssertEqual(drawing.items.count, 2, "it isn't part of the picture")
        for (x, y) in [(100, 400), (50, 400), (300, 300)] as [(CGFloat, CGFloat)] { // the edge, outside, a step
            s.view.move(to: CGPoint(x: x, y: y), straight: false)
            XCTAssertNil(drawing.preview)
        }
        s.view.move(to: CGPoint(x: 600, y: 600), straight: false)
        s.key("c")
        XCTAssertNil(drawing.preview, "not in the color picker")
        s.key("c")
        XCTAssertNotNil(drawing.preview)
        s.view.setHasMouse(false)
        XCTAssertNil(drawing.preview, "not when the mouse is on another screen")
    }

    func testTheSizeOfTheNextLineShowsAtTheMouse() {
        let s = Session(), drawing = s.view.drawing
        s.view.setHasMouse(true, at: CGPoint(x: 100, y: 100))
        s.drag(100, 100, 900, 600)
        s.view.move(to: CGPoint(x: 500, y: 400), straight: false)
        for (key, width) in [("r", 4), ("a", 4), ("l", 4), ("p", 4), ("h", 20)] as [(Character, CGFloat)] {
            s.key(key)
            XCTAssertEqual(drawing.brush?.center, CGPoint(x: 500.5, y: 400.5))
            XCTAssertEqual(drawing.brush?.width, width, "\(key)")
        }
        for key in ["h", "t", "n", "i", "b"] as [Character] { // no tool, text, steps, stamps and pixelate
            s.key(key)
            XCTAssertNil(drawing.brush)
        }

        s.key("r")
        for _ in 0..<8 { s.view.turnWheel(1) }
        XCTAssertEqual(drawing.brush?.width, 12, "the wheel shows right away")
        XCTAssertTrue(drawing.replacesCursor)

        s.view.press(at: CGPoint(x: 300, y: 300))
        s.view.move(to: CGPoint(x: 400, y: 380), straight: false)
        XCTAssertEqual(drawing.brush?.center, CGPoint(x: 400.5, y: 380.5))
        s.view.turnWheel(1)
        XCTAssertEqual(drawing.brush?.width, 12, "the crosshair stays the same, like the box that's being drawn")
        s.view.turnWheel(-1)
        s.view.move(to: CGPoint(x: 1000, y: 380), straight: false)
        XCTAssertNil(drawing.brush, "outside the selection")
        s.view.move(to: CGPoint(x: 400, y: 380), straight: false)
        s.view.release(at: CGPoint(x: 400, y: 380), straight: false)
        XCTAssertNotNil(drawing.brush)
        XCTAssertEqual(drawing.items.count, 1, "it isn't part of the picture")
        for (x, y) in [(100, 400), (50, 400)] as [(CGFloat, CGFloat)] { // the edge, outside
            s.view.move(to: CGPoint(x: x, y: y), straight: false)
            XCTAssertNil(drawing.brush)
        }
        s.view.move(to: CGPoint(x: 500, y: 400), straight: false)
        XCTAssertNotNil(drawing.brush)
        s.key("c")
        XCTAssertNil(drawing.brush, "not in the color picker")
        s.key("c")
        s.view.setHasMouse(false)
        XCTAssertNil(drawing.brush, "not when the mouse is on another screen")

        let retina = Session(scale: 2)
        retina.view.setHasMouse(true, at: CGPoint(x: 100, y: 100))
        retina.drag(100, 100, 900, 600).key("l")
        retina.view.move(to: CGPoint(x: 500, y: 400), straight: false)
        XCTAssertEqual(retina.view.drawing.brush?.width, 8)
    }

    func testPixelateHasOneSizeAndTheNormalCrosshair() {
        let s = Session(), drawing = s.view.drawing
        s.view.setHasMouse(true, at: CGPoint(x: 100, y: 100))
        s.drag(100, 100, 900, 600).key("b")
        s.view.move(to: CGPoint(x: 500, y: 400), straight: false)
        XCTAssertFalse(drawing.replacesCursor)
        s.view.turnWheel(1)
        XCTAssertEqual(drawing.size, 4, "the next line doesn't get thicker either")
        s.view.press(at: CGPoint(x: 300, y: 300))
        s.view.move(to: CGPoint(x: 400, y: 380), straight: false)
        XCTAssertFalse(drawing.replacesCursor)
    }

    /// An underline from a shaky hand.
    private func shaky(_ scale: CGFloat = 1) -> [CGPoint] {
        (0...100).map { i in
            let t = CGFloat(i)
            let y: CGFloat = 300 + 2 * sin(t / 1.6) + sin(t / 2.9)
            return CGPoint(x: (200 + t * 3) * scale, y: y * scale)
        }
    }

    func testThePenSteadiesTheHand() throws {
        let drawing = Drawing(picture: PixelBuffer(width: 1280, height: 800, fill: 0xFFFFFF), ink: RGB(0xFF3B30), scale: 1), drawn = shaky()
        drawing.tool = .pen
        drawing.press(drawn[0])
        for p in drawn.dropFirst().dropLast() { drawing.drag(p, straight: false) }
        drawing.release(drawn[100], straight: false)

        let line = try XCTUnwrap(drawing.items.first as? StrokeAnnotation).line
        let start = line[0], end = line[line.count - 1]
        XCTAssertLessThan(hypot(start.x - drawn[0].x, start.y - drawn[0].y), 0.001)
        XCTAssertLessThan(hypot(end.x - drawn[100].x, end.y - drawn[100].y), 0.001)
        XCTAssertGreaterThan(drawn.map { abs($0.y - 300) }.max() ?? 0, 2.5)
        XCTAssertLessThan(line.filter { $0.x > 215 && $0.x < 485 }.map { abs($0.y - 300) }.max() ?? 9, 1, "the shake is gone")
    }

    func testSteadyingKeepsTheShape() {
        for radius: CGFloat in [8, 20, 80] { // from a small letter to a ring around something
            let circle = (0...48).map { i -> CGPoint in
                let angle = CGFloat(i) * .pi / 24
                return CGPoint(x: 300 + radius * cos(angle), y: 300 + radius * sin(angle))
            }
            let off = Stabilizer.smooth(circle, scale: 1).map { abs(hypot($0.x - 300, $0.y - 300) - radius) }.max() ?? 99
            XCTAssertLessThan(off, radius * 0.08, "a circle of \(radius)")
        }

        // The same at any scaling, and the same numbers as in the Windows app's tests.
        let all = Stabilizer.smooth(shaky(), scale: 1), big = Stabilizer.smooth(shaky(2), scale: 2)
        XCTAssertEqual(all.count, big.count)
        for (a, b) in zip(all, big) { XCTAssertLessThan(hypot(b.x - 2 * a.x, b.y - 2 * a.y), 0.001) }
        let expected: [(Int, CGFloat, CGFloat)] = [(5, 209.494, 300.392), (40, 276.570, 300.162), (100, 391.718, 299.997)]
        for (i, x, y) in expected { XCTAssertLessThan(hypot(all[i].x - x, all[i].y - y), 0.002) }
    }

    func testRightClickStepsBackOneThingAtATime() {
        let s = Session()
        s.drag(100, 100, 900, 600).key("a")
        s.view.stepBack()
        XCTAssertNil(s.view.drawing.tool)
        XCTAssertNotNil(s.view.area)
        s.view.stepBack()
        XCTAssertNil(s.view.area)
        s.view.stepBack()
        XCTAssertEqual(s.results.map(\.action), [.cancel])
    }
}
