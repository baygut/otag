import AppKit
import ApplicationServices

/// Moving, sizing and hiding windows, and switching desktops.
enum Windows {
    private static var before: [pid_t: CGRect] = [:]

    static func arrange(_ how: String, _ app: String) -> String? {
        guard let front = app.isEmpty ? Screen.frontmost() : running(app) else { return "\(app) is not running" }
        let element = AXUIElementCreateApplication(front.pid)
        guard let window = window(of: element) else { return "\(front.name) has no window here" }
        if how == "minimize" {
            return AXUIElementSetAttributeValue(window, kAXMinimizedAttribute as CFString, kCFBooleanTrue) == .success ? nil : "it cannot be minimized"
        }
        AXUIElementSetAttributeValue(window, kAXMinimizedAttribute as CFString, kCFBooleanFalse)
        if how == "fullscreen" {
            return AXUIElementSetAttributeValue(window, "AXFullScreen" as CFString, kCFBooleanTrue) == .success ? nil : "it has no full screen"
        }
        AXUIElementSetAttributeValue(window, "AXFullScreen" as CFString, kCFBooleanFalse)
        guard let now = frame(window) else { return "its size cannot be read" }
        var area = Screen.uncovered(at: now)
        if area.isNull { area = Screen.uncovered(at: CGRect(x: 10, y: 60, width: 10, height: 10)) }
        let target: CGRect
        switch how {
        case "full", "maximize": target = area
        case "left": target = CGRect(x: area.minX, y: area.minY, width: area.width / 2, height: area.height)
        case "right": target = CGRect(x: area.midX, y: area.minY, width: area.width / 2, height: area.height)
        case "top": target = CGRect(x: area.minX, y: area.minY, width: area.width, height: area.height / 2)
        case "bottom": target = CGRect(x: area.minX, y: area.midY, width: area.width, height: area.height / 2)
        case "center": target = area.insetBy(dx: area.width * 0.18, dy: area.height * 0.1)
        case "bigger", "smaller":
            let f = how == "bigger" ? 1.2 : 1 / 1.2
            target = now.insetBy(dx: now.width * (1 - f) / 2, dy: now.height * (1 - f) / 2).intersection(area)
        case "restore":
            guard let old = before[front.pid] else { return "there is no earlier size to go back to" }
            target = old
        case "nextscreen":
            let screens = NSScreen.screens
            guard screens.count > 1 else { return "there is only one screen" }
            let top = screens[0].frame.maxY
            let areas = screens.map { CGRect(x: $0.visibleFrame.minX, y: top - $0.visibleFrame.maxY, width: $0.visibleFrame.width, height: $0.visibleFrame.height) }
            let next = areas[((areas.firstIndex(of: area) ?? 0) + 1) % areas.count]
            target = CGRect(x: next.minX + 40, y: next.minY + 40, width: min(now.width, next.width - 80), height: min(now.height, next.height - 80))
        default: return "unknown window command \(how)"
        }
        if how != "restore" { before[front.pid] = now }
        put(window, target)
        guard let after = frame(window) else { return nil }
        // Some apps have a smallest size; keep the window on the screen then.
        if after.maxX > area.maxX + 2, how == "right" { put(window, CGRect(x: area.maxX - after.width, y: target.minY, width: after.width, height: after.height)) }
        return abs(after.minX - now.minX) + abs(after.width - now.width) + abs(after.height - now.height) + abs(after.minY - now.minY) < 2
            && abs(target.width - now.width) > 4 ? "\(front.name) does not let its window be changed" : nil
    }

    private static func put(_ window: AXUIElement, _ rect: CGRect) {
        var p = rect.origin, s = rect.size
        // Size, place, size: a window near an edge refuses the first size.
        for _ in 0..<2 {
            if let v = AXValueCreate(.cgSize, &s) { AXUIElementSetAttributeValue(window, kAXSizeAttribute as CFString, v) }
            if let v = AXValueCreate(.cgPoint, &p) { AXUIElementSetAttributeValue(window, kAXPositionAttribute as CFString, v) }
        }
    }

