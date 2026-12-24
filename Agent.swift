import AppKit

final class Agent {
    let brain: Brain
    enum Outcome { case answer(String), question(String), more, ignored, stopped, problem(String) }
    var report: (String) -> Void = { _ in }
    enum Show { case job(String, String), tell(Int, String), stopJob(Int), card(Card), jobs(Bool), closeCards, save(String, String), saveDrawing(String), home }
    /// Things for the screen and the background, handled on the main thread.
    var show: (Show) -> Void = { _ in }
    /// The state of the background jobs, for questions about them.
    var jobs: () -> String = { "" }
    /// What it is doing now, in the user's words.
    var step: (String) -> Void = { _ in }
    private let dry: Bool
    private static let verbs: Set<String> = [
        "click", "double", "right", "set", "type", "press", "pause", "play", "open", "url", "scroll", "wait", "look", "see",
        "clickxy", "task", "tell", "stoptask", "card", "closecards", "tasks", "save", "savedrawing", "home", "window", "desktop", "highlight", "underline", "circle", "arrow", "drawxy", "canvas", "pen", "shade", "letters", "clear", "more", "ask", "ignore", "done",
    ]
    /// A request that was cut off, to be joined with the next words.
    private var unfinished: (text: String, at: Date)?
    /// Words taken for talk with someone else. If that was wrong, the next words say so.
    private var skipped: (text: String, at: Date)?
    /// A question the user has not answered yet.
    private var asked: (text: String, at: Date)?
    private var stopRequested = false
    private var picture: (frame: CGRect, scale: CGFloat)?
    /// The app the plan was made for. Keys go to whatever is in front, so check before sending any.
    private var target: pid_t?

    init(brain: Brain, dry: Bool) {
        self.brain = brain
        self.dry = dry
    }

    func stop() { stopRequested = true }

    private let mailLock = NSLock()
    private var mail: [String] = []

    /// Words said while a task runs. They reach that task at once instead of waiting behind it.
    func tell(_ words: String) { mailLock.withLock { mail.append(words) } }

    func takeMail() -> [String] {
        mailLock.withLock { defer { mail = [] }; return mail }
    }

    private var hasMail: Bool { mailLock.withLock { !mail.isEmpty } }

    /// Pays the slow first request before the user asks for anything.
    func warmUp(_ earlier: String = "") {
        brain.send((earlier.isEmpty ? "" : "Your conversation with the user so far. Do nothing about it now, but \"this\" or \"that\" may mean its last part:\n\(earlier)\n\n")
            + "Warm-up, there is no task yet. Reply exactly: done ready")
        while case .line = brain.next(timeout: 60) {}
    }

    /// The rest of a cut-off request never came: act on what there is.
    func runUnfinished() -> Outcome? {
        guard let first = unfinished else { return nil }
        unfinished = nil
        return run(first.text, heard: true, note: "The user has stopped talking. Do not reply more: act, or ask.")
    }

    /// Runs a task, and once more on a fresh connection if Claude never answered.
    @discardableResult
    func run(_ task: String, heard: Bool = false, note: String = "") -> Outcome {
        for attempt in 1...2 {
            let outcome = attemptRun(task, heard: heard, note: note)
            guard case .problem(Brain.silent) = outcome else { return outcome }
            report("no reply; starting a new connection")
            step(L("Bağlantı yenileniyor", "Reconnecting"))
            do { try brain.restart() } catch { return .problem(L("Claude başlatılamadı", "Claude could not be started")) }
            // Steps may already have been done, so only a task that never got going is repeated.
            if attempt == 2 || acted || stopRequested { break }
        }
        return .problem(L("Claude cevap vermedi, bağlantıyı yeniledim. Tekrar söyler misin?", "Claude did not answer, so I reconnected. Could you say that again?"))
    }

    private var acted = false
    /// The app the last task was about.
    private(set) var place = ""

