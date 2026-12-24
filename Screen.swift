import AppKit
import ApplicationServices

/// One on-screen control, addressed by its position in `Snapshot.elements`.
struct Element {
    let ax: AXUIElement
    let role: String
    let label: String
    let value: String
    let frame: CGRect
    let focused: Bool
}

struct Snapshot {
    let pid: pid_t?
    let app: String
    let window: String
    var elements: [Element]
    let millis: Double

    /// Compact text form sent to the model instead of a screenshot.
    var text: String {
        var out = "App: \(app)\nWindow: \(window)\n"
        for (i, e) in elements.enumerated() {
            out += "[\(i)] \(e.role)"
            if !e.label.isEmpty { out += " \"\(e.label)\"" }
            if !e.value.isEmpty && e.value != e.label { out += " = \"\(e.value)\"" }
            if e.focused { out += " (focused)" }
            out += "\n"
        }
        return out
    }
}

/// Keeps the window server's pid: NSRunningApplication can report -1 for a live app
/// (seen with TextEdit on macOS 27), and Accessibility then finds nothing.
struct Front {
    let pid: pid_t
    let name: String
    let bundle: URL?

    init(pid: pid_t) {
        self.pid = pid
        let app = NSRunningApplication(processIdentifier: pid)
        name = app?.localizedName ?? "?"
        bundle = app?.bundleURL
    }
}

enum Screen {
    static let maxElements = 300
    private static var woken: Set<pid_t> = []
    static let maxVisited = 4000
    static let maxSeconds = 0.8

    private static let actionable: Set<String> = [
        "AXButton", "AXTextField", "AXTextArea", "AXLink", "AXCheckBox", "AXRadioButton",
        "AXPopUpButton", "AXMenuButton", "AXComboBox", "AXSlider", "AXTab", "AXMenuItem",
        "AXDisclosureTriangle", "AXSearchField", "AXCell", "AXRow", "AXSwitch", "AXImage",
    ]
    private static let readable: Set<String> = ["AXStaticText", "AXHeading"]

    private static let attributes = [
        kAXRoleAttribute, kAXTitleAttribute, kAXDescriptionAttribute, kAXValueAttribute,
        kAXPositionAttribute, kAXSizeAttribute, kAXFocusedAttribute, kAXChildrenAttribute,
        kAXHelpAttribute, kAXPlaceholderValueAttribute,
    ] as CFArray

    static func capture(pid: pid_t? = nil) -> Snapshot {
        let start = DispatchTime.now()
        // For tests: a made-up window, one control per line as "role|label|value", so that nothing of the user's is read.
        if let made = option("--screen").flatMap({ try? String(contentsOfFile: $0, encoding: .utf8) }) {
            let controls = made.split(separator: "\n").map { $0.split(separator: "|", omittingEmptySubsequences: false).map(String.init) }.filter { $0.count == 3 }
            return Snapshot(pid: nil, app: "Safari", window: "Test", elements: controls.map { Element(ax: AXUIElementCreateSystemWide(), role: $0[0], label: $0[1], value: $0[2], frame: .zero, focused: false) }, millis: 0)
        }
        guard let front = pid.map({ Front(pid: $0) }) ?? frontmost() else {
            return Snapshot(pid: nil, app: "none", window: "", elements: [], millis: 0)
        }
        let app = AXUIElementCreateApplication(front.pid)
        AXUIElementSetMessagingTimeout(app, 0.5)
        // Electron apps only build their accessibility tree when asked.
        AXUIElementSetAttributeValue(app, "AXManualAccessibility" as CFString, kCFBooleanTrue)

        let window = copyElement(app, kAXFocusedWindowAttribute) ?? copyElement(app, kAXMainWindowAttribute)
        var found: [Element] = []
        if let window {
            walk(window, clip: frame(of: window), into: &found, start: start)
            // Teams and other WebView apps show an empty shell until told a screen reader is there.
            if found.count < 8, !woken.contains(front.pid) {
                woken.insert(front.pid)
                AXUIElementSetAttributeValue(app, "AXEnhancedUserInterface" as CFString, kCFBooleanTrue)
                let asked = DispatchTime.now()
                while found.count < 8, elapsed(asked) < 3000 {
                    usleep(200_000)
                    found = []
                    walk(window, clip: frame(of: window), into: &found, start: .now())
                }
            }
        }
        let title = window.flatMap { copyString($0, kAXTitleAttribute) } ?? ""
        return Snapshot(pid: front.pid, app: front.name, window: title,
                        elements: found, millis: elapsed(start))
    }

