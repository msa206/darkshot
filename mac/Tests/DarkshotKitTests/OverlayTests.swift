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