    /// Where the mouse was when the user said "this" or finished speaking, in Accessibility coordinates.
    var pointer: CGPoint? {
        get { mailLock.withLock { pointerNow } }
        set { mailLock.withLock { pointerNow = newValue } }
    }
    private var pointerNow: CGPoint?
    /// Kept for the picture, which may only be asked for a round later.
    private var pointed: CGPoint?
    /// The control the pointer is on. It is framed only once a command really uses it: most sentences
    /// with "bu" or "burada" do not point at anything.
    private var pointedIndex: Int?

    /// Names what the pointer is on, and adds it to the list when it was not there.
    private func pointerNote(_ snapshot: inout Snapshot) -> String {
        guard let point = pointer, let pid = snapshot.pid else { return "" }
        pointer = nil
        pointed = point
        let under = Screen.element(at: point, pid: pid)
        func area(_ e: Element) -> CGFloat { e.frame.width * e.frame.height }
        func distance(_ e: Element) -> CGFloat {
            hypot(max(e.frame.minX - point.x, 0, point.x - e.frame.maxX), max(e.frame.minY - point.y, 0, point.y - e.frame.maxY))
        }
        let all = snapshot.elements
        var index = all.indices.filter { all[$0].frame.contains(point) }.min { area(all[$0]) < area(all[$1]) }
        // Between two controls, people mean the one next to the pointer.
        if index == nil, under == nil {
            index = all.indices.min { distance(all[$0]) < distance(all[$1]) }.flatMap { distance(all[$0]) < 40 ? $0 : nil }
        }
        if let under, index == nil || area(under.element) < area(all[index!]) * 0.8 {
            snapshot.elements.append(under.element)
            index = snapshot.elements.count - 1
        }
        guard let index else { return "Pointer: on something without a name; use see to look at it\n" }
        let chosen = snapshot.elements[index]
        pointedIndex = index
        print("  pointer \(Int(point.x)),\(Int(point.y)): \(chosen.role) \"\((chosen.label.isEmpty ? chosen.value : chosen.label).prefix(50))\"")
        let around = under.map { $0.around.isEmpty ? "" : ", part of \"\($0.around)\"" } ?? ""
        return "Pointer: on [\(index)]\(around)\n"
    }

