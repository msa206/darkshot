import AppKit
import Carbon.HIToolbox
import ServiceManagement

/// What the Settings window edits. Every change is saved right away.
@MainActor
final class Settings: ObservableObject {
    private let store: UserDefaults

    @Published var screenshotKey: Hotkey? { didSet { save(screenshotKey, "screenshotKey") } }
    /// A second key for the same thing.
    @Published var screenshotKey2: Hotkey? { didSet { save(screenshotKey2, "screenshotKey2") } }
    /// Opens the last screenshot again, to change it.
    @Published var reopenKey: Hotkey? { didSet { save(reopenKey, "reopenKey") } }
    @Published var grabTextKey: Hotkey? { didSet { save(grabTextKey, "grabTextKey") } }
    @Published var pickColorKey: Hotkey? { didSet { save(pickColorKey, "pickColorKey") } }
    @Published var rulerKey: Hotkey? { didSet { save(rulerKey, "rulerKey") } }
    /// Starts recording a GIF, and stops it.
    @Published var recordKey: Hotkey? { didSet { save(recordKey, "recordKey") } }
    /// Opens a screenshot with the screen on the left already selected. The next screen is the same keys with 2, and so on.
    @Published var screenKey: Hotkey? { didSet { save(screenKey, "screenKey") } }

    @Published var folder: URL { didSet { store.set(folder.path, forKey: "folder") } }
    /// Also save a file when a screenshot is only copied.
    @Published var saveEverything: Bool { didSet { store.set(saveEverything, forKey: "saveEverything") } }
    /// The color that arrows, boxes and text start with.
    @Published var ink: RGB { didSet { store.set(ink.hex, forKey: "ink") } }

    init(store: UserDefaults = .standard) {
        self.store = store
        // ⌘⇧2 sits next to the Mac's own ⌘⇧3, 4 and 5. ⌃⇧Z is in the same spot as Win+Shift+Z on Windows.
        screenshotKey = Self.hotkey(store, "screenshotKey", Hotkey(keyCode: kVK_ANSI_2, [.command, .shift], "2"))
        screenshotKey2 = Self.hotkey(store, "screenshotKey2", Hotkey(keyCode: kVK_ANSI_Z, [.control, .shift], "Z"))
        reopenKey = Self.hotkey(store, "reopenKey", Hotkey(keyCode: kVK_ANSI_Z, [.control, .option], "Z"))
        grabTextKey = Self.hotkey(store, "grabTextKey", Hotkey(keyCode: kVK_ANSI_T, [.control, .shift], "T"))
        pickColorKey = Self.hotkey(store, "pickColorKey", Hotkey(keyCode: kVK_ANSI_C, [.control, .shift], "C"))
        rulerKey = Self.hotkey(store, "rulerKey", Hotkey(keyCode: kVK_ANSI_R, [.control, .shift], "R"))
        recordKey = Self.hotkey(store, "recordKey", Hotkey(keyCode: kVK_ANSI_G, [.control, .shift], "G"))
        screenKey = Self.hotkey(store, "screenKey", Hotkey(keyCode: kVK_ANSI_1, [.control, .option], "1"))
        folder = store.string(forKey: "folder").map { URL(fileURLWithPath: $0, isDirectory: true) } ?? Self.defaultFolder
        saveEverything = store.object(forKey: "saveEverything") as? Bool ?? true
        ink = store.string(forKey: "ink").flatMap(RGB.init(hex:)) ?? Theme.inks[0].color
    }

    static let defaultFolder = FileManager.default.urls(for: .picturesDirectory, in: .userDomainMask)[0].appendingPathComponent("Screenshots", isDirectory: true)

    /// Not set yet means the default, and cleared by the user is saved as empty.
    private static func hotkey(_ store: UserDefaults, _ name: String, _ standard: Hotkey) -> Hotkey? {
        guard let data = store.data(forKey: name) else { return standard }
        return try? JSONDecoder().decode(Hotkey.self, from: data)
    }

    private func save(_ hotkey: Hotkey?, _ name: String) {
        store.set(hotkey.flatMap { try? JSONEncoder().encode($0) } ?? Data(), forKey: name)
    }

    /// macOS keeps this one itself, under Login Items in System Settings.
    var startsAtLogin: Bool {
        get { SMAppService.mainApp.status == .enabled }
        set {
            objectWillChange.send()
            do { if newValue { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() } } catch { Log.write(error) }
        }
    }

    var isFirstRun: Bool {
        get { !store.bool(forKey: "hasRun") }
        set { store.set(!newValue, forKey: "hasRun") }
    }
}
