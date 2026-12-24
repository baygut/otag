import AppKit
import ApplicationServices

/// Scrolling that flows until the user says stop. It speeds up and slows down softly, and takes a few words
/// on the way ("daha hızlı", "yavaş", "yukarı") without asking the model. Used on the main thread.
final class Glide: NSObject {
    static let shared = Glide()

    enum Word: String { case stop, faster, slower, up, down }
    enum Reason: String { case asked, user, end, late }
    struct Request: Equatable { var up: Bool; var speed = Glide.normal }

    static let slow = 120.0, normal = 280.0, fast = 700.0
    var onEnd: (Reason) -> Void = { _ in }

    // Points per second; up is positive, as for a wheel.
    private var speed = 0.0, goal = 0.0, rest = 0.0
    private var link: CADisplayLink?
    private var last = 0.0, began = Date()
    private var area = CGRect.zero
    /// Where the pointer was, when it had to be moved onto the page.
    private var home: CGPoint?, parked = CGPoint.zero
    private var heard: (word: Word, at: Date)?
    private var ended = Date.distantPast
    private var probe: Timer?

    /// Asked by the listener on its own thread, for each new word.
    private let lock = NSLock()
    private var flowing = false
    var isOn: Bool { lock.withLock { flowing } }
    /// A "dur" that comes just after the end still belongs to the scrolling, not to the music.
    var justEnded: Bool { -ended.timeIntervalSinceNow < 3 }

    func start(_ request: Request, over place: CGRect?) {
        guard let place, place.width > 2, place.height > 2 else { return }
        goal = (request.up ? 1 : -1) * request.speed
        guard !isOn else { area = place; return }
        area = place
        (speed, rest, last, began, heard) = (0, 0, 0, Date(), nil)
        // The wheel acts on what is under the pointer. A pointer that is on the page already stays there.
        home = nil
        if let now = CGEvent(source: nil)?.location, !place.insetBy(dx: place.width * 0.2, dy: place.height * 0.1).contains(now) {
            home = now
            parked = CGPoint(x: place.midX, y: place.midY + place.height * 0.12)
            Actions.point(to: parked)
        }
        lock.withLock { flowing = true }
        link = NSScreen.main?.displayLink(target: self, selector: #selector(tick))
        link?.preferredFrameRateRange = CAFrameRateRange(minimum: 60, maximum: 60, preferred: 60)
        link?.add(to: .main, forMode: .common)
        probe = Timer.scheduledTimer(withTimeInterval: 0.7, repeats: true) { [weak self] _ in self?.lookForEnd() }
    }

    func apply(_ word: Word) {
        // Live words are reported again as they grow: "yavaş", then "yavaşla".
        if let heard, heard.word == word, -heard.at.timeIntervalSinceNow < 1.2 { return }
        heard = (word, Date())
        func set(_ size: Double) { goal = (goal < 0 ? -1 : 1) * min(2400, max(50, size)) }
        switch word {
        case .stop: goal = 0; reason = .asked
        case .faster: set(abs(goal) * 1.8)
        case .slower: set(abs(goal) / 1.8)
        case .up: goal = abs(goal)
        case .down: goal = -abs(goal)
        }
    }

    /// The tail of a command that was already carried out.
    func isRest(_ words: String) -> Bool {
        guard let heard, -heard.at.timeIntervalSinceNow < 2 else { return false }
        return Glide.tokens(words).allSatisfy { ["kaydir", "çik", "in", "git", "doğru", "lütfen", "artik", "ya"].contains($0) }
    }

    private var reason = Reason.asked

    /// At once: the user took over, or something else is to happen on the screen.
    func stop(_ why: Reason) {
        guard isOn else { return }
        lock.withLock { flowing = false }
        link?.invalidate()
        probe?.invalidate()
        (link, probe, ended, marks) = (nil, nil, Date(), [])
        if let home, let now = CGEvent(source: nil)?.location, hypot(now.x - parked.x, now.y - parked.y) < 3 { Actions.point(to: home) }
        home = nil
        onEnd(why)
    }

    @objc private func tick(_ link: CADisplayLink) {
        let dt = last == 0 ? 1 / 60 : min(0.05, link.timestamp - last)
        last = link.timestamp
        speed += (goal - speed) * (1 - exp(-dt * (goal == 0 ? 9 : 4)))
        if goal == 0, abs(speed) < 14 { stop(reason); return }
        // The pointer left the page: that is the user, who wants it back.
        if let now = CGEvent(source: nil)?.location, !area.insetBy(dx: -4, dy: -4).contains(now) { print("  pointer left the page"); stop(.user); return }
        if -began.timeIntervalSinceNow > 600 { stop(.late); return }
        rest += speed * dt
        let whole = rest.rounded(.towardZero)
        rest -= whole
        if whole != 0 { Actions.wheel(Int32(whole)) }
    }

    // MARK: - The end of the page

    private var marks: [(ax: AXUIElement, at: CGPoint)] = []
    private var stuck = 0

    /// Remembers a few texts on the page and looks whether they still move. If none does, this is the end.
    /// Fixed headers never move, so one moving text is enough to go on.
    private func lookForEnd() {
        guard goal != 0, let pid = Screen.frontmost()?.pid else { return }
        func place(_ e: AXUIElement) -> CGPoint? {
            var value: AnyObject?, p = CGPoint.zero
            guard AXUIElementCopyAttributeValue(e, kAXPositionAttribute as CFString, &value) == .success, let value, AXValueGetValue(value as! AXValue, .cgPoint, &p) else { return nil }
            return p
        }
        if marks.count >= 2 {
            let still = marks.filter { mark in place(mark.ax).map { hypot($0.x - mark.at.x, $0.y - mark.at.y) < 2 } ?? false }.count
            stuck = still == marks.count ? stuck + 1 : 0
            if stuck >= 2 { stop(.end); return }
        } else { stuck = 0 }
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 0.15)
        marks = []
        for (x, y) in [(0.5, 0.25), (0.4, 0.4), (0.6, 0.5), (0.45, 0.65), (0.55, 0.8)] {
            var found: AXUIElement?, role: AnyObject?
            guard AXUIElementCopyElementAtPosition(app, Float(area.minX + area.width * x), Float(area.minY + area.height * y), &found) == .success, let found,
                  AXUIElementCopyAttributeValue(found, kAXRoleAttribute as CFString, &role) == .success, let role = role as? String,
                  ["AXStaticText", "AXLink", "AXImage", "AXHeading", "AXCell", "AXRow", "AXTextArea", "AXButton"].contains(role), let at = place(found) else { continue }
            if !marks.contains(where: { CFEqual($0.ax, found) }) { marks.append((found, at)) }
        }
    }