    private func attemptRun(_ task: String, heard: Bool, note: String) -> Outcome {
        acted = false
        pointedIndex = nil
        stopRequested = false
        var task = task, note = note
        if heard, let first = unfinished, -first.at.timeIntervalSinceNow < 20 { task = first.text + " " + task }
        unfinished = nil
        if let asked, -asked.at.timeIntervalSinceNow < 90 {
            note += (note.isEmpty ? "" : "\n") + "This is most likely the answer to your question: \(asked.text)"
        }
        asked = nil
        if let skipped, -skipped.at.timeIntervalSinceNow < 90 {
            note += (note.isEmpty ? "" : "\n") + "Just before, you ignored: \"\(skipped.text)\". If they now say it was for you, complain that nothing "
                + "happens, or repeat it, act on those earlier words."
        }
        skipped = nil
        let start = DispatchTime.now()
        func stamp() -> String { String(format: "%6.2fs", Screen.elapsed(start) / 1000) }

        if let action = Instant.match(task) {
            if !dry { action.run() }
            report("\(stamp())  instant: \(action.name)")
            return .answer("Tamam")
        }

        var snapshot = Screen.capture()
        target = snapshot.pid
        place = snapshot.app
        report("\(stamp())  read \(snapshot.app): \(snapshot.elements.count) controls in \(Int(snapshot.millis)) ms")
        let pointing = pointerNote(&snapshot)
        if !pointing.isEmpty { report("\(stamp())  \(pointing.trimmingCharacters(in: .newlines))") }
        brain.send("\(heard ? "Heard" : "Task"): \(task)\n\(note)\n\(pointing)\(jobs())\n\(snapshot.text)")

        var retries = 0
        for round in 1...20 {
            var problem: String?
            var wantsPicture = false
            var paused = false
            var final: Outcome?
            var lineSeen = false // In this reply; its steps may already have been carried out.
            reply: while true {
                switch brain.next(timeout: 20) {
                case .end(let error):
                    if let error {
                        report("\(stamp())  model error: \(error)")
                        guard error != Brain.silent, Brain.isConnection(error) else { return .problem(error) }
                        // Nothing was done since the last message, so asking again repeats no action.
                        guard retries < 3, !lineSeen, !stopRequested else {
                            let why = error.lowercased().contains("certificate") ? L(" (güvenlik sertifikası doğrulanamadı)", " (its security certificate could not be verified)") : ""
                            return .problem(L("Claude'a bağlanamadım\(why). İnternetini veya VPN'ini kontrol et.", "I could not reach Claude\(why). Check your internet or VPN."))
                        }
                        retries += 1
                        step(L("Bağlantı koptu, yeniden deniyorum (\(retries))", "Connection lost, trying again (\(retries))"))
                        sleep(UInt32(retries))
                        brain.resend()
                        continue reply
                    }
                    report("\(stamp())  (\(brain.timing))")
                    break reply
                case .line(let line):
                    lineSeen = true
                    if stopRequested {
                        brain.interrupt()
                        while case .line = brain.next(timeout: 10) {}
                        report("\(stamp())  stopped")
                        return .stopped
                    }
                    // After a failure or a pause, the rest of the reply was planned for a stale screen.
                    if problem != nil || paused || final != nil { continue }
                    if hasMail { paused = true; continue } // So was one made before the user's newest words.
                    let (verb, rest) = split(line)
                    // Now and then the model explains itself; that is not a failed command.
                    guard Agent.verbs.contains(verb) else { print("\(stamp())  note: \(line)"); continue }
                    report("\(stamp())  \(line)")
                    switch verb {
                    case "more": final = .more
                    case "ask": final = .question(rest)
                    case "done": final = .answer(rest)
                    case "ignore": final = .ignored
                    case "look": paused = true
                    case "see": paused = true; wantsPicture = true
                    default:
                        if let words = describe(verb, rest, snapshot) { step(words) }
                        acted = true
                        // A dry run leaves the user's apps alone, but may use Otag's own windows and jobs.
                        if !dry || ["task", "tell", "stoptask", "tasks", "card", "closecards", "save", "savedrawing", "home", "canvas", "pen", "shade", "letters", "clear"].contains(verb) {
                            problem = perform(verb, rest, snapshot)
                        }
                    }
                }
            }
            if stopRequested { _ = takeMail(); report("\(stamp())  stopped"); return .stopped } // the reply is already over
            let said = takeMail()
            if said.isEmpty, let final {
                if case .more = final { unfinished = (task, Date()) }
                if case .question(let text) = final { asked = (text, Date()) }
                if case .ignored = final { skipped = (task, Date()) }
                return final
            }
            if dry && said.isEmpty { report("\(stamp())  dry run ends after one reply"); return .answer("(deneme)") }

            snapshot = settle()
            pointedIndex = nil // The numbers are new now.
            target = snapshot.pid
            place = snapshot.app
            var message = problem.map { "Your last command failed: \($0). Later ones were skipped.\n" } ?? ""
            if !said.isEmpty {
                report("\(stamp())  meanwhile: \(said.joined(separator: " / "))")
                message += "While you worked, the user said: \(said.joined(separator: " / "))\n"
                    + "The newest words win: change course, stop, or answer accordingly, and drop what they replace.\n"
            }
            if round >= 6, said.isEmpty {
                message += "This has taken \(round) rounds. Finish in the next one or two, or ask, or write done and say what blocks you.\n"
            }
            if !said.isEmpty { message += pointerNote(&snapshot) }
            message += "Screen now:\n" + snapshot.text
            var jpeg: Data?
            if wantsPicture, let shot = Picture.capture() {
                jpeg = shot.data
                picture = (shot.frame, shot.scale)
                if let pointed, shot.frame.contains(pointed) {
                    let x = Int((pointed.x - shot.frame.minX) * shot.scale), y = Int((pointed.y - shot.frame.minY) * shot.scale)
                    message = "The pointer is at pixel \(x) \(y) of the picture.\n" + message
                }
            }
            brain.send(message, jpeg: jpeg)
        }
        report("\(stamp())  gave up after 20 rounds")
        return .problem(L("20 adımda bitiremedim", "I could not finish it in 20 steps"))
    }

