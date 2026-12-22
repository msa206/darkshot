import AppKit

/// Runs a capture from hotkey to result: opens the overlay, then copies, saves or reads what was chosen.
@MainActor
final class Capturer {
    private let settings: Settings
    private var overlay: Overlay?
    private var scrolling: Task<ScrollCapture.Outcome, Error>?
    private var recording: Task<GifRecorder.Outcome?, Error>?
    /// Nobody wants the recording that's going on.
    private var isDiscarded = false
    private var last: LastShot?
    private var isStarting = false
    private var editors: [Editor] = []

    /// macOS doesn't let Darkshot see the screen yet.
    var onMissingPermission: () -> Void = {}

    init(_ settings: Settings) { self.settings = settings }

    /// - Parameter number: A screen to select all of, counted from the left and starting at 1.
    func start(_ mode: OverlayMode, onScreen number: Int? = nil) {
        guard scrolling == nil, !isStarting, !stopRecording() else { return }
        if let overlay {
            if let number { overlay.selectScreen(number); return }
            if mode != .screenshot { overlay.setMode(mode) }
            overlay.takeKeyboard()
            return
        }
        guard CGPreflightScreenCaptureAccess() else { onMissingPermission(); return }
        isStarting = true
        Task {
            defer { isStarting = false }
            do {
                let overlay = makeOverlay(try await ScreenGrabber.takeAll(), mode)
                overlay.show()
                if let number { overlay.selectScreen(number) }
            } catch { report("Couldn't take the screenshot", error) }
        }
    }

    private func makeOverlay(_ shots: [ScreenShot], _ mode: OverlayMode) -> Overlay {
        let overlay = Overlay(shots, mode: mode, ink: settings.ink)
        overlay.onFinish = { [weak self] shot, result in self?.finish(shot, result) }
        self.overlay = overlay
        return overlay
    }

    var canReopen: Bool { last != nil }

    /// Brings back the last finished screenshot the way it was, to change it and copy it again.
    func reopen() {
        guard scrolling == nil, !isStarting, !stopRecording() else { return }
        if let overlay, overlay.hasSelection { overlay.takeKeyboard(); return } // busy with another one
        closeOverlay()
        guard let last else {
            Toast.show("No screenshot to open yet", "Darkshot remembers the last one you copied or saved until you quit.")
            return
        }
        if let shot = last.onScreen() {
            let overlay = makeOverlay([shot], .screenshot)
            overlay.screens[0].view.restore(last.area, last.items)
            overlay.show()
        } else if let picture = last.picture {
            let corner = CGVector(dx: -last.area.x, dy: -last.area.y)
            edit(last.area == picture.bounds ? picture : picture.crop(last.area), last.scale, last.items.map { $0.moved(by: corner) })
        }
    }

    var isRecording: Bool { recording != nil }

    /// Any of our hotkeys ends a recording, so nobody has to remember which one started it. Return and Esc go to the app
    /// that's being recorded.
    /// - Returns: whether there was one to stop.
    @discardableResult
    func stopRecording() -> Bool {
        recording?.cancel()
        return isRecording
    }

    private func finish(_ shot: ScreenShot, _ result: OverlayResult) {
        if result.action == .scroll { scroll(shot, result.area); return }
        if result.action == .record { record(shot, result.area); return }
        closeOverlay()
        deliver(shot.picture, shot.scale, result, from: shot)
    }

    private func closeOverlay() {
        overlay?.close()
        overlay = nil
    }

    // MARK: What to do with it

    /// - Parameter shot: where the picture was taken, or nil when it's in a window of its own.
    private func deliver(_ picture: PixelBuffer, _ scale: CGFloat, _ result: OverlayResult, from shot: ScreenShot? = nil) {
        switch result.action {
        case .copy, .save, .copyPath:
            let last = LastShot(picture, scale: scale, area: result.area, items: result.annotations, from: shot)
            self.last = last
            let finished = picture.composed(result.area, result.annotations)
            Task {
                await export(finished, scale, result.action)
                await last.pack()
            }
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
        case .cancel, .scroll, .record: break
        }
    }