    // MARK: - Words

    private static func tokens(_ words: String) -> [String] {
        words.lowercased(with: Locale(identifier: "tr_TR")).split { !$0.isLetter }.map { String($0).replacingOccurrences(of: "ı", with: "i") }
    }

    /// "aşağı kaydır", "sayfayı yavaşça yukarı kaydır", "scroll down". Anything more, such as an amount or
    /// a part of the window, is for the model.
    static func request(_ words: String) -> Request? {
        let all = tokens(words)
        let down: Set = ["aşaği", "aşağiya", "down"], up: Set = ["yukari", "yukariya", "up"]
        let verbs: Set = ["kaydir", "kaydirsana", "kaydirir", "kay", "in", "çik", "scroll", "scrolling"]
        let slow: Set = ["yavaş", "yavaşça", "slowly"], fast: Set = ["hizli", "hizlica", "fast", "quickly"]
        let filler: Set = ["sayfayi", "sayfa", "doğru", "misin", "lütfen", "şimdi", "sürekli", "tekrar", "keep", "the", "page", "please", "devam", "et"]
        guard (2...7).contains(all.count), all.contains(where: verbs.contains), all.contains(where: down.contains) != all.contains(where: up.contains),
              all.allSatisfy({ down.contains($0) || up.contains($0) || verbs.contains($0) || slow.contains($0) || fast.contains($0) || filler.contains($0) }) else { return nil }
        return Request(up: all.contains(where: up.contains), speed: all.contains(where: slow.contains) ? Glide.slow : all.contains(where: fast.contains) ? Glide.fast : Glide.normal)
    }

    /// What the last words mean while it flows.
    static func word(endingIn words: String) -> Word? {
        let all = tokens(words)
        guard let last = all.last else { return nil }
        let before = all.count > 1 ? all[all.count - 2] : ""
        let tooMuch = ["çok", "fazla", "too"].contains(before)
        if ["dur", "durdur", "dursana", "durabilirsin", "tamam", "tamamdir", "yeter", "stop", "ok", "okay", "enough"].contains(last) { return .stop }
        if ["hizli", "hizlan", "hizlandir", "faster", "fast"].contains(last) { return tooMuch ? .slower : .faster }
        if ["yavaş", "yavaşla", "yavaşlat", "slower", "slow"].contains(last) || (last == "down" && before == "slow") { return tooMuch ? .faster : .slower }
        let direction = ["kaydir", "çik", "in", "git"].contains(last) ? before : last
        if ["yukari", "up"].contains(direction) { return .up }
        if ["aşaği", "down"].contains(direction) { return .down }
        return nil
    }
}
