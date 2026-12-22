import SwiftUI

struct SettingsView: View {
    @ObservedObject var settings: Settings
    /// A box is waiting for keys, so the hotkeys should let go of them.
    let onRecording: (Bool) -> Void

    var body: some View {
        Form {
            Section {
                row("Take a screenshot", $settings.screenshotKey, $settings.screenshotKey2)
                row("Open the last screenshot again", $settings.reopenKey)
                row("Copy text from the screen", $settings.grabTextKey)
                row("Pick a color", $settings.pickColorKey)
                row("Ruler", $settings.rulerKey)
                LabeledContent {
                    HotkeyField(hotkey: $settings.recordKey, onRecording: onRecording, onTaken: release)
                } label: {
                    Text("Record a GIF")
                    Text("The same keys stop it.")
                }
                LabeledContent {
                    HotkeyField(hotkey: $settings.screenKey, numbers: NSScreen.screens.count, onRecording: onRecording, onTaken: release)
                } label: {
                    Text("Take a screenshot of one screen")
                    Text("Opens with that screen selected. 1 is the one on the left.")
                }
            } header: {
                Text("Hotkeys")
            } footer: {
                Text("Click a box, then press the new keys. Delete clears it.").foregroundStyle(.secondary)
            }

            Section("Saving") {
                LabeledContent {
                    Button("Change…", action: pickFolder)
                    Button("Open") { Self.open(settings.folder) }
                } label: {
                    Text("Save folder")
                    Text((settings.folder.path as NSString).abbreviatingWithTildeInPath).truncationMode(.middle).lineLimit(1)
                }
                Toggle(isOn: $settings.saveEverything) {
                    Text("Save every screenshot")
                    Text("Copying also puts a file in the folder. When this is off, only Save does. GIFs are always saved.")
                }
            }

            Section("Drawing") {
                LabeledContent {
                    HStack(spacing: 6) {
                        ForEach(Theme.inks, id: \.color) { ink in
                            Button { settings.ink = ink.color } label: {
                                Circle().fill(Color(ink.color.nsColor)).frame(width: 18, height: 18)
                                    .overlay(Circle().strokeBorder(.secondary.opacity(0.5)))
                                    .padding(3)
                                    .overlay(Circle().strokeBorder(.primary, lineWidth: settings.ink == ink.color ? 2 : 0))
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(ink.name)
                        }
                        ColorPicker("Another color", selection: otherColor, supportsOpacity: false).labelsHidden()
                    }
                } label: {
                    Text("Default color")
                    Text("For arrows, boxes and text")
                }
            }

            Section {
                Toggle("Start at login", isOn: Binding { settings.startsAtLogin } set: { settings.startsAtLogin = $0 })
            }
        }
        .formStyle(.grouped)
        .frame(width: 600)
        .fixedSize(horizontal: false, vertical: true)
    }

    private func row(_ label: String, _ hotkeys: Binding<Hotkey?>...) -> some View {
        LabeledContent(label) {
            HStack { ForEach(hotkeys.indices, id: \.self) { HotkeyField(hotkey: hotkeys[$0], onRecording: onRecording, onTaken: release) } }
        }
    }

    /// The same keys can't do two things, so the old owner gives them up.
    private func release(_ taken: [Hotkey]) {
        for path in [\Settings.screenshotKey, \.screenshotKey2, \.reopenKey, \.grabTextKey, \.pickColorKey, \.rulerKey, \.recordKey] where settings[keyPath: path].map({ taken.contains($0) }) == true {
            settings[keyPath: path] = nil
        }
        if settings.screenKey?.numbered(NSScreen.screens.count).contains(where: { taken.contains($0) }) == true { settings.screenKey = nil }
    }

    private var otherColor: Binding<Color> {
        Binding { Color(settings.ink.nsColor) } set: { picked in
            guard let c = NSColor(picked).usingColorSpace(.sRGB) else { return }
            settings.ink = RGB(UInt32(c.redComponent * 255 + 0.5) << 16 | UInt32(c.greenComponent * 255 + 0.5) << 8 | UInt32(c.blueComponent * 255 + 0.5))
        }
    }

    private func pickFolder() {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        panel.directoryURL = settings.folder
        panel.prompt = "Choose"
        panel.message = "Where should screenshots go?"
        if panel.runModal() == .OK, let url = panel.url { settings.folder = url }
    }

    static func open(_ folder: URL) {
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        NSWorkspace.shared.open(folder)
    }
}

/// Shows a hotkey. Click it and press the new keys to change it, or Delete to clear it.
private struct HotkeyField: View {
    @Binding var hotkey: Hotkey?
    /// Above 0 for the screens: it takes a number key, and stands for that many hotkeys, the same keys with 1, 2, 3 and so on.
    var numbers = 0
    let onRecording: (Bool) -> Void
    /// Every hotkey it stands for now.
    let onTaken: ([Hotkey]) -> Void

    @State private var monitor: Any?
    @State private var prompt: String?

    var body: some View {
        Button { monitor == nil ? start() : stop() } label: {
            Text(prompt ?? hotkey.map { numbers > 0 ? $0.numberedDisplay(numbers) : $0.display } ?? "None")
                .foregroundStyle(monitor != nil ? Color.accentColor : hotkey == nil ? .secondary : .primary)
                .frame(minWidth: 84)
        }
        .onDisappear(perform: stop)
    }

    private func start() {
        onRecording(true)
        prompt = "Press keys"
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .leftMouseDown]) { event in
            guard event.type == .keyDown else { stop(); return event } // clicked somewhere else
            let pressed = Hotkey(event), isPlain = pressed.flags.isEmpty
            if isPlain && event.keyCode == 53 { stop() }
            else if isPlain && (event.keyCode == 51 || event.keyCode == 117) { hotkey = nil; stop() }
            else if numbers > 0 && !pressed.isNumber { prompt = "Press a number too" }
            else if pressed.isAllowed {
                let first = numbers > 0 ? pressed.numbered(1)[0] : pressed // any number will do: it's kept as the one for the first screen
                onTaken(numbers > 0 ? first.numbered(numbers) : [first])
                hotkey = first
                stop()
            }
            else { prompt = "Add ⌃ or ⌘" }
            return nil
        }
    }

    private func stop() {
        guard let monitor else { return }
        NSEvent.removeMonitor(monitor)
        (self.monitor, prompt) = (nil, nil)
        onRecording(false)
    }
}

/// Shown until macOS lets Darkshot see the screen.
struct PermissionView: View {
    let onAsk: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 14) {
                Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 56, height: 56)
                Text("Darkshot needs to see your screen").font(.title2.bold())
            }
            Text("macOS asks you once. Click the button, turn on Darkshot under **Screen & System Audio Recording**, then choose **Quit & Reopen**.")
            Text("Pictures stay on this Mac. Darkshot never sends anything anywhere.").foregroundStyle(.secondary)
            HStack {
                Spacer()
                Button("Open System Settings", action: onAsk).keyboardShortcut(.defaultAction).controlSize(.large)
            }
        }
        .padding(24)
        .frame(width: 460)
    }
}