    static func running(_ name: String) -> Front? {
        let full = Instant.fullName(name).lowercased()
        let list = CGWindowListCopyWindowInfo([.optionAll, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
        for info in list where (info[kCGWindowLayer as String] as? Int) == 0 {
            guard let pid = info[kCGWindowOwnerPID as String] as? pid_t else { continue }
            let app = Front(pid: pid)
            if app.name.lowercased() == full || app.bundle?.deletingPathExtension().lastPathComponent.lowercased() == full { return app }
        }
        return nil
    }

    private static func copy(_ e: AXUIElement, _ name: String) -> CFTypeRef? {
        var v: CFTypeRef?
        return AXUIElementCopyAttributeValue(e, name as CFString, &v) == .success ? v : nil
    }

    private static func window(of app: AXUIElement) -> AXUIElement? {
        for name in [kAXFocusedWindowAttribute, kAXMainWindowAttribute] {
            if let v = copy(app, name), CFGetTypeID(v) == AXUIElementGetTypeID() { return (v as! AXUIElement) }
        }
        return (copy(app, kAXWindowsAttribute) as? [AXUIElement])?.first
    }

    private static func frame(_ window: AXUIElement) -> CGRect? {
        guard let p = copy(window, kAXPositionAttribute), let s = copy(window, kAXSizeAttribute) else { return nil }
        var point = CGPoint.zero, size = CGSize.zero
        guard AXValueGetValue(p as! AXValue, .cgPoint, &point), AXValueGetValue(s as! AXValue, .cgSize, &size) else { return nil }
        return CGRect(origin: point, size: size)
    }

    // MARK: - Desktops

    /// macOS has no public call for desktops, so this presses the buttons of Mission Control's own bar.
    static func desktop(_ which: String) -> String? {
        // Its bar belongs to the Dock, or to the window manager on newer systems.
        let owners = ["com.apple.WindowManager", "com.apple.dock"].compactMap {
            NSRunningApplication.runningApplications(withBundleIdentifier: $0).first
        }.map { AXUIElementCreateApplication($0.processIdentifier) }
        _ = Actions.open(["-a", "Mission Control"])
        var bar: AXUIElement?
        for _ in 0..<30 {
            usleep(80_000)
            bar = owners.lazy.compactMap { find("mc.spaces", in: $0, depth: 5) }.first
            if bar != nil { break }
        }
        func leave() { _ = Actions.keys("escape") }
        guard let bar, let list = find("mc.spaces.list", in: bar, depth: 3) else { leave(); return "Mission Control did not open" }
        let desktops = copy(list, kAXChildrenAttribute) as? [AXUIElement] ?? []
        if which == "new" {
            guard let add = find("mc.spaces.add", in: bar, depth: 3) else { leave(); return "no button for a new desktop" }
            AXUIElementPerformAction(add, kAXPressAction as CFString)
            usleep(400_000)
            let now = copy(list, kAXChildrenAttribute) as? [AXUIElement] ?? []
            guard now.count > desktops.count, let last = now.last else { leave(); return "a new desktop could not be made" }
            AXUIElementPerformAction(last, kAXPressAction as CFString)
        } else {
            guard let n = Int(which), desktops.indices.contains(n - 1) else { leave(); return "there are \(desktops.count) desktops" }
            AXUIElementPerformAction(desktops[n - 1], kAXPressAction as CFString)
        }
        usleep(700_000)
        return nil
    }

    private static func find(_ id: String, in root: AXUIElement, depth: Int) -> AXUIElement? {
        if copy(root, "AXIdentifier") as? String == id { return root }
        guard depth > 0 else { return nil }
        for child in copy(root, kAXChildrenAttribute) as? [AXUIElement] ?? [] {
            if let hit = find(id, in: child, depth: depth - 1) { return hit }
        }
        return nil
    }
}
