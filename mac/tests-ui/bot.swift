import AppKit
import ImageIO

// A robot that uses Darkshot like a person would. Run it through run.sh.

let out = URL(fileURLWithPath: CommandLine.arguments[1]), page = CommandLine.arguments[2]
var failures = 0

func log(_ s: String) { print(s); fflush(stdout) }
func check(_ name: String, _ ok: Bool, _ detail: String = "") {
    if !ok { failures += 1 }
    log("\(ok ? "PASS" : "FAIL")  \(name)  \(detail)")
}
func wait(_ seconds: Double) { RunLoop.current.run(until: Date(timeIntervalSinceNow: seconds)) }
func until(_ seconds: Double, _ done: () -> Bool) -> Double? {
    let start = Date()
    while Date().timeIntervalSince(start) < seconds { if done() { return Date().timeIntervalSince(start) }; wait(0.02) }
    return nil
}
@discardableResult func shell(_ command: String) -> String {
    let p = Process(), pipe = Pipe()
    (p.executableURL, p.arguments, p.standardOutput, p.standardError) = (URL(fileURLWithPath: "/bin/bash"), ["-c", command], pipe, pipe)
    try? p.run()
    let data = pipe.fileHandleForReading.readDataToEndOfFile()
    p.waitUntilExit()
    return String(decoding: data, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
}
@discardableResult func shot(_ name: String) -> NSBitmapImageRep? {
    let file = out.appendingPathComponent(name + ".png")
    shell("screencapture -x -C '\(file.path)'")
    return (try? Data(contentsOf: file)).flatMap(NSBitmapImageRep.init(data:))
}

// MARK: Keyboard and mouse

let keys: [Character: CGKeyCode] = ["a": 0, "s": 1, "h": 4, "z": 6, "c": 8, "b": 11, "r": 15, "t": 17, "1": 18, "2": 19, "3": 20, "4": 21, "5": 23, "6": 22, "i": 34, "l": 37, "n": 45, "m": 46, "p": 35, "g": 5, "f": 3, "v": 9, "k": 40, " ": 49]
let esc: CGKeyCode = 53, enter: CGKeyCode = 36
func press(_ code: CGKeyCode, _ flags: CGEventFlags = []) {
    for down in [true, false] {
        let e = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: down)
        e?.flags = flags
        e?.post(tap: .cghidEventTap)
        wait(0.03)
    }
    wait(0.12)
}
func press(_ c: Character, _ flags: CGEventFlags = []) { press(keys[c]!, flags) }

var mouse = CGPoint.zero
func send(_ type: CGEventType, _ p: CGPoint, clicks: Int64 = 1) {
    mouse = p
    let e = CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: p, mouseButton: type == .rightMouseDown || type == .rightMouseUp ? .right : .left)
    e?.setIntegerValueField(.mouseEventClickState, value: clicks)
    e?.post(tap: .cghidEventTap)
    wait(0.02)
}
func move(_ x: Double, _ y: Double) { send(.mouseMoved, CGPoint(x: x - 1, y: y)); send(.mouseMoved, CGPoint(x: x, y: y)); wait(0.08) }
func click(_ x: Double, _ y: Double) { move(x, y); send(.leftMouseDown, mouse); wait(0.04); send(.leftMouseUp, mouse); wait(0.2) }
func doubleClick(_ x: Double, _ y: Double) {
    move(x, y)
    for n in 1...2 { send(.leftMouseDown, mouse, clicks: Int64(n)); wait(0.04); send(.leftMouseUp, mouse, clicks: Int64(n)); wait(0.06) }
    wait(0.2)
}
func rightClick(_ x: Double, _ y: Double) { move(x, y); send(.rightMouseDown, mouse); wait(0.04); send(.rightMouseUp, mouse); wait(0.2) }
func drag(_ x1: Double, _ y1: Double, _ x2: Double, _ y2: Double) {
    move(x1, y1)
    send(.leftMouseDown, mouse)
    for i in 1...15 { send(.leftMouseDragged, CGPoint(x: x1 + (x2 - x1) * Double(i) / 15, y: y1 + (y2 - y1) * Double(i) / 15)) }
    wait(0.08)
    send(.leftMouseUp, mouse)
    wait(0.25)
}

// MARK: Looking around