    /// What is under a point: the smallest thing there that says something, and the text around it, such as
    /// the message a word belongs to.
    static func element(at point: CGPoint, pid: pid_t) -> (element: Element, around: String)? {
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 0.5)
        var hit: AXUIElement?
        guard AXUIElementCopyElementAtPosition(app, Float(point.x), Float(point.y), &hit) == .success else { return nil }
        let window = copyElement(app, kAXFocusedWindowAttribute).flatMap { frame(of: $0) }
        var found: Element?
        var next = hit
        for _ in 0..<9 {
            guard let node = next else { break }
            next = copyElement(node, kAXParentAttribute)
            let role = copyString(node, kAXRoleAttribute) ?? ""
            guard role != "AXWindow", role != "AXWebArea", let frame = frame(of: node) else { break }
            // A box as big as half the window is the background, not what they point at.
            if let window, frame.width * frame.height > window.width * window.height * 0.5 { break }
            let words = text(in: node)
            guard !words.isEmpty else { continue }
            if let found {
                if words.count > found.label.count + 3 { return (found, String(words.prefix(300))) }
            } else {
                found = Element(ax: node, role: String(role.dropFirst(2)).lowercased(),
                                label: String(words.prefix(200)), value: "", frame: frame, focused: false)
            }
        }
        return found.map { ($0, "") }
    }

    /// An element's own name, or else the text inside it.
    private static func text(in root: AXUIElement) -> String {
        func own(_ node: AXUIElement) -> String {
            [kAXTitleAttribute, kAXDescriptionAttribute, kAXValueAttribute]
                .lazy.compactMap { copyString(node, $0) }
                .map { $0.replacingOccurrences(of: "\n", with: " ").trimmingCharacters(in: .whitespaces) }
                .first { !$0.isEmpty } ?? ""
        }
        let name = own(root)
        if !name.isEmpty { return name }
        var stack = [root], parts: [String] = [], visited = 0, length = 0
        while let node = stack.popLast(), visited < 80, length < 300 {
            visited += 1
            let words = visited == 1 ? "" : own(node)
            if !words.isEmpty { parts.append(words); length += words.count; continue }
            var children: CFTypeRef?
            AXUIElementCopyAttributeValue(node, kAXChildrenAttribute as CFString, &children)
            stack.append(contentsOf: (children as? [AXUIElement] ?? []).reversed())
        }
        return parts.joined(separator: " ")
    }

    /// Whether these words stand in a box to type in, and whether they stand anywhere else in the front
    /// window. Tells a message that was sent from one that still waits in its box.
    static func find(_ words: String, pid: pid_t) -> (box: Bool, page: Bool) {
        func plain(_ s: String) -> String { String(s.lowercased().unicodeScalars.filter { CharacterSet.alphanumerics.contains($0) }.map(Character.init)) }
        let key = String(plain(words).prefix(28)), start = DispatchTime.now()
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 0.5)
        guard !key.isEmpty, let window = copyElement(app, kAXFocusedWindowAttribute) ?? copyElement(app, kAXMainWindowAttribute) else { return (false, false) }
        var queue = [window], next = 0, box = false, page = false
        while next < queue.count, next < 9000, elapsed(start) < 1500, !(box && page) {
            let node = queue[next]
            next += 1
            var raw: CFArray?
            guard AXUIElementCopyMultipleAttributeValues(node, attributes, [], &raw) == .success, let values = raw as? [AnyObject], values.count == 10 else { continue }
            let role = values[0] as? String ?? "", own = [values[1], values[2], values[3]].compactMap { $0 as? String }
            if ["AXTextArea", "AXTextField", "AXSearchField", "AXComboBox"].contains(role) {
                if plain(own.joined(separator: " ") + " " + text(in: node)).contains(key) { box = true }
                continue // What is inside the box is not on the page.
            }
            if own.contains(where: { plain($0).contains(key) }) { page = true }
            if let children = values[7] as? [AXUIElement] { queue.append(contentsOf: children) }
        }
        return (box, page)
    }

    /// The screen a control is on, without the menu bar and the Dock, in Accessibility coordinates.
    static func uncovered(at rect: CGRect) -> CGRect {
        let top = NSScreen.screens.first?.frame.maxY ?? 0
        let areas = NSScreen.screens.map { s in
            CGRect(x: s.visibleFrame.minX, y: top - s.visibleFrame.maxY, width: s.visibleFrame.width, height: s.visibleFrame.height)
        }
        return areas.first { $0.intersects(rect) } ?? .null
    }

    /// NSWorkspace caches the frontmost app until the run loop turns, so ask the window server.
    static func frontmost() -> Front? {
        if let pid = option("--front").flatMap({ pid_t($0) }) { return Front(pid: pid) } // For tests.
        let me = ProcessInfo.processInfo.processIdentifier
        let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
        let list = CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]] ?? []
        for info in list where (info[kCGWindowLayer as String] as? Int) == 0 {
            guard let pid = info[kCGWindowOwnerPID as String] as? pid_t, pid != me,
                  let app = NSRunningApplication(processIdentifier: pid),
                  app.activationPolicy == .regular else { continue }
            return Front(pid: pid)
        }
        return NSWorkspace.shared.frontmostApplication.map { Front(pid: $0.processIdentifier) }
    }

    static func elapsed(_ start: DispatchTime) -> Double {
        Double(DispatchTime.now().uptimeNanoseconds - start.uptimeNanoseconds) / 1_000_000
    }

    /// Breadth-first, so a huge list deep in the window cannot starve the toolbar.
    private static func walk(_ root: AXUIElement, clip: CGRect?, into found: inout [Element],
                             start: DispatchTime) {
        // Each with the name of what it is in. Web pages say the same thing again inside a button or a heading, and
        // a calendar did that for so many days that its events no longer fitted into the list.
        var queue: [(node: AXUIElement, within: (name: String, role: String))] = [(root, ("", ""))]
        var next = 0
        while next < queue.count, next < maxVisited, found.count < maxElements,
              elapsed(start) < maxSeconds * 1000 {
            let (node, within) = queue[next]
            next += 1
            var raw: CFArray?
            guard AXUIElementCopyMultipleAttributeValues(node, attributes, [], &raw) == .success,
                  let values = raw as? [AnyObject], values.count == 10 else { continue }

            let role = values[0] as? String ?? ""
            let rect = rectangle(values[4], values[5])
            // A table lists its cells by row and once more by column.
            if role == "AXColumn" { continue }
            // Skip whole subtrees that are scrolled out of the window.
            if let rect, let clip, rect.width > 0, rect.height > 0, !rect.intersects(clip) { continue }

            let value = short(values[3] as? String ?? (values[3] as? NSNumber)?.stringValue ?? "")
            let label = [values[1], values[2], values[9], values[8]]
                .lazy.compactMap { $0 as? String }.map(short).first { !$0.isEmpty } ?? ""
            let isText = role == "AXTextField" || role == "AXTextArea" || role == "AXSearchField", own = label.isEmpty ? value : label
            var takes = (rect.map { $0.width > 1 && $0.height > 1 } ?? false) && (actionable.contains(role) || readable.contains(role)) && (!own.isEmpty || isText)
            // The same thing once more, inside of itself.
            if takes, !within.name.isEmpty, !isText, own == within.name && (readable.contains(role) || role == within.role) || readable.contains(role) && own.count > 3 && within.name.contains(own) { takes = false }
            if let children = values[7] as? [AXUIElement] { queue.append(contentsOf: children.map { ($0, takes ? (own, role) : within) }) }
            guard takes, let rect else { continue }
            found.append(Element(ax: node, role: String(role.dropFirst(2)).lowercased(),
                                 label: label, value: value, frame: rect,
                                 focused: (values[6] as? Bool) ?? false))
        }
    }

    /// Where something can be taken hold of or dropped on. Pages keep texts for screen readers in boxes of one or
    /// two pixels, on the line between two fields; what they name is the field around them.
    static func place(of e: Element) -> CGRect {
        var node = e.ax, own = e.frame
        for _ in 0..<5 {
            if own.width >= 6, own.height >= 6 { return own }
            guard let parent = copyElement(node, kAXParentAttribute), let around = frame(of: parent) else { break }
            if around.width >= 6, around.height >= 6 {
                // From here to where the next one in the row begins.
                var children: CFTypeRef?
                AXUIElementCopyAttributeValue(parent, kAXChildrenAttribute as CFString, &children)
                let next = (children as? [AXUIElement] ?? []).compactMap { frame(of: $0)?.minX }.filter { $0 > own.minX + 6 }.min() ?? around.maxX
                let left = max(around.minX, own.minX)
                return CGRect(x: left, y: around.minY, width: max(6, min(next, around.maxX) - left), height: around.height)
            }
            (node, own) = (parent, around)
        }
        return e.frame
    }

    private static func short(_ s: String) -> String {
        let flat = s.replacingOccurrences(of: "\n", with: " ").trimmingCharacters(in: .whitespaces)
        return flat.count > 100 ? String(flat.prefix(100)) + "..." : flat
    }

    private static func rectangle(_ position: AnyObject, _ size: AnyObject) -> CGRect? {
        guard CFGetTypeID(position) == AXValueGetTypeID(), CFGetTypeID(size) == AXValueGetTypeID()
        else { return nil }
        var p = CGPoint.zero, s = CGSize.zero
        guard AXValueGetValue(position as! AXValue, .cgPoint, &p),
              AXValueGetValue(size as! AXValue, .cgSize, &s) else { return nil }
        return CGRect(origin: p, size: s)
    }

    private static func frame(of element: AXUIElement) -> CGRect? {
        var p: CFTypeRef?, s: CFTypeRef?
        AXUIElementCopyAttributeValue(element, kAXPositionAttribute as CFString, &p)
        AXUIElementCopyAttributeValue(element, kAXSizeAttribute as CFString, &s)
        guard let p, let s else { return nil }
        return rectangle(p, s)
    }

    private static func copyElement(_ e: AXUIElement, _ name: String) -> AXUIElement? {
        var v: CFTypeRef?
        guard AXUIElementCopyAttributeValue(e, name as CFString, &v) == .success, let v,
              CFGetTypeID(v) == AXUIElementGetTypeID() else { return nil }
        return (v as! AXUIElement)
    }

    private static func copyString(_ e: AXUIElement, _ name: String) -> String? {
        var v: CFTypeRef?
        guard AXUIElementCopyAttributeValue(e, name as CFString, &v) == .success else { return nil }
        return v as? String
    }
}
