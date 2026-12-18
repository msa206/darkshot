import AppKit

/// Runs a capture from hotkey to result: opens the overlay, then copies, saves or reads what was chosen.
@MainActor
final class Capturer {
    private let settings: Settings
    private var overlay: Overlay?
    private var scrolling: Task<ScrollCapture.Outcome, Error>?
    private var isStarting = false
    private var editors: [Editor] = []

    /// macOS doesn't let Darkshot see the screen yet.
    var onMissingPermission: () -> Void = {}

    init(_ settings: Settings) { self.settings = settings }

    func start(_ mode: OverlayMode) {
        guard scrolling == nil, !isStarting else { return }
        if let overlay {
            if mode != .screenshot { overlay.setMode(mode) }
            overlay.takeKeyboard()
            return
        }
        guard CGPreflightScreenCaptureAccess() else { onMissingPermission(); return }
        isStarting = true
        Task {
            defer { isStarting = false }
            do {
                let overlay = Overlay(try await ScreenGrabber.takeAll(), mode: mode, ink: settings.ink)
                overlay.onFinish = { [weak self] shot, result in self?.finish(shot, result) }
                self.overlay = overlay
                overlay.show()
            } catch { report("Couldn't take the screenshot", error) }
        }
    }

    private func finish(_ shot: ScreenShot, _ result: OverlayResult) {
        if result.action == .scroll { scroll(shot, result.area); return }
        closeOverlay()
        deliver(shot.picture, shot.scale, result)
    }

    private func closeOverlay() {
        overlay?.close()
        overlay = nil
    }

    // MARK: What to do with it

    private func deliver(_ picture: PixelBuffer, _ scale: CGFloat, _ result: OverlayResult) {
        switch result.action {
        case .copy, .save, .copyPath: export(picture.composed(result.area, result.annotations), scale, result.action)
        case .grabText:
            Task {
                do {
                    let text = try await TextReader.read(picture.crop(result.area))
                    if text.isEmpty { Toast.show("No text found there"); return }
                    Output.copy(text: text)
                    Toast.show("Text copied", text.replacingOccurrences(of: "\n", with: " "))
                } catch { report("Couldn't read the text", error) }
            }
        case .pickColor, .measure:
            guard let value = result.value else { return }
            Output.copy(text: value)
            Toast.show("\(value) copied", swatch: RGB(hex: value))
        case .cancel, .scroll: break
        }
    }

    private func export(_ picture: PixelBuffer, _ scale: CGFloat, _ action: OverlayAction) {
        let now = Date(), folder = settings.folder, size = "\(picture.width) × \(picture.height)"
        Task {
            let png = await Task.detached(priority: .userInitiated) { picture.png(scale: scale) }.value
            if action == .copy {
                Output.copy(png: png)
                if !settings.saveEverything { Toast.show("Copied", size); return }
            }
            do {
                let file = try await Task.detached { try Output.save(png, to: folder, at: now) }.value
                if action == .copyPath {
                    Output.copy(text: Output.pasteable(file))
                    Toast.show("File path copied", file.path, file: file)
                } else {
                    Toast.show(action == .copy ? "Copied and saved" : "Saved", "\(size), \(file.lastPathComponent)", file: file)
                }
            } catch {
                report(action == .copy ? "Copied, but couldn't save the file" : "Couldn't save the file", error)
            }
        }
    }

    private func report(_ title: String, _ error: Error) {
        Log.write(error)
        Toast.show(title, error.localizedDescription, isProblem: true)
    }

    // MARK: Scrolling

    private func scroll(_ shot: ScreenShot, _ area: PxRect) {
        guard min(area.width, area.height) >= Int(40 * shot.scale) else {
            Toast.show("That's too small to scroll", "Select a bigger part of the window.", isProblem: true)
            return
        }
        overlay?.hide()

        // Three ways to count: the picture from its top left, AppKit from the bottom left of the main screen, and the mouse from its top left.
        // In whole points: with half ones, macOS resizes every picture a little, and then no two of them match.
        let s = shot.scale
        let left = (CGFloat(area.x) / s).rounded(.up), top = (CGFloat(area.y) / s).rounded(.up)
        let local = CGRect(x: left, y: top, width: (CGFloat(area.right) / s).rounded(.down) - left, height: (CGFloat(area.bottom) / s).rounded(.down) - top)
        let screen = shot.screen.frame, mainHeight = NSScreen.screens[0].frame.height
        let onDesktop = CGRect(x: screen.minX + local.minX, y: screen.maxY - local.maxY, width: local.width, height: local.height)
        pointInto(CGRect(x: onDesktop.minX, y: mainHeight - onDesktop.maxY, width: local.width, height: local.height))

        let hud = ScrollHud(area: onDesktop, screen: shot.screen) { [weak self] in self?.scrolling?.cancel() }
        let keys = [Hotkey(keyCode: 36, [], "↩"), Hotkey(keyCode: 53, [], "Esc")].map { key in
            HotkeyCenter.shared.register(key) { [weak self] in self?.scrolling?.cancel() }
        }
        let task = Task {
            try await Task.sleep(for: .milliseconds(120)) // the overlay needs a moment to disappear
            let grab = try await ScreenGrabber.repeated(shot.screen, local)
            return try await ScrollCapture(scale: s, grab: grab) { height, lost in Task { @MainActor in hud.update(height, lost: lost) } }.run()
        }
        scrolling = task
        Task {
            let result = await task.result
            hud.close()
            keys.forEach(HotkeyCenter.shared.unregister)
            scrolling = nil
            switch result {
            case .success(let outcome):
                guard let picture = outcome.picture else {
                    overlay?.show() // back to where it was, drawings included
                    Toast.show(outcome.note == nil ? "Nothing scrolled there" : "Couldn't follow the page", outcome.note ?? "Press S, scroll down inside the frame, then press Return.", isProblem: true)
                    return
                }
                closeOverlay()
                edit(picture, s)
                if let note = outcome.note { Toast.show("Scrolling capture", note, isProblem: true) }
            case .failure(let error):
                closeOverlay()
                report("The scrolling capture didn't work", error)
            }
        }
    }

    /// The mouse has to be over the page for scrolling to work. It goes a bit below the middle, because rows are taken from
    /// above it: what's highlighted under the mouse stays out of the picture.
    private func pointInto(_ area: CGRect) {
        guard let mouse = CGEvent(source: nil)?.location else { return }
        if area.contains(mouse) && mouse.y >= area.minY + area.height * 0.55 { return }
        CGWarpMouseCursorPosition(CGPoint(x: area.midX, y: area.minY + area.height * 0.62))
    }

    private func edit(_ picture: PixelBuffer, _ scale: CGFloat) {
        var editor: Editor?
        editor = Editor(picture, scale: scale, ink: settings.ink) { [weak self] result in
            self?.deliver(picture, scale, result)
            self?.editors.removeAll { $0 === editor }
            editor = nil
        }
        guard let editor else { return }
        editors.append(editor)
        AppWindows.show(editor.window)
    }
}