func windows(_ owner: String) -> [(name: String, frame: CGRect)] {
    let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]] ?? []
    return list.filter { $0[kCGWindowOwnerName as String] as? String == owner }.map {
        ($0[kCGWindowName as String] as? String ?? "", CGRect(dictionaryRepresentation: $0[kCGWindowBounds as String] as! CFDictionary) ?? .zero)
    }
}
func inFront() -> String { shell("lsappinfo info -only name $(lsappinfo front) | cut -d'\"' -f4") }
func isOpen(_ title: String) -> Bool { windows("Darkshot").contains { $0.name.hasPrefix(title) } }
let overlay = "Darkshot overlay"
func openOverlay(_ what: String, _ c: Character, _ flags: CGEventFlags) {
    press(c, flags)
    let took = until(6) { isOpen(overlay) }
    check(what, took != nil, took.map { String(format: "%.0f ms", $0 * 1000) } ?? "")
    wait(0.7)
}
/// macOS asks "Darkshot is requesting to bypass the system private window picker". A person clicks Allow.
func allowRecording() {
    let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]] ?? []
    for w in list {
        guard let owner = w[kCGWindowOwnerName as String] as? String, let f = CGRect(dictionaryRepresentation: w[kCGWindowBounds as String] as! CFDictionary),
              !["Darkshot", "Google Chrome", "Dock", "Window Server", "Finder", "Control Center", "SystemUIServer", "Spotlight"].contains(owner), f.width > 200, f.width < 320, f.height > 250 else { continue }
        log("allowing: \(owner) \(f)")
        click(f.midX, f.maxY - 64)
        wait(1)
    }
}
func memory(_ when: String) { log("memory \(when): \(shell("footprint -p Darkshot 2>/dev/null | grep -i 'phys_footprint' | head -2 | tr -s ' \n' ' '"))") }
let board = NSPasteboard.general
func copied(_ act: () -> Void) -> Bool {
    let before = board.changeCount
    act()
    return until(12) { board.changeCount != before && (board.types?.isEmpty == false) } != nil
}
let folder = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Pictures/Screenshots")
func savedFiles() -> [String] { ((try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? []).sorted() }

/// The GIF on the clipboard: its last frame, how many there are, and how long it plays.
func copiedGif() -> (file: URL, last: NSBitmapImageRep, frames: Int, seconds: Double)? {
    guard let file = NSURL(from: board) as URL?, file.pathExtension == "gif", let source = CGImageSourceCreateWithURL(file as CFURL, nil) else { return nil }
    let count = CGImageSourceGetCount(source)
    guard count > 0, let last = CGImageSourceCreateImageAtIndex(source, count - 1, nil) else { return nil }
    var seconds = 0.0
    for i in 0..<count {
        let about = CGImageSourceCopyPropertiesAtIndex(source, i, nil) as? [CFString: Any], gif = about?[kCGImagePropertyGIFDictionary] as? [CFString: Any]
        seconds += gif?[kCGImagePropertyGIFUnclampedDelayTime] as? Double ?? 0
    }
    return (file, NSBitmapImageRep(cgImage: last), count, seconds)
}

/// How many pixels of `part` differ from the same spot on the full screenshot.
func different(_ full: NSBitmapImageRep, _ part: NSBitmapImageRep, _ ox: Int, _ oy: Int, tolerance: Int = 2) -> Int {
    guard let a = full.cgImage, let b = part.cgImage else { return -1 }
    func pixels(_ i: CGImage) -> [UInt32] {
        var data = [UInt32](repeating: 0, count: i.width * i.height)
        data.withUnsafeMutableBytes {
            CGContext(data: $0.baseAddress, width: i.width, height: i.height, bitsPerComponent: 8, bytesPerRow: i.width * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)!
                .draw(i, in: CGRect(x: 0, y: 0, width: i.width, height: i.height))
        }
        return data
    }
    let pa = pixels(a), pb = pixels(b)
    var n = 0
    for y in 0..<b.height { for x in 0..<b.width {
        let p = pa[(y + oy) * a.width + x + ox], q = pb[y * b.width + x]
        for shift in [0, 8, 16] where abs(Int(p >> shift & 255) - Int(q >> shift & 255)) > tolerance { n += 1; break }
    } }
    return n
}

// MARK: The test

DispatchQueue.global().asyncAfter(deadline: .now() + 480) { log("FAIL  took too long"); shell("screencapture -x '\(out.path)/99-stuck.png'"); exit(2) }
if CommandLine.arguments.count > 3 { // just one look, before Darkshot has its permission
    shell("open /Applications/Darkshot.app >/dev/null 2>&1")
    wait(3); shot("90-no-permission")
    check("asks for permission", isOpen("Darkshot"), "\(windows("Darkshot"))")
    press("2", [.maskCommand, .maskShift]); wait(1.5)
    check("no overlay without permission", !isOpen(overlay))
    exit(0)
}
log("screen \(NSScreen.main!.frame) scale \(NSScreen.main!.backingScaleFactor), macOS \(ProcessInfo.processInfo.operatingSystemVersionString)")
shell("open /Applications/Darkshot.app >/dev/null 2>&1")
wait(2.2)
shot("00-first-run")
check("app is running", !shell("pgrep -x Darkshot").isEmpty)
check("menu bar icon", windows("Control Center").count + windows("Darkshot").count > 0, "\(windows("Darkshot").map { "\($0.name) \($0.frame)" })")

shell("open -na 'Google Chrome' --args --no-first-run --no-default-browser-check --user-data-dir=/tmp/chrome --window-position=60,50 --window-size=840,620 --app='file://\(page)' >/dev/null 2>&1 </dev/null")
_ = until(25) { windows("Google Chrome").contains { $0.frame.width > 700 } }
wait(4)
move(1000, 400)
wait(0.5)
let before = shot("01-page")!
log("chrome: \(windows("Google Chrome").map { "\($0.name) \($0.frame)" })")

// Select and copy
openOverlay("⌘⇧2 opens the overlay", "2", [.maskCommand, .maskShift])
move(300, 300); shot("02-overlay")
drag(200, 160, 599, 459); shot("03-selected")
let didCopy = copied { press("c", .maskCommand) }
wait(0.8); shot("04-copied")
check("overlay closes", !isOpen(overlay))
let picture = board.data(forType: .png).flatMap(NSBitmapImageRep.init(data:))
check("clipboard has the picture", didCopy && picture?.pixelsWide == 400 && picture?.pixelsHigh == 300, "\(picture?.pixelsWide ?? 0)x\(picture?.pixelsHigh ?? 0), \(board.types?.map(\.rawValue) ?? [])")
if let picture { let n = different(before, picture, 200, 160); check("picture matches the screen", n == 0, "\(n) pixels differ") }
let tiff = board.data(forType: .tiff).flatMap(NSBitmapImageRep.init(data:))
check("older apps get a TIFF", tiff?.pixelsWide == 400, "\(tiff?.pixelsWide ?? 0)x\(tiff?.pixelsHigh ?? 0)")
check("copy also saved a file", savedFiles().count == 1, "\(savedFiles())")

// Draw and type
wait(2.5)
allowRecording()
memory("after one screenshot")
openOverlay("⌃⇧Z opens the overlay", "z", [.maskControl, .maskShift])
drag(120, 120, 800, 580)
press("a"); drag(620, 440, 440, 320)
press("r"); drag(150, 150, 430, 210)
press("n"); click(180, 270); click(180, 340)
press("b"); drag(450, 480, 700, 520)
press("h"); drag(180, 400, 420, 400)
press("p"); drag(560, 180, 720, 230)
press("t"); click(250, 530)
for c in "a nasal map" where keys[c] != nil { press(c) }
shot("05-typing")
press(esc)
check("Esc only finishes the text", isOpen(overlay))
move(900, 640); shot("06-drawn")
let didCopyPath = copied { press("c", [.maskCommand, .maskShift]) }
let path = board.string(forType: .string) ?? ""
check("copy path gives a real file", didCopyPath && FileManager.default.fileExists(atPath: path), path)
try? FileManager.default.copyItem(atPath: path, toPath: out.appendingPathComponent("07-annotated-result.png").path)

// Numbered steps
/// Is there a step here? Looks next to the digit, for anything that isn't on the page itself.
func hasStep(_ now: NSBitmapImageRep?, _ x: Int, _ y: Int) -> Bool {
    guard let a = now?.colorAt(x: x - 10, y: y), let b = before.colorAt(x: x - 10, y: y) else { return false }
    return abs(a.redComponent - b.redComponent) + abs(a.greenComponent - b.greenComponent) + abs(a.blueComponent - b.blueComponent) > 0.2
}
openOverlay("overlay for steps", "2", [.maskCommand, .maskShift])
drag(120, 120, 800, 580)
press("n"); for x in [200.0, 280, 360, 440] { click(x, 400) }
move(600, 300)
var steps = shot("07-steps-1234-next-5")
check("steps are placed", [200, 280, 360, 440].allSatisfy { hasStep(steps, $0, 400) })
check("the next step follows the mouse", hasStep(steps, 600, 300))
drag(280, 400, 280, 500); move(600, 300)
steps = shot("07-steps-2-moved")
check("a step can be dragged", hasStep(steps, 280, 500) && !hasStep(steps, 280, 400))
rightClick(360, 400); move(600, 300)
steps = shot("07-steps-3-erased")
check("right-click erases a step", isOpen(overlay) && !hasStep(steps, 360, 400) && hasStep(steps, 440, 400))
move(200, 400); press(CGKeyCode(51)); move(600, 300)
steps = shot("07-steps-1-erased")
check("Delete erases a step", isOpen(overlay) && !hasStep(steps, 200, 400))
press("5"); click(600, 300); move(440, 400); press("2"); press("5"); move(680, 300)
shot("07-steps-typed-5-and-25")
press("c"); move(690, 300); shot("07-steps-color-picker"); press("c")
check("C goes back", isOpen(overlay))

// Stamps
press("i")
for (i, key) in ["1", "2", "3", "4", "5", "6"].enumerated() { press(Character(key)); click(200 + Double(i) * 70, 540) }
move(600, 340)
let stamped = shot("07-stamps")
func isStamp(_ x: Int, _ red: Double, _ green: Double, _ blue: Double) -> Bool { // below the white mark
    guard let c = stamped?.colorAt(x: x, y: 552) else { return false }
    return abs(c.redComponent - red) + abs(c.greenComponent - green) + abs(c.blueComponent - blue) < 0.35
}
check("stamps are placed", isStamp(200, 0.13, 0.65, 0.29) && isStamp(270, 0.9, 0.19, 0.16) && isStamp(340, 1, 0.62, 0.04) && isStamp(410, 0.04, 0.48, 0.94))
press("i")

// The size at the mouse
func turnWheel(_ lines: Int32) { CGEvent(scrollWheelEvent2Source: nil, units: .line, wheelCount: 1, wheel1: lines, wheel2: 0, wheel3: 0)?.post(tap: .cghidEventTap); wait(0.1) }
func isRed(_ now: NSBitmapImageRep?, _ x: Int, _ y: Int) -> Bool { now?.colorAt(x: x, y: y).map { $0.redComponent > 0.7 && $0.greenComponent < 0.5 && $0.blueComponent < 0.5 } ?? false }
press("r"); move(600, 300)
let thin = shot("07-size-4")
check("the size shows at the mouse", isRed(thin, 600, 300) && !isRed(thin, 606, 300))
for _ in 0..<12 { turnWheel(1) }
var thick = shot("07-size-after-wheel")
if !isRed(thick, 606, 300) { for _ in 0..<24 { turnWheel(-1) }; thick = shot("07-size-after-wheel") } // the wheel may be set to turn the other way
check("the wheel changes it", isRed(thick, 606, 300))
press("h"); move(601, 300); shot("07-size-highlighter")
press(esc); wait(0.4)

// Save, cancel
let count = savedFiles().count
openOverlay("opens again", "2", [.maskCommand, .maskShift])
drag(200, 200, 500, 400); press("s", .maskCommand); wait(1.2)
check("⌘S saves and closes", savedFiles().count == count + 1 && !isOpen(overlay))
openOverlay("and again", "2", [.maskCommand, .maskShift])
drag(200, 200, 500, 400)
move(532, 68); wait(0.8); shot("08-tip")
click(532, 374); shot("09-palette")
press(esc); check("Esc closes just the palette", isOpen(overlay))
press(esc); wait(0.4); check("Esc cancels", !isOpen(overlay))

// Click a window
if let w = windows("Google Chrome").max(by: { $0.frame.width < $1.frame.width })?.frame {
    openOverlay("overlay for a window", "2", [.maskCommand, .maskShift])
    move(w.midX, w.midY); wait(0.3); shot("09-window-pointed")
    click(w.midX, w.midY); shot("09-window-selected")
    let did = copied { press("c", .maskCommand) }; wait(0.8)
    let picture = did ? board.data(forType: .png).flatMap(NSBitmapImageRep.init(data:)) : nil
    check("a click takes the window", picture?.pixelsWide == Int(w.width) && picture?.pixelsHigh == Int(w.height), "\(picture?.pixelsWide ?? 0)x\(picture?.pixelsHigh ?? 0), the window is \(w)")
}

// Open the last one again, and change what's drawn on it
openOverlay("overlay for a box", "2", [.maskCommand, .maskShift])
drag(200, 200, 599, 499); press("r"); drag(300, 300, 400, 400); press("t"); click(450, 440)
for c in "map" { press(c) }
press(esc)
let didCopyBox = copied { press("c", .maskCommand) }; wait(0.8)
let withBox = didCopyBox ? board.data(forType: .png).flatMap(NSBitmapImageRep.init(data:)) : nil
openOverlay("⌃⌥Z opens it again", "z", [.maskControl, .maskAlternate])
move(700, 640); shot("09-again")
press("a"); press("v"); drag(300, 350, 360, 350); press(CGKeyCode(125)) // the arrow key moves it a pixel down
shot("09-again-box-moved")
doubleClick(462, 444); press("s") // while typing this is a letter, not a scrolling capture
check("a double-click opens a text again", isOpen(overlay)); shot("09-again-typing")
press(esc)
let didCopyAgain = copied { press("c", .maskCommand) }; wait(0.8)
let movedBox = didCopyAgain ? board.data(forType: .png).flatMap(NSBitmapImageRep.init(data:)) : nil
try? board.data(forType: .png)?.write(to: out.appendingPathComponent("09-again-result.png"))
check("its drawings can be moved", isRed(withBox, 100, 150) && isRed(movedBox, 160, 150) && !isRed(movedBox, 100, 150) && movedBox?.pixelsWide == 400, "\(movedBox?.pixelsWide ?? 0)x\(movedBox?.pixelsHigh ?? 0)")

// Color, text, ruler
openOverlay("⌃⇧C opens the color picker", "c", [.maskControl, .maskShift])
move(700, 105); shot("10-color")
let didPick = copied { click(700, 105) }
let want = before.colorAt(x: 700, y: 105)!.usingColorSpace(.sRGB)!
check("color picker", didPick && board.string(forType: .string)?.hasPrefix("#") == true, "\(board.string(forType: .string) ?? "nothing"), screen has \(String(format: "#%02X%02X%02X", Int(want.redComponent * 255 + 0.5), Int(want.greenComponent * 255 + 0.5), Int(want.blueComponent * 255 + 0.5)))")

openOverlay("⌃⇧T opens text mode", "t", [.maskControl, .maskShift])
let didRead = copied { drag(130, 130, 820, 360) }
let text = didRead ? board.string(forType: .string) ?? "" : ""
check("text from the screen", text.contains("Line 1"), text.replacingOccurrences(of: "\n", with: " | "))
wait(0.3); shot("11-text-copied"); memory("after reading text")

openOverlay("⌃⇧R opens the ruler", "r", [.maskControl, .maskShift])
move(700, 105); shot("12-ruler")
let didMeasure = copied { click(700, 105) }
check("ruler", didMeasure && (board.string(forType: .string) ?? "").range(of: #"^\d+ x \d+$"#, options: .regularExpression) != nil, board.string(forType: .string) ?? "")

// Scrolling capture
func turnPage(_ pixels: Int32) { CGEvent(scrollWheelEvent2Source: nil, units: .pixel, wheelCount: 1, wheel1: -pixels, wheel2: 0, wheel3: 0)?.post(tap: .cghidEventTap); wait(0.03) }
func turnPage(_ pixels: Int32, times: Int) { for _ in 0..<times { turnPage(pixels) } }
/// Selects an area, presses S, scrolls like a person would and finishes. Returns the picture.
@discardableResult func scroll(_ name: String, _ x1: Double, _ y1: Double, _ x2: Double, _ y2: Double, finish: CGKeyCode = enter, _ turn: () -> Void) -> NSBitmapImageRep? {
    openOverlay("overlay for \(name)", "2", [.maskCommand, .maskShift])
    drag(x1, y1, x2, y2)
    press("s")
    wait(1); shot("20-\(name)-start")
    turn()
    shot("20-\(name)-scrolled")
    press(finish)
    let took = until(20) { isOpen("Screenshot,") || isOpen(overlay) }
    guard isOpen("Screenshot,") else { check("scroll \(name)", false, "no editor"); shot("21-\(name)-failed"); press(esc); wait(0.5); return nil }
    wait(1.2); shot("21-\(name)-editor")
    check("editor is in front", inFront() == "Darkshot", inFront())
    if name == "a-bit-then-esc", let w = windows("Darkshot").first(where: { $0.name.hasPrefix("Screenshot,") })?.frame {
        press("n"); for dx in [-120.0, -40, 40] { click(w.midX + dx, w.midY) }
        move(w.midX, w.midY + 120); shot("21-\(name)-editor-steps-123")
        drag(w.midX - 40, w.midY, w.midX - 40, w.midY + 80)
        rightClick(w.midX - 120, w.midY); move(w.midX, w.midY + 120); shot("21-\(name)-editor-steps-1-erased-2-moved")
        press("i"); press("5"); click(w.midX + 120, w.midY); move(w.midX, w.midY + 120); shot("21-\(name)-editor-stamps")
    }
    let did = copied { press("c", .maskCommand) }
    wait(0.5)
    let tall = did ? board.data(forType: .png) : nil
    try? tall?.write(to: out.appendingPathComponent("22-\(name)-result.png"))
    let size = tall.flatMap(NSBitmapImageRep.init(data:))
    check("scroll \(name)", (size?.pixelsHigh ?? 0) > 900, "\(size?.pixelsWide ?? 0)x\(size?.pixelsHigh ?? 0), done after \(String(format: "%.1f", took ?? 0)) s")
    check("editor closes after copying", !isOpen("Screenshot,"))
    return size
}
if let w = windows("Google Chrome").max(by: { $0.frame.width < $1.frame.width })?.frame {
    func top() { move(w.midX, w.midY); click(w.midX, w.midY); press(CGKeyCode(115)); wait(1) } // Home
    func capture(_ name: String, finish: CGKeyCode = enter, _ turn: () -> Void) -> NSBitmapImageRep? { scroll(name, w.minX + 6, w.minY + 40, w.maxX - 6, w.maxY - 6, finish: finish, turn) }
    _ = capture("a-bit-then-esc", finish: esc) { turnPage(40, times: 30) }
    top()
    let whole = capture("chrome") { turnPage(40, times: 300) }
    top()
    let recovered = capture("too-fast") {
        turnPage(40, times: 20)
        turnPage(2500); wait(1); shot("20-too-fast-warning")
        for _ in 0..<60 { turnPage(-40) }
        wait(0.5); shot("20-too-fast-recovered")
        turnPage(40, times: 340)
    }
    if let whole, let recovered {
        let same = whole.pixelsHigh == recovered.pixelsHigh && whole.pixelsWide == recovered.pixelsWide, n = same ? different(whole, recovered, 0, 0) : -1
        check("too fast and back up gives the same picture", whole.pixelsHigh > 5000 && n == 0, "\(whole.pixelsHigh) and \(recovered.pixelsHigh), \(n) pixels differ")
    }
    press("z", [.maskControl, .maskAlternate])
    check("⌃⌥Z opens a scrolling capture in its window", until(10) { isOpen("Screenshot,") } != nil)
    wait(1); shot("22-again"); press(esc); wait(0.5)
    check("Esc closes the window", !isOpen("Screenshot,"))

    // Recording
    top()
    openOverlay("⌃⇧G opens recording", "g", [.maskControl, .maskShift])
    move(w.midX, w.midY); wait(0.3); shot("24-record-pick")
    let x = w.minX + 6, y = w.minY + 40
    drag(x, y, w.maxX - 7, w.maxY - 7)
    check("the recording bar shows", until(4) { isOpen("Darkshot recording") } != nil && !isOpen(overlay))
    let begin = Date()
    move(w.midX, w.midY); wait(1); shot("24-record-countdown")
    wait(3.2 - Date().timeIntervalSince(begin))
    turnPage(30, times: 60); shot("24-recording")
    wait(0.8)
    let end = shot("24-record-end"), length = Date().timeIntervalSince(begin) - 3 // a bit less in truth, because macOS needs a moment before the countdown
    let didRecord = copied { press("g", [.maskControl, .maskShift]) }
    wait(0.5); shot("24-recorded")
    check("the same keys stop it", didRecord && !isOpen("Darkshot recording"))
    if let gif = copiedGif(), let end {
        try? FileManager.default.copyItem(at: gif.file, to: out.appendingPathComponent("25-recording.gif"))
        check("the GIF is on the clipboard and in the folder", savedFiles().contains(gif.file.lastPathComponent), gif.file.path)
        check("the GIF is as big as the area", gif.last.pixelsWide == Int(w.width) - 12 && gif.last.pixelsHigh == Int(w.height) - 46, "\(gif.last.pixelsWide)x\(gif.last.pixelsHigh)")
        check("the GIF plays at the right speed", (length - 1.5...length + 0.5).contains(gif.seconds) && gif.frames >= 15, String(format: "%d frames, %.2f s of %.2f s", gif.frames, gif.seconds, length))
        let n = different(end, gif.last, Int(x), Int(y), tolerance: 40)
        check("the GIF ends like the screen did", n >= 0 && n < gif.last.pixelsWide * gif.last.pixelsHigh / 100, "\(n) pixels differ")
    } else { check("the GIF is on the clipboard", false, "\(board.types?.map(\.rawValue) ?? [])") }
    memory("after recording")

    let clipboard = board.changeCount, files = savedFiles().count
    func startRecording(_ what: String) {
        openOverlay(what, "2", [.maskCommand, .maskShift])
        drag(200, 200, 600, 500); press("r"); drag(300, 300, 400, 400); press("f")
        check("F starts a recording", until(4) { isOpen("Darkshot recording") } != nil && !isOpen(overlay))
    }
    startRecording("overlay to record from")
    wait(0.6); press("g", [.maskControl, .maskShift])
    check("stopping before it starts goes back", until(4) { isOpen(overlay) } != nil && !isOpen("Darkshot recording"))
    wait(0.5); shot("26-record-stopped-early"); press(esc); wait(0.5)
    startRecording("overlay to discard from")
    wait(4); shot("26-record-discard")
    if let bar = windows("Darkshot").first(where: { $0.name == "Darkshot recording" })?.frame { click(bar.maxX - 50, bar.midY) }
    check("Discard throws it away", until(4) { !isOpen("Darkshot recording") } != nil)
    wait(1); check("nothing was copied or saved", board.changeCount == clipboard && savedFiles().count == files && !isOpen(overlay))
}
openOverlay("overlay for nothing to scroll", "2", [.maskCommand, .maskShift])
drag(880, 120, 1010, 600); press("s"); wait(1); press(enter)
check("overlay comes back when nothing scrolls", until(15) { isOpen(overlay) } != nil); wait(0.5); shot("23-nothing-scrolled")
press(esc); wait(0.5)

memory("after scrolling")
wait(5); memory("a few seconds later")
log("ours: \(shell("sudo heap -sortBySize Darkshot 2>/dev/null | grep -E ' Darkshot *$' | head -14"))")
// Settings and menu
shell("pkill -x 'Google Chrome'"); wait(1)
openOverlay("overlay to open again later", "2", [.maskCommand, .maskShift])
drag(200, 200, 500, 400); _ = copied { press("c", .maskCommand) }; wait(0.8)
shell("open /Applications/Darkshot.app >/dev/null 2>&1")
check("opening the app again shows settings", until(6) { isOpen("Darkshot Settings") } != nil)
wait(1); shot("30-settings")
if let w = windows("Darkshot").first(where: { $0.name == "Darkshot Settings" })?.frame {
    check("settings is in the middle of the screen", abs(w.midX - 512) < 30, "\(w)")
    check("all of settings fits on the screen", w.maxY <= NSScreen.main!.frame.height, "\(w)")
    click(w.maxX - 80, w.minY + 139); shot("31-recording") // the box for "Open the last screenshot again"
    press("k", [.maskCommand, .maskControl]); wait(0.4); shot("32-recorded")
}
press(CGKeyCode(13), .maskCommand) // ⌘W
wait(0.5); check("⌘W closes settings", !isOpen("Darkshot Settings"))
openOverlay("the new hotkey works", "k", [.maskCommand, .maskControl]); press(esc); wait(0.4)
let icon = windows("Darkshot").first { $0.frame.minY == 0 && $0.frame.height < 40 }?.frame.midX ?? 774 // macOS 26 doesn't tell, but there it's here
click(icon, 15); wait(0.7); shot("33-menu")
click(icon + 26, 46); check("the menu takes a screenshot", until(4) { isOpen(overlay) } != nil); wait(0.4); shot("34-from-menu"); press(esc); wait(0.5)

for i in 1...4 {
    press("2", [.maskCommand, .maskShift]); _ = until(4) { isOpen(overlay) }; wait(0.4); press(esc); wait(1)
}
wait(5); memory("after opening it four more times")

// A second screen, in Retina
let pretend = Process()
pretend.executableURL = URL(fileURLWithPath: "/tmp/second-display")
try? pretend.run()
func displays() -> [String] { // NSScreen only notices new ones in a normal app
    var ids = [CGDirectDisplayID](repeating: 0, count: 8), n: UInt32 = 0
    CGGetActiveDisplayList(8, &ids, &n)
    return ids.prefix(Int(n)).map { id in "\(CGDisplayBounds(id)) pixels \(CGDisplayCopyDisplayMode(id)?.pixelWidth ?? 0)" }
}
if until(12, { displays().count == 2 }) == nil {
    check("second display", false, "\(displays())")
} else {
    wait(3)
    log("displays: \(displays())")
    var ids = [CGDirectDisplayID](repeating: 0, count: 8), n: UInt32 = 0
    CGGetActiveDisplayList(8, &ids, &n)
    let ox = ids.prefix(Int(n)).map { CGDisplayBounds($0).minX }.max()! // the pretend one is on the right, and the main one may have changed size
    shell("open -na 'Google Chrome' --args --no-first-run --no-default-browser-check --user-data-dir=/tmp/chrome2 --window-position=\(Int(ox) + 60),60 --window-size=1000,680 --app='file://\(page)' >/dev/null 2>&1 </dev/null")
    _ = until(25) { windows("Google Chrome").contains { $0.frame.minX >= ox } }
    wait(4); move(ox + 1200, 400); wait(0.5)
    func both(_ name: String) -> NSBitmapImageRep? { // one file per display
        shell("screencapture -x -C '\(out.path)/\(name)-main.png' '\(out.path)/\(name).png'")
        return (try? Data(contentsOf: out.appendingPathComponent(name + ".png"))).flatMap(NSBitmapImageRep.init(data:))
    }
    let before = both("40-retina-page")
    log("chrome: \(windows("Google Chrome").map { $0.frame }), picture \(before?.pixelsWide ?? 0)x\(before?.pixelsHigh ?? 0)")
    openOverlay("overlay with two displays", "2", [.maskCommand, .maskShift])
    check("one overlay per display", windows("Darkshot").filter { $0.name == overlay }.count == 2, "\(windows("Darkshot").map(\.frame))")
    move(ox + 400, 300); wait(0.3); _ = both("41-retina-overlay")
    drag(ox + 200, 160, ox + 600, 460); _ = both("42-retina-selected")
    let did = copied { press("c", .maskCommand) }; wait(0.6)
    let picture = did ? board.data(forType: .png).flatMap(NSBitmapImageRep.init(data:)) : nil
    check("copies at full Retina resolution", (picture?.pixelsWide ?? 0) >= 800 && (picture?.pixelsHigh ?? 0) >= 600 && picture?.size.width ?? 0 < 410, "\(picture?.pixelsWide ?? 0)x\(picture?.pixelsHigh ?? 0) pixels, shown at \(picture?.size ?? .zero)")
    if let before, let picture { let n = different(before, picture, 400, 320); check("Retina picture matches the screen", n == 0, "\(n) pixels differ") }

    // The screen on the right, with the mouse on the other one
    move(400, 300); wait(0.3)
    openOverlay("⌃⌥2 opens the overlay", "2", [.maskControl, .maskAlternate])
    move(420, 320); wait(0.3); _ = both("43-screen-2-selected") // the keyboard follows the mouse to the other screen
    let didScreen = copied { press(enter) }; wait(0.6)
    let whole = didScreen ? board.data(forType: .png).flatMap(NSBitmapImageRep.init(data:)) : nil
    let wide = ids.prefix(Int(n)).max { CGDisplayBounds($0).minX < CGDisplayBounds($1).minX }.flatMap { CGDisplayCopyDisplayMode($0)?.pixelWidth } ?? -1
    check("⌃⌥2 copies the whole screen on the right", whole?.pixelsWide == wide, "\(whole?.pixelsWide ?? 0)x\(whole?.pixelsHigh ?? 0), that screen is \(wide) wide")
    move(ox + 1200, 400); wait(0.3)

    openOverlay("again", "2", [.maskCommand, .maskShift])
    drag(ox + 120, 130, ox + 900, 640)
    press("a"); drag(ox + 640, 440, ox + 460, 320)
    press("n"); click(ox + 200, 270)
    press("t"); click(ox + 250, 560)
    for c in "a nasal map" where keys[c] != nil { press(c) }
    press(esc)
    press("b"); drag(ox + 450, 480, ox + 700, 520)
    _ = both("43-retina-drawn")
    _ = copied { press("c", [.maskCommand, .maskShift]) }
    if let path = board.string(forType: .string) { try? FileManager.default.copyItem(atPath: path, toPath: out.appendingPathComponent("44-retina-result.png").path) }

    openOverlay("ruler on Retina", "r", [.maskControl, .maskShift])
    move(ox + 700, 115); wait(0.3); _ = both("45-retina-ruler"); press(esc); wait(0.4)
    if let w = windows("Google Chrome").max(by: { $0.frame.minX < $1.frame.minX })?.frame {
        openOverlay("overlay for scrolling on Retina", "2", [.maskCommand, .maskShift])
        drag(w.minX + 6, w.minY + 40, w.maxX - 2, w.maxY - 6); _ = both("46-retina-area")
        press("s")
        wait(1)
        for i in 1...5 { turnPage(40, times: 70); _ = both("47-retina-scrolling-\(i)"); log("mouse \(CGEvent(source: nil)?.location ?? .zero), darkshot windows \(windows("Darkshot").map { "\($0.name) \($0.frame)" })") }
        press(enter)
        let took = until(20) { isOpen("Screenshot,") || isOpen(overlay) }
        wait(1); _ = both("48-retina-editor")
        check("scrolling on Retina", isOpen("Screenshot,") && inFront() == "Darkshot", String(format: "%.1f s, \(inFront()) in front", took ?? -1))
        let did = copied { press("c", .maskCommand) }; wait(0.6)
        let tall = did ? board.data(forType: .png) : nil
        try? tall?.write(to: out.appendingPathComponent("49-retina-scroll-result.png"))
        let size = tall.flatMap(NSBitmapImageRep.init(data:))
        check("Retina scroll result", (size?.pixelsHigh ?? 0) > 6000, "\(size?.pixelsWide ?? 0)x\(size?.pixelsHigh ?? 0)")
        wait(6); memory("a few seconds after a tall Retina capture")
        check("the app goes back to the menu bar", inFront() != "Darkshot", inFront())

        openOverlay("recording on Retina", "g", [.maskControl, .maskShift])
        drag(w.minX + 6, w.minY + 40, w.maxX - 7, w.maxY - 7)
        move(w.midX, w.midY); wait(3.5); turnPage(-40, times: 40); _ = both("50-retina-recording")
        let didRecord = copied { press("g", [.maskControl, .maskShift]) }; wait(0.5)
        if didRecord, let gif = copiedGif() {
            try? FileManager.default.copyItem(at: gif.file, to: out.appendingPathComponent("51-retina-recording.gif"))
            let high = Int((1280 * (w.height - 47) / (w.width - 13)).rounded())
            check("a big GIF is shrunk", gif.last.pixelsWide == 1280 && abs(gif.last.pixelsHigh - high) <= 1, "\(gif.last.pixelsWide)x\(gif.last.pixelsHigh), not 1280x\(high), \(gif.frames) frames")
            let edges = [(gif.last.pixelsWide - 1, gif.last.pixelsHigh / 2), (0, gif.last.pixelsHigh / 2), (400, gif.last.pixelsHigh - 1)].map { gif.last.colorAt(x: $0, y: $1)?.brightnessComponent ?? 0 }
            check("without a black edge", edges.allSatisfy { $0 > 0.6 }, "\(edges)")
        } else { check("the Retina GIF is on the clipboard", false, "\(board.types?.map(\.rawValue) ?? [])") }
    }
}
pretend.terminate()
wait(3)
openOverlay("works after the second display is gone", "2", [.maskCommand, .maskShift]); press(esc); wait(0.5)

log("memory: \(shell("ps -o rss= -p $(pgrep -x Darkshot) | awk '{print int($1/1024)\" MB\"}'"))")
check("still running", !shell("pgrep -x Darkshot").isEmpty)
check("no errors logged", !FileManager.default.fileExists(atPath: NSHomeDirectory() + "/Library/Logs/Darkshot.log"), shell("cat ~/Library/Logs/Darkshot.log 2>/dev/null"))
log(failures == 0 ? "ALL PASSED" : "\(failures) FAILED")
exit(failures == 0 ? 0 : 1)