    private func describe(_ verb: String, _ rest: String, _ snapshot: Snapshot) -> String? {
        switch verb {
        case "open": return L("\(Instant.fullName(rest)) açılıyor", "Opening \(Instant.fullName(rest))")
        case "url": return L("\(rest) açılıyor", "Opening \(rest)")
        case "click", "double", "right":
            guard let i = Int(rest), snapshot.elements.indices.contains(i) else { return L("Tıklıyorum", "Clicking") }
            let e = snapshot.elements[i], name = e.label.isEmpty ? e.value : e.label
            return name.isEmpty ? L("Tıklıyorum", "Clicking") : "\(L("Tıklıyorum", "Clicking")): \(name.prefix(40))"
        case "type", "set": return L("Yazıyorum", "Typing")
        case "press": return L("Tuş: \(rest)", "Key: \(rest)")
        case "task": return L("Görev başlatıyorum", "Starting a job")
        case "window": return L("Pencereyi düzenliyorum", "Arranging the window")
        case "desktop": return L("Masaüstü değiştiriyorum", "Switching desktops")
        case "scroll": return L("Kaydırıyorum", "Scrolling")
        case "highlight", "underline", "circle", "arrow", "drawxy": return L("Gösteriyorum", "Pointing it out")
        case "canvas", "pen", "shade", "letters": return L("Çiziyorum", "Drawing")
        default: return nil
        }
    }

    private func split(_ line: String) -> (String, String) {
        let parts = line.split(separator: " ", maxSplits: 1)
        return (parts[0].lowercased(), parts.count > 1 ? String(parts[1]) : "")
    }