    private func export(_ picture: PixelBuffer, _ scale: CGFloat, _ action: OverlayAction) async {
        let now = Date(), folder = settings.folder, size = "\(picture.width) × \(picture.height)"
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

    /// A GIF is always a file: that's what you paste, because a picture on the clipboard can't move.
    private func export(_ gif: GifRecorder.Outcome) async {
        let now = Date(), folder = settings.folder
        do {
            let (file, problem) = try await Task.detached { () -> (URL, Error?) in
                do { return (try Output.save(gif.gif, to: folder, at: now, extension: "gif"), nil) } catch {
                    let spare = FileManager.default.temporaryDirectory.appendingPathComponent("Darkshot", isDirectory: true)
                    return (try Output.save(gif.gif, to: spare, at: now, extension: "gif"), error) // it can't be recorded again
                }
            }.value
            Output.copy(file: file)
            if let problem {
                Log.write(problem)
                Toast.show("GIF copied, but it couldn't be saved in your folder", "\(problem.localizedDescription) It's here for now: \(file.path)", file: file, isProblem: true)
            } else {
                let about = gif.note ?? "\(gif.width) × \(gif.height), \(String(format: "%.1f", gif.length)) s, \(RecordHud.sizeText(gif.gif.count))"
                Toast.show("GIF copied and saved", "\(about)\n\(file.lastPathComponent)", file: file, isProblem: gif.note != nil)
            }
        } catch { report("Couldn't save the GIF", error) }
    }

    private func report(_ title: String, _ error: Error) {
        Log.write(error)
        Toast.show(title, error.localizedDescription, isProblem: true)
    }

    /// Where the selection is, in whole points: from the top left of its screen, and on the desktop, where AppKit counts
    /// from the bottom left of the main screen. With half points, macOS resizes every picture a little, and then no two of
    /// them match.
    private func place(_ area: PxRect, in shot: ScreenShot) -> (local: CGRect, desktop: CGRect) {
        let s = shot.scale, screen = shot.screen.frame
        let left = (CGFloat(area.x) / s).rounded(.up), top = (CGFloat(area.y) / s).rounded(.up)
        let local = CGRect(x: left, y: top, width: (CGFloat(area.right) / s).rounded(.down) - left, height: (CGFloat(area.bottom) / s).rounded(.down) - top)
        return (local, CGRect(x: screen.minX + local.minX, y: screen.maxY - local.maxY, width: local.width, height: local.height))
    }

    // MARK: Recording

    private func record(_ shot: ScreenShot, _ area: PxRect) {
        guard min(area.width, area.height) >= Int(20 * shot.scale) else {
            Toast.show("That's too small to record", "Select a bigger area.", isProblem: true)
            return
        }
        let wasScreenshot = overlay?.mode == .screenshot
        overlay?.hide()
        let (local, onDesktop) = place(area, in: shot)
        let size = GifRecorder.size(for: PxRect(x: 0, y: 0, width: Int(local.width * shot.scale), height: Int(local.height * shot.scale)))

        isDiscarded = false
        let hud = RecordHud(area: onDesktop, screen: shot.screen, keys: (settings.recordKey ?? settings.screenshotKey)?.display) { [weak self] in
            self?.stopRecording()
        } discard: { [weak self] in
            self?.isDiscarded = true
            self?.stopRecording()
        }
        let task = Task { () -> GifRecorder.Outcome? in
            let film = try await ScreenGrabber.film(shot.screen, local, width: size.width, height: size.height) // already, so it doesn't start late
            defer { film.stop() }
            for left in [3, 2, 1] {
                hud.countDown(left)
                do { try await Task.sleep(for: .seconds(1)) } catch { return nil } // stopped before it started
            }
            closeOverlay() // it holds a picture of every screen
            let recorder = GifRecorder(width: size.width, height: size.height) { try film.next() } onProgress: { time, bytes in
                Task { @MainActor in hud.update(time, bytes) }
            }
            return try await recorder.run()
        }
        recording = task
        Task {
            let result = await task.result
            hud.close()
            recording = nil
            switch result {
            case .success(nil) where wasScreenshot: overlay?.show() // back to where it was, drawings included
            case .success(let gif):
                closeOverlay()
                if let gif, !isDiscarded { await export(gif) }
            case .failure(let error):
                closeOverlay()
                report("The recording didn't work", error)
            }
        }
    }

    // MARK: Scrolling

    private func scroll(_ shot: ScreenShot, _ area: PxRect) {
        guard min(area.width, area.height) >= Int(40 * shot.scale) else {
            Toast.show("That's too small to scroll", "Select a bigger part of the window.", isProblem: true)
            return
        }
        overlay?.hide()

        let s = shot.scale, (local, onDesktop) = place(area, in: shot)
        // The mouse counts from the top left of the main screen.
        pointInto(CGRect(x: onDesktop.minX, y: NSScreen.screens[0].frame.height - onDesktop.maxY, width: local.width, height: local.height))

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

    private func edit(_ picture: PixelBuffer, _ scale: CGFloat, _ items: [Annotation] = []) {
        var editor: Editor?
        editor = Editor(picture, scale: scale, ink: settings.ink, items: items) { [weak self] result in
            self?.deliver(picture, scale, result)
            self?.editors.removeAll { $0 === editor }
            editor = nil
        }
        guard let editor else { return }
        editors.append(editor)
        AppWindows.show(editor.window)
    }
}
