import AppKit
import Carbon.HIToolbox

/// A key with modifiers, like ⌃⇧Z.
struct Hotkey: Equatable, Codable {
    let keyCode: UInt32
    /// NSEvent modifier flags, only ⌃⌥⇧⌘.
    let modifiers: UInt
    /// What's printed on the key.
    let name: String

    init(keyCode: Int, _ modifiers: NSEvent.ModifierFlags, _ name: String) {
        (self.keyCode, self.modifiers, self.name) = (UInt32(keyCode), modifiers.intersection(Self.relevant).rawValue, name)
    }

    /// The keys that were just pressed.
    init(_ event: NSEvent) {
        let special: [Int: String] = [
            kVK_Space: "Space", kVK_Return: "↩", kVK_Tab: "⇥", kVK_Delete: "⌫", kVK_ForwardDelete: "⌦", kVK_Escape: "Esc",
            kVK_LeftArrow: "←", kVK_RightArrow: "→", kVK_UpArrow: "↑", kVK_DownArrow: "↓", kVK_Home: "↖", kVK_End: "↘", kVK_PageUp: "⇞", kVK_PageDown: "⇟",
            kVK_F1: "F1", kVK_F2: "F2", kVK_F3: "F3", kVK_F4: "F4", kVK_F5: "F5", kVK_F6: "F6", kVK_F7: "F7", kVK_F8: "F8", kVK_F9: "F9", kVK_F10: "F10",
            kVK_F11: "F11", kVK_F12: "F12", kVK_F13: "F13", kVK_F14: "F14", kVK_F15: "F15", kVK_F16: "F16", kVK_F17: "F17", kVK_F18: "F18", kVK_F19: "F19", kVK_F20: "F20",
        ]
        let code = Int(event.keyCode)
        // Without modifiers, so that ⇧2 is called 2 and not @.
        let name = special[code] ?? event.characters(byApplyingModifiers: [])?.uppercased() ?? "Key \(code)"
        self.init(keyCode: code, event.modifierFlags, name)
    }

    private static let relevant: NSEvent.ModifierFlags = [.control, .option, .shift, .command]
    var flags: NSEvent.ModifierFlags { NSEvent.ModifierFlags(rawValue: modifiers) }

    /// Needs ⌃ or ⌘, unless it's a function key: anything else is something you'd type.
    var isAllowed: Bool { flags.contains(.command) || flags.contains(.control) || name.hasPrefix("F") && name.count > 1 }

    var display: String {
        (flags.contains(.control) ? "⌃" : "") + (flags.contains(.option) ? "⌥" : "") + (flags.contains(.shift) ? "⇧" : "") + (flags.contains(.command) ? "⌘" : "") + name
    }

    /// The number keys 1 to 9. Their codes aren't in order.
    static let numberKeys = [kVK_ANSI_1, kVK_ANSI_2, kVK_ANSI_3, kVK_ANSI_4, kVK_ANSI_5, kVK_ANSI_6, kVK_ANSI_7, kVK_ANSI_8, kVK_ANSI_9]

    /// A number key, on the top row or the keypad.
    var isNumber: Bool {
        (Self.numberKeys + [kVK_ANSI_0, kVK_ANSI_Keypad0, kVK_ANSI_Keypad1, kVK_ANSI_Keypad2, kVK_ANSI_Keypad3, kVK_ANSI_Keypad4,
                            kVK_ANSI_Keypad5, kVK_ANSI_Keypad6, kVK_ANSI_Keypad7, kVK_ANSI_Keypad8, kVK_ANSI_Keypad9]).contains(Int(keyCode))
    }

    /// When this is the hotkey of the first screen, the hotkeys of all of them: the same modifiers with 1, 2, 3 and so on.
    /// Never more than 9.
    func numbered(_ count: Int) -> [Hotkey] {
        (1...min(max(count, 1), 9)).map { Hotkey(keyCode: Self.numberKeys[$0 - 1], flags, "\($0)") }
    }

    /// For the screen, when `numbered`: "⌃⌥1 to 3".
    func numberedDisplay(_ count: Int) -> String {
        let count = min(max(count, 1), 9)
        return numbered(1)[0].display + (count == 1 ? "" : count == 2 ? " or 2" : " to \(count)")
    }

    fileprivate var carbonModifiers: UInt32 {
        var result = 0
        if flags.contains(.command) { result |= cmdKey }
        if flags.contains(.shift) { result |= shiftKey }
        if flags.contains(.option) { result |= optionKey }
        if flags.contains(.control) { result |= controlKey }
        return UInt32(result)
    }
}

/// Global hotkeys. This is the old Carbon way, and still the only one that doesn't need a permission.
@MainActor
final class HotkeyCenter {
    static let shared = HotkeyCenter()

    private var registered: [UInt32: (ref: EventHotKeyRef, run: () -> Void)] = [:]
    private var nextID: UInt32 = 1

    private init() {
        var kind = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ in
            var id = EventHotKeyID()
            GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil, MemoryLayout<EventHotKeyID>.size, nil, &id)
            MainActor.assumeIsolated { HotkeyCenter.shared.registered[id.id]?.run() }
            return noErr
        }, 1, &kind, nil, nil)
    }

    /// Returns a number to unregister it with, or nil when macOS refuses.
    @discardableResult
    func register(_ hotkey: Hotkey, _ run: @escaping () -> Void) -> UInt32? {
        var ref: EventHotKeyRef?
        let id = nextID
        nextID += 1
        let status = RegisterEventHotKey(hotkey.keyCode, hotkey.carbonModifiers, EventHotKeyID(signature: 0x4453_4854, id: id), GetApplicationEventTarget(), 0, &ref)
        guard status == noErr, let ref else { return nil }
        registered[id] = (ref, run)
        return id
    }

    func unregister(_ id: UInt32?) {
        guard let id, let hotkey = registered.removeValue(forKey: id) else { return }
        UnregisterEventHotKey(hotkey.ref)
    }
}
