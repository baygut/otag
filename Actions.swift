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

    static func center(_ e: Element) -> CGPoint { let p = Screen.place(of: e); return CGPoint(x: p.midX, y: p.midY) }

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

    /// Takes hold of what is at one point and lets it go at another, at a hand's pace: apps only notice a drag
    /// that starts slowly, passes over things and rests a moment before it ends.
    static func drag(from a: CGPoint, to b: CGPoint) {
        let before = CGEvent(source: nil)?.location
        func send(_ type: CGEventType, _ p: CGPoint) {
            let event = CGEvent(mouseEventSource: source, mouseType: type, mouseCursorPosition: p, mouseButton: .left)
            event?.setIntegerValueField(.mouseEventClickState, value: 1)
            post(event)
        }
        send(.mouseMoved, a)
        usleep(60_000)
        send(.leftMouseDown, a)
        usleep(160_000)
        let length = max(1, hypot(b.x - a.x, b.y - a.y)), steps = 34
        for i in 1...4 { send(.leftMouseDragged, CGPoint(x: a.x + (b.x - a.x) / length * Double(i) * 2, y: a.y + (b.y - a.y) / length * Double(i) * 2)); usleep(18_000) }
        for i in 1...steps {
            let t = Double(i) / Double(steps), eased = t * t * (3 - 2 * t)
            send(.leftMouseDragged, CGPoint(x: a.x + (b.x - a.x) * eased, y: a.y + (b.y - a.y) * eased))
            usleep(16_000)
        }
        for i in 0..<6 { send(.leftMouseDragged, CGPoint(x: b.x + (i % 2 == 0 ? 1 : 0), y: b.y)); usleep(40_000) }
        send(.leftMouseDragged, b)
        usleep(60_000)
        send(.leftMouseUp, b)
        if let before { usleep(120_000); point(to: before) }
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

    /// Puts a picture into the box that has the focus, the way every chat takes one: by pasting it. What the
    /// user had copied comes back afterwards.
    static func paste(picture png: Data) -> String? {
        let board = NSPasteboard.general
        let before = (board.pasteboardItems ?? []).map { item -> NSPasteboardItem in
            let copy = NSPasteboardItem()
            for type in item.types { if let data = item.data(forType: type) { copy.setData(data, forType: type) } }
            return copy
        }
        copy(picture: png)
        let ours = board.changeCount
        usleep(80_000)
        if let problem = keys("cmd+v") { return problem }
        // Web apps fetch it a moment later.
        usleep(1_800_000)
        if board.changeCount == ours { board.clearContents(); if !before.isEmpty { board.writeObjects(before) } }
        return nil
    }

    static func copy(picture png: Data) {
        let item = NSPasteboardItem()
        item.setData(png, forType: .png)
        if let tiff = NSBitmapImageRep(data: png)?.tiffRepresentation { item.setData(tiff, forType: .tiff) }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.writeObjects([item])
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
        // One soft move: quick at first, then settling, about a third of a second for a page.
        let whole = Double(max(1, min(pages, 10)) * 480), steps = 22 + max(0, min(pages, 10) - 1) * 4
        var sent = 0.0
        for i in 1...steps {
            let left = 1 - Double(i) / Double(steps), at = (whole * (1 - left * left * left)).rounded()
            if at > sent { wheel(sign * Int32(at - sent)) }
            sent = at
            usleep(15_000)
        }
    }

    /// Turns the wheel by some points, over whatever is under the pointer.
    static func wheel(_ points: Int32) {
        post(CGEvent(scrollWheelEvent2Source: source, units: .pixel, wheelCount: 1, wheel1: points, wheel2: 0, wheel3: 0))
    }

    static func point(to p: CGPoint) {
        post(CGEvent(mouseEventSource: source, mouseType: .mouseMoved, mouseCursorPosition: p, mouseButton: .left))
    }

    static func isOurs(_ event: NSEvent) -> Bool {
        // macOS joins quick scroll events and drops our mark. Fingers always come with a phase and a wheel
        // moves in steps; ours has neither.
        if event.type == .scrollWheel { return event.hasPreciseScrollingDeltas && event.phase.isEmpty && event.momentumPhase.isEmpty }
        return event.cgEvent?.getIntegerValueField(.eventSourceUserData) == signature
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