    private func perform(_ verb: String, _ rest: String, _ snapshot: Snapshot) -> String? {
        func element(_ s: String) -> Element? {
            guard let i = Int(s.trimmingCharacters(in: CharacterSet(charactersIn: "[] "))),
                  snapshot.elements.indices.contains(i) else { return nil }
            if i == pointedIndex, ["click", "double", "right", "set"].contains(verb) {
                let frame = snapshot.elements[i].frame
                DispatchQueue.main.async { Ink.shared.draw(.highlight, around: frame, label: "", seconds: 1.2) }
            }
            return snapshot.elements[i]
        }
        defer { if !["pen", "shade", "letters"].contains(verb) { usleep(30_000) } }
        if ["type", "press", "set", "clickxy", "scroll"].contains(verb),
           let front = Screen.frontmost(), front.pid != target {
            return "\(front.name) is in front now, not the app you planned for"
        }
        switch verb {
        case "highlight", "underline", "circle", "arrow":
            let (id, label) = split(rest.isEmpty ? "?" : rest)
            guard let e = element(id), let kind = Ink.Kind(rawValue: verb) else { return "no control \(id)" }
            DispatchQueue.main.async { Ink.shared.draw(kind, around: e.frame, label: label) }
            return nil
        case "drawxy":
            let parts = rest.split(separator: " ", maxSplits: 5).map(String.init)
            let n = parts.dropFirst().prefix(4).compactMap(Double.init)
            guard let kind = parts.first.flatMap({ Ink.Kind(rawValue: $0.lowercased()) }), n.count == 4, let picture
            else { return "drawxy needs a picture, then SHAPE X Y WIDTH HEIGHT LABEL" }
            let area = CGRect(x: picture.frame.minX + n[0] / picture.scale, y: picture.frame.minY + n[1] / picture.scale,
                              width: n[2] / picture.scale, height: n[3] / picture.scale)
            DispatchQueue.main.async { Ink.shared.draw(kind, around: area, label: parts.count > 5 ? parts[5] : "") }
            return nil
        case "canvas":
            // canvas PLACE SIZE, or canvas on N
            let parts = rest.lowercased().split(separator: " ").map(String.init)
            let over = parts.first == "on" && parts.count > 1 ? element(parts[1])?.frame : nil
            DispatchQueue.main.async { Ink.shared.open(parts.first ?? "center", size: parts.count > 1 ? parts[1] : "medium", over: over) }
            return nil
        case "pen", "shade":
            // pen COLOR WIDTH PATH   shade COLOR PATH
            let (name, tail) = split(rest.isEmpty ? "?" : rest)
            guard let color = Ink.color(name) else { return "unknown colour \(name)" }
            var width = 9.0, path = tail
            if verb == "pen", let first = tail.split(separator: " ").first, let w = Double(first) {
                width = w
                path = String(tail.dropFirst(first.count))
            }
            return DispatchQueue.main.sync { Ink.shared.pen(path, color, width: width, shade: verb == "shade") } ? nil : "that path cannot be read"
        case "letters":
            // letters X Y SIZE COLOR TEXT
            let parts = rest.split(separator: " ", maxSplits: 4).map(String.init)
            guard parts.count == 5, let x = Double(parts[0]), let y = Double(parts[1]), let size = Double(parts[2]),
                  let color = Ink.color(parts[3]) else { return "letters needs X Y SIZE COLOR TEXT" }
            DispatchQueue.main.async { Ink.shared.letters(parts[4], x: x, y: y, size: size, color) }
            return nil
        case "clear":
            DispatchQueue.main.async { Ink.shared.clear() }
            return nil
        case "click":
            guard let e = element(rest) else { return "no control \(rest)" }
            return Actions.press(e)
        case "double", "right":
            guard let e = element(rest) else { return "no control \(rest)" }
            return Actions.click(at: Actions.center(e), button: verb == "right" ? .right : .left,
                                 count: verb == "double" ? 2 : 1)
        case "clickxy":
            let n = rest.split(separator: " ").compactMap { Double($0) }
            guard n.count == 2, let picture else { return "clickxy needs a picture and X Y" }
            return Actions.click(at: CGPoint(x: picture.frame.minX + n[0] / picture.scale,
                                             y: picture.frame.minY + n[1] / picture.scale))
        case "set":
            let (id, text) = split(rest.isEmpty ? "?" : rest)
            guard let e = element(id) else { return "no control \(id)" }
            return Actions.replaceText(e, with: text)
        case "type":
            let lines = rest.components(separatedBy: "\\n")
            for (i, part) in lines.enumerated() {
                if i > 0 { _ = Actions.keys("return") }
                Actions.type(part)
            }
            return nil
        case "press": return Actions.keys(rest)
        case "home": show(.home); return nil
        case "savedrawing":
            guard DispatchQueue.main.sync(execute: { Ink.shared.hasArt }) else { return "there is no drawing on the screen" }
            show(.saveDrawing(rest))
            return nil
        case "task", "card", "save":
            // task TITLE :: INSTRUCTIONS   card KIND TITLE :: BODY
            guard let mark = rest.range(of: "::") else { return "\(verb) needs :: between title and text" }
            let head = rest[..<mark.lowerBound].trimmingCharacters(in: .whitespaces)
            let body = rest[mark.upperBound...].trimmingCharacters(in: .whitespaces).replacingOccurrences(of: "\\n", with: "\n")
            if verb == "task" { show(.job(head, body)); return nil }
            if verb == "save" { show(.save(head, body)); return nil }
            let (kind, title) = split(head.isEmpty ? "text" : head)
            guard let known = Card.Kind(rawValue: kind) else { return "unknown card \(kind)" }
            show(.card(Card(kind: known, title: title, body: body)))
            return nil
        case "tell":
            let (id, text) = split(rest.isEmpty ? "?" : rest)
            guard let id = Int(id) else { return "tell needs a job number" }
            show(.tell(id, text))
            return nil
        case "stoptask":
            guard let id = Int(rest) else { return "stoptask needs a job number" }
            show(.stopJob(id))
            return nil
        case "tasks": show(.jobs(rest != "hide")); return nil
        case "closecards": show(.closeCards); return nil
        case "window":
            let (how, app) = split(rest.isEmpty ? "?" : rest)
            return Windows.arrange(how, app)
        case "desktop":
            let problem = Windows.desktop(rest)
            target = Screen.frontmost()?.pid
            return problem
        case "pause", "play": return Actions.media(play: verb == "play")
        case "open":
            let rest = Instant.fullName(rest)
            if let problem = Actions.open(["-a", rest]) { return problem }
            return waitForApp { $0.bundle?.deletingPathExtension().lastPathComponent.lowercased() == rest.lowercased()
                || $0.name.lowercased() == rest.lowercased() }
        case "url":
            let address = rest.contains("://") ? rest : "https://" + rest
            if let problem = Actions.open([address]) { return problem }
            let browser = URL(string: address).flatMap { NSWorkspace.shared.urlForApplication(toOpen: $0) }
            return waitForApp { browser == nil || $0.bundle?.standardizedFileURL == browser?.standardizedFileURL }
        case "scroll":
            // scroll down 2 in 14: the part of the window that holds control 14.
            let halves = rest.components(separatedBy: " in ")
            let parts = halves[0].split(separator: " ")
            var place = Picture.windowFrame()
            if halves.count > 1 {
                guard let e = element(halves[1]) else { return "no control \(halves[1])" }
                // A control can reach past the window or lie behind the Dock, where the wheel misses it.
                let seen = e.frame.intersection(place ?? e.frame).intersection(Screen.uncovered(at: e.frame))
                guard seen.width > 2, seen.height > 2 else { return "control \(halves[1]) is hidden; use one higher up" }
                place = seen

            }
            Actions.scroll(parts.first.map(String.init) ?? "down",
                           pages: parts.count > 1 ? Int(parts[1]) ?? 1 : 1, over: place)
            return nil
        case "wait":
            usleep(UInt32(max(0, min(Int(rest) ?? 300, 5000))) * 1000)
            return nil
        default: return "unknown command \(verb)"
        }
    }

