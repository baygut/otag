import AppKit
import ApplicationServices

enum Actions {
    /// Marks our own events so the Esc watcher does not mistake them for the user's.
    static let signature: Int64 = 0x44495645
    private static let source = CGEventSource(stateID: .privateState)

    static func press(_ e: Element) -> String? {
        let mouseOnly: Set<String> = ["row", "cell", "image", "statictext", "heading"]
        if ["textfield", "textarea", "searchfield", "combobox"].contains(e.role) {
            if AXUIElementSetAttributeValue(e.ax, kAXFocusedAttribute as CFString, kCFBooleanTrue) == .success {
                return nil
            }
        } else if !mouseOnly.contains(e.role),
                  AXUIElementPerformAction(e.ax, kAXPressAction as CFString) == .success {
            return nil
        }
        return click(at: center(e))
    }

    static func center(_ e: Element) -> CGPoint { CGPoint(x: e.frame.midX, y: e.frame.midY) }

    @discardableResult
    static func click(at p: CGPoint, button: CGMouseButton = .left, count: Int = 1) -> String? {
        let down: CGEventType = button == .left ? .leftMouseDown : .rightMouseDown
        let up: CGEventType = button == .left ? .leftMouseUp : .rightMouseUp
        post(CGEvent(mouseEventSource: source, mouseType: .mouseMoved, mouseCursorPosition: p, mouseButton: button))
        for n in 1...count {
            for type in [down, up] {
                let event = CGEvent(mouseEventSource: source, mouseType: type, mouseCursorPosition: p, mouseButton: button)
                event?.setIntegerValueField(.mouseEventClickState, value: Int64(n))
                post(event)
                usleep(8_000)
            }
        }
        return nil
    }

    static func type(_ text: String) {
        // Key handlers such as Calculator's read only the first character of an event.
        let step = text.count <= 200 ? 1 : 16
        let units = Array(text.utf16)
        var i = 0
        while i < units.count {
            var end = min(i + step, units.count)
            // Never split a surrogate pair (emoji) across two events.
            if end < units.count, UTF16.isLeadSurrogate(units[end - 1]) { end += 1 }
            let chunk = Array(units[i..<end])
            for down in [true, false] {
                let event = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: down)
                event?.flags = []
                event?.keyboardSetUnicodeString(stringLength: chunk.count, unicodeString: chunk)
                post(event)
            }
            usleep(step == 1 ? 3_000 : 6_000)
            i = end
        }
    }

    static func replaceText(_ e: Element, with text: String) -> String? {
        if let problem = press(e) { return problem }
        usleep(40_000)
        _ = keys("cmd+a")
        usleep(20_000)
        type(text)
        return nil
    }

    private static let codes: [String: CGKeyCode] = [
        "a": 0, "s": 1, "d": 2, "f": 3, "h": 4, "g": 5, "z": 6, "x": 7, "c": 8, "v": 9, "b": 11,
        "q": 12, "w": 13, "e": 14, "r": 15, "y": 16, "t": 17, "1": 18, "2": 19, "3": 20, "4": 21,
        "6": 22, "5": 23, "=": 24, "9": 25, "7": 26, "-": 27, "8": 28, "0": 29, "]": 30, "o": 31,
        "u": 32, "[": 33, "i": 34, "p": 35, "return": 36, "enter": 36, "l": 37, "j": 38, "k": 40,
        ",": 43, "/": 44, "n": 45, "m": 46, ".": 47, "tab": 48, "space": 49, "delete": 51,
        "backspace": 51, "escape": 53, "esc": 53, "home": 115, "pageup": 116, "end": 119,
        "pagedown": 121, "left": 123, "right": 124, "down": 125, "up": 126,
    ]

    static func keys(_ combo: String) -> String? {
        var flags: CGEventFlags = []
        var code: CGKeyCode?
        for part in combo.lowercased().split(separator: "+").map({ $0.trimmingCharacters(in: .whitespaces) }) {
            switch part {
            case "cmd", "command": flags.insert(.maskCommand)
            case "shift": flags.insert(.maskShift)
            case "alt", "option", "opt": flags.insert(.maskAlternate)
            case "ctrl", "control": flags.insert(.maskControl)
            default: code = codes[part]
            }
        }
        guard let code else { return "unknown key \(combo)" }
        for down in [true, false] {
            let event = CGEvent(keyboardEventSource: source, virtualKey: code, keyDown: down)
            event?.flags = flags
            post(event)
            usleep(8_000)
        }
        return nil
    }

    static func scroll(_ direction: String, pages: Int, over frame: CGRect?) {
        // The wheel acts on whatever is under the pointer, so go there and come back.
        let before = CGEvent(source: nil)?.location
        func move(to p: CGPoint) {
            post(CGEvent(mouseEventSource: source, mouseType: .mouseMoved, mouseCursorPosition: p, mouseButton: .left))
        }
        if let frame {
            move(to: CGPoint(x: frame.midX, y: frame.midY))
            usleep(30_000)
        }
        defer {
            if frame != nil, let before {
                usleep(60_000)
                move(to: before)
            }
        }
        let sign: Int32 = direction == "up" ? 1 : -1
        for _ in 0..<(max(1, min(pages, 10)) * 8) {
            post(CGEvent(scrollWheelEvent2Source: source, units: .pixel, wheelCount: 1,
                         wheel1: sign * 60, wheel2: 0, wheel3: 0))
            usleep(6_000)
        }
    }

    /// Pauses or resumes whatever macOS shows as now playing, also in a background tab. This is a private
    /// framework; unlike the keyboard's media key it tells pause from play, so asking twice is harmless.
    static func media(play: Bool) -> String? {
        typealias Send = @convention(c) (UInt32, CFDictionary?) -> Bool
        guard let library = dlopen("/System/Library/PrivateFrameworks/MediaRemote.framework/MediaRemote", RTLD_NOW),
              let symbol = dlsym(library, "MRMediaRemoteSendCommand"),
              unsafeBitCast(symbol, to: Send.self)(play ? 0 : 1, nil) else { return "media control is not available" }
        return nil
    }

    static func open(_ arguments: [String]) -> String? {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/open")
        p.arguments = arguments
        p.standardError = FileHandle.nullDevice
        do { try p.run() } catch { return "\(error)" }
        p.waitUntilExit()
        return p.terminationStatus == 0 ? nil : "could not open \(arguments.last ?? "")"
    }

    private static func post(_ event: CGEvent?) {
        event?.setIntegerValueField(.eventSourceUserData, value: signature)
        event?.post(tap: .cghidEventTap)
    }
}