    /// `open` returns before the app is in front; typing too early goes to the old app.
    private func waitForApp(_ matches: (Front) -> Bool) -> String? {
        let start = DispatchTime.now()
        while Screen.elapsed(start) < 5000 {
            if let front = Screen.frontmost(), matches(front),
               !Screen.capture(pid: front.pid).elements.isEmpty {
                target = front.pid
                usleep(60_000)
                return nil
            }
            usleep(50_000)
        }
        return "the app did not come to the front"
    }

    /// Waits until two reads agree instead of sleeping for a fixed time.
    private func settle() -> Snapshot {
        let start = DispatchTime.now()
        usleep(80_000)
        var last = Screen.capture()
        while Screen.elapsed(start) < 1500 {
            usleep(80_000)
            let now = Screen.capture()
            if now.text == last.text && !now.elements.isEmpty { return now }
            last = now
        }
        return last
    }
}

/// Commands simple enough to run with no model call.
enum Instant {
    struct Action { let name: String; let run: () -> Void }

    static func match(_ task: String) -> Action? {
        var t = task.lowercased(with: Locale(identifier: "tr_TR"))
            .trimmingCharacters(in: CharacterSet(charactersIn: " .!?"))
        func key(_ k: String) -> Action { Action(name: k) { _ = Actions.keys(k) } }
        func scroll(_ d: String) -> Action {
            Action(name: "scroll \(d)") { Actions.scroll(d, pages: 1, over: Picture.windowFrame()) }
        }
        switch t {
        case "aşağı kaydır", "aşağı in", "scroll down": return scroll("down")
        case "yukarı kaydır", "yukarı çık", "scroll up": return scroll("up")
        case "yeni sekme", "yeni sekme aç", "new tab": return key("cmd+t")
        case "sekmeyi kapat", "close tab": return key("cmd+w")
        case "geri git", "go back": return key("cmd+[")
        case "geri al", "undo": return key("cmd+z")
        case _ where media[t] != nil:
            let play = media[t]!
            return Action(name: play ? "play" : "pause") { _ = Actions.media(play: play) }
        default: break
        }
        // "Safari'yi aç", "Safari aç", "open Safari": only when that app is installed.
        var name: String?
        for ending in [" açar mısın", " açsana", " açabilir misin"] where t.hasSuffix(ending) {
            t = String(t.dropLast(ending.count)) + " aç"
        }
        if t.hasSuffix(" aç") {
            // Only a case ending may follow the apostrophe; "Safari'yi öne getir ve ... aç" is for the model.
            let parts = String(t.dropLast(3)).components(separatedBy: CharacterSet(charactersIn: "'’"))
            if parts.count == 1 || (parts.count == 2 && parts[1].count <= 3) { name = parts[0] }
        } else if t.hasPrefix("open ") { name = String(t.dropFirst(5)) }
        guard let name, let app = installed[fold(fullName(name))] else { return nil }
        return Action(name: "open \(app)") { _ = Actions.open(["-a", app]) }
    }

    /// Turkish lowercasing maps I to ı, so compare with every i written the same way.
    private static func fold(_ s: String) -> String {
        s.lowercased().replacingOccurrences(of: "ı", with: "i").replacingOccurrences(of: "i̇", with: "i")
    }

    /// Media commands, and whether they mean play.
    private static let media: [String: Bool] = {
        var all = ["pause video": false, "stop video": false, "pause music": false, "stop music": false]
        for what in ["videoyu", "müziği", "şarkıyı"] {
            for verb in ["durdur", "duraklat", "kes"] { all["\(what) \(verb)"] = false }
            for verb in ["devam", "oynat", "sürdür"] { all["\(what) \(verb)"] = true }
        }
        return all
    }()

    /// A media command at the end of longer speech, for example after words from the video itself.
    static func mediaCommand(endingIn words: String) -> String? {
        let last = words.lowercased(with: Locale(identifier: "tr_TR"))
            .split { !$0.isLetter }.suffix(2).joined(separator: " ")
        return last.contains(" ") && media[last] != nil ? last : nil
    }

    /// The full name of an app the user or the model named in short, such as Chrome or Teams.
    static func fullName(_ short: String) -> String {
        let wanted = fold(short)
        if let exact = installed[wanted] { return exact }
        let close = installed.filter { $0.key.split(separator: " ").contains(Substring(wanted)) }
        return close.count == 1 ? close.first!.value : short
    }

    static var appNames: [String] { Array(installed.values) }

    private static let installed: [String: String] = {
        var apps: [String: String] = [:]
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        for folder in ["/Applications", "/System/Applications", "/System/Applications/Utilities",
                       "/System/Cryptexes/App/System/Applications", "\(home)/Applications"] {
            for file in (try? FileManager.default.contentsOfDirectory(atPath: folder)) ?? []
            where file.hasSuffix(".app") {
                let name = String(file.dropLast(4))
                apps[fold(name)] = name
            }
        }
        return apps
    }()
}

enum Picture {
    static func windowFrame() -> CGRect? {
        guard let pid = Screen.frontmost()?.pid else { return nil }
        let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID)
            as? [[String: Any]] ?? []
        for info in list where info[kCGWindowOwnerPID as String] as? pid_t == pid
            && info[kCGWindowLayer as String] as? Int == 0 {
            if let bounds = info[kCGWindowBounds as String] as? NSDictionary,
               let frame = CGRect(dictionaryRepresentation: bounds), frame.width > 100 { return frame }
        }
        return nil
    }

    static func capture() -> (data: Data, frame: CGRect, scale: CGFloat)? {
        guard let frame = windowFrame() else { return nil }
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("otag-\(UUID().uuidString).png")
        defer { try? FileManager.default.removeItem(at: file) }
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
        p.arguments = ["-x", "-R\(Int(frame.minX)),\(Int(frame.minY)),\(Int(frame.width)),\(Int(frame.height))", file.path]
        guard (try? p.run()) != nil else { return nil }
        p.waitUntilExit()
        guard let source = CGImageSourceCreateWithURL(file as CFURL, nil),
              let image = CGImageSourceCreateImageAtIndex(source, 0, nil) else { return nil }
        let scale = min(1, 1280 / max(frame.width, frame.height))
        let w = Int(frame.width * scale), h = Int(frame.height * scale)
        guard let context = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpaceCreateDeviceRGB(),
                                      bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        context.interpolationQuality = .high
        context.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        guard let small = context.makeImage(),
              let data = NSBitmapImageRep(cgImage: small)
                .representation(using: .jpeg, properties: [.compressionFactor: 0.7]) else { return nil }
        return (data, frame, scale)
    }
}
