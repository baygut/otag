import AppKit
import AVFoundation
import Carbon.HIToolbox
import Combine
import SwiftUI

setvbuf(stdout, nil, _IOLBF, 0)
// Writing to a helper that has died must fail, not end the app.
signal(SIGPIPE, SIG_IGN)

func option(_ name: String) -> String? {
    guard let i = CommandLine.arguments.firstIndex(of: name), i + 1 < CommandLine.arguments.count else { return nil }
    return CommandLine.arguments[i + 1]
}

final class App: NSObject, NSApplicationDelegate {
    let agent: Agent
    let work = DispatchQueue(label: "otag.agent")
    lazy var hud = Hud()
    let jobs = Jobs()
    lazy var store = Store()
    private lazy var home = HomeWindow { [unowned self] in
        AnyView(HomeView(store: self.store, jobs: self.jobs, hud: self.hud.model,
                         renew: { self.renewBrain(); self.jobs.renew() }, toggle: { self.toggleMute() }, say: { self.submit($0, heard: false) }, open: { self.hud.show($0) }))
    }
    private var jobPanel: GlassPanel?
    private var backdrop: NSWindow?
    private var talking: Timer?
    private var renewal: DispatchWorkItem?
    /// What was done for the current words, for the window.
    private var steps: [String] = []
    private var current = ""
    private var awake: NSObjectProtocol?
    private var jobWatch: AnyCancellable?
    let whisper = Whisper()
    var listener: Listener?
    /// The only sign that the microphone is on, and the only way to quit: there is no Dock icon.
    let menuBar = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    let muteItem = NSMenuItem(title: "", action: #selector(toggleMute), keyEquivalent: "")
    /// Commands waiting or running; the box shows live words only when there are none.
    var busy = 0
    private var lastWords = Date.distantPast
    private var openQuestion = false
    /// Where the mouse was at the first "this" of the current sentence. People point, then move on.
    private var pointedAt: (spot: CGPoint, at: Date)?
    private static let pointing: Set = [
        "bu", "bunu", "buna", "bunun", "bunda", "bundan", "bunlar", "bunları", "burası", "burayı", "buraya", "burada",
        "şu", "şunu", "şuna", "şunun", "şunda", "şundan", "şunlar", "şunları", "şurası", "şurayı", "şuraya", "şurada",
        "this", "that", "here",
    ]

    /// In Accessibility coordinates: from the top left of the main screen.
    private static func mouse() -> CGPoint {
        let p = NSEvent.mouseLocation
        return CGPoint(x: p.x, y: (NSScreen.screens.first?.frame.maxY ?? 0) - p.y)
    }

    private static func points(_ words: String) -> Bool {
        // "Şuna bak" is for the camera; for the pointer they say "cursor'uma bak".
        if Camera.namesPointer(words) { return true }
        if Camera.isMeant(words) { return false }
        return words.lowercased(with: Locale(identifier: "tr_TR")).split { !$0.isLetter }.contains { pointing.contains(String($0)) }
    }

    init(agent: Agent) { self.agent = agent }

    func applicationDidFinishLaunching(_ notification: Notification) {
        guard AXIsProcessTrustedWithOptions(["AXTrustedCheckOptionPrompt": true] as CFDictionary) else {
            print("Waiting for the Accessibility permission (System Settings > Privacy & Security).")
            // The user may take a minute to find the switch; carry on as soon as it is on.
            DispatchQueue.main.asyncAfter(deadline: .now() + 1) { self.waitForPermission() }
            return
        }
        begin()
    }

    private func waitForPermission() {
        if AXIsProcessTrusted() { begin(); return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { self.waitForPermission() }
    }

    private func begin() {
        if CommandLine.arguments.contains("--dump") { // Reads the front window; no model, no actions.
            let s = Screen.capture()
            print(s.text + "\(s.elements.count) controls in \(Int(s.millis)) ms")
            exit(0)
        }
        if !CommandLine.arguments.contains("--dump") { _ = store }
        if let words = option("--job") { tryJob(words); return }
        // Without it the app stays open, so that the user reads why and can choose the other one in the settings.
        var missing: String?
        do { try agent.brain.start() } catch { missing = agent.brain.provider.missing }
        watchEscape()
        Glide.shared.onEnd = { [weak self] why in
            print("  glide ended: \(why)")
            if why == .end { self?.hud.hint(L("Sayfanın ucuna geldim", "That is the end of the page")) }
        }

        let tasks = CommandLine.arguments.indices.filter { CommandLine.arguments[$0] == "--task" }
            .map { CommandLine.arguments[$0 + 1] }
        agent.report = { print($0) }
        if !tasks.isEmpty {
            work.async { [agent, missing] in
                if let problem = missing ?? agent.warmUp() { print(problem); exit(1) }
                // For tests: a picture instead of the camera, which stays closed.
                if let file = option("--picture"), let photo = FileManager.default.contents(atPath: file) { agent.camera = { _ in .picture(photo) } }
                // For tests: words that arrive while the task runs.
                if let words = option("--meanwhile") {
                    DispatchQueue.global().asyncAfter(deadline: .now() + 1.2) { agent.tell(words) }
                }
                let spots = option("--pointer")?.split(separator: ",").compactMap { Double($0) }
                for task in tasks {
                    if let spots, spots.count == 2 { agent.pointer = CGPoint(x: spots[0], y: spots[1]) }
                    print("\n> \(task)")
                    print(agent.run(task))
                }
                if DispatchQueue.main.sync(execute: { Ink.shared.isShowing }) { sleep(5) }
                agent.brain.stop()
                exit(0)
            }
            return
        }
        logToFile()
        buildMenu()
        registerHotKey()
        // Without this macOS puts an app that is never in front to sleep: the orb freezes and jobs crawl.
        awake = ProcessInfo.processInfo.beginActivity(options: [.userInitiatedAllowingIdleSystemSleep], reason: "Listening and background jobs")
        Type.load()
        connectJobs()
        hud.onTyped = { [weak self] text in
            print("\n> \(text)")
            if self?.decide(text) != true { self?.submit(text, heard: false) }
        }
        agent.step = { [weak self] words in DispatchQueue.main.async {
            self?.steps.append(words)
            self?.hud.working(words)
        } }
        whisper.start()
        Settings.shared.onModel = { [weak self] in self?.renewBrain() }
        Settings.shared.onJobModel = { [weak self] in self?.jobs.renew() }
        Settings.shared.onLanguage = { [weak self] in self?.changeLanguage() }
        let earlier = earlier
        work.async { [agent, missing] in
            self.ready(missing ?? agent.warmUp(earlier))
            if let words = option("--say") { // For tests: as if it had been heard.
                DispatchQueue.main.async { self.submit(words, heard: true) }
            }
        }
        // For tests: "--change model=haiku --at 5", as if chosen in the settings.
        if let change = option("--change")?.split(separator: "=").map(String.init), change.count == 2, let at = option("--at").flatMap(Double.init) {
            DispatchQueue.main.asyncAfter(deadline: .now() + at) {
                if change[0] == "language" { Settings.shared.language = change[1] }
                if change[0] == "model" { Settings.shared.model = change[1] }
                if change[0] == "jobs" { Settings.shared.jobModel = change[1] }
                if change[0] == "provider", let provider = Provider(rawValue: change[1]) { Settings.shared.provider = provider }
            }
        }
        if CommandLine.arguments.contains("--backdrop") { showBackdrop() }
        if CommandLine.arguments.contains("--home") { home.show() }
        if CommandLine.arguments.contains("--demo") { demo(); return }
        listen(muted: CommandLine.arguments.contains("--muted") || !Settings.shared.listensAtStart)
    }

    /// What the model should know from before.
    private var earlier: String {
        [store.recent, store.saved.isEmpty ? "" : "Saved in Otag:\n" + store.savedTitles].filter { !$0.isEmpty }.joined(separator: "\n")
    }

    /// Starts the model again with the settings of now, once the running task is over. Waits a moment, as
    /// people try a few choices in a row.
    private func renewBrain() {
        renewal?.cancel()
        let item = DispatchWorkItem { [weak self] in
            guard let self else { return }
            let earlier = self.earlier, provider = Settings.shared.provider, model = Settings.shared.model, effort = Settings.shared.effort
            self.work.async { [agent = self.agent] in
                if agent.brain.provider != provider {
                    agent.brain.stop()
                    agent.brain = provider.brain()
                }
                (agent.brain.model, agent.brain.effort) = (model, effort)
                do { try agent.brain.restart() } catch { print("Cannot start \(provider.name): \(error)"); self.ready(provider.missing); return }
                self.ready(agent.warmUp(earlier))
            }
        }
        renewal = item
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.8, execute: item)
    }

    /// After the first answer, or without one.
    private func ready(_ problem: String?) {
        print(problem ?? "Ready (\(agent.brain.provider.name), \(agent.brain.model), \(agent.brain.effort)).")
        DispatchQueue.main.async {
            Settings.shared.trouble = problem
            if let problem { self.hud.say(problem, .problem) }
        }
    }

    /// For tests: "--job WORDS --approve yes|no" does one background job in the terminal, without any window.
    private func tryJob(_ words: String) {
        jobs.onNews = { [jobs] job in
            guard job.state == .approval, let approval = job.approval else { print("\(job.state): \(job.text)\n  steps: \(job.trail)"); jobs.shutDown(); exit(0) }
            print("  asks: \(approval.service), \(approval.action), \(approval.details)")
            jobs.decide(job, option("--approve") == "yes")
        }
        jobs.start("Test", words, lookup: CommandLine.arguments.contains("--lookup"))
    }

    private func changeLanguage() {
        print("Language: \(Settings.shared.language)")
        let muted = listener?.isMuted ?? false
        buildMenu()
        showMuted(muted)
        renewBrain()
        jobs.renew()
        guard let old = listener else { return }
        old.stop()
        whisper.start()
        listen(muted: muted)
    }

    /// A plain backdrop, so that pictures for tests show nothing of the user's screen.
    private func showBackdrop() {
        let back = NSWindow(contentRect: NSScreen.main!.frame, styleMask: .borderless, backing: .buffered, defer: false)
        back.contentView = NSHostingView(rootView: Color(hex: CommandLine.arguments.contains("--dark") ? 0x2B2B2B : 0xD8D8D8))
        back.level = NSWindow.Level(rawValue: 2)
        back.ignoresMouseEvents = true
        back.isReleasedWhenClosed = false
        back.orderFrontRegardless()
        backdrop = back
    }

    /// Fills every part of the interface with samples, to look at it.
    private func demo() {
        showBackdrop()
        hud.setResting(.idle)
        // --tour walks the orb through its states in the middle of the screen, away from a running Otag.
        if CommandLine.arguments.contains("--tour") {
            let moods: [(Mood, Bool)] = [(.idle, false), (.idle, true), (.working, false), (.question, false), (.muted, false), (.problem, false)]
            for (i, item) in moods.enumerated() {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.3 + Double(i) * 1.5) {
                    self.hud.model.mood = item.0
                    self.hud.model.text = ""
                    self.talking?.invalidate()
                    if item.1 {
                        self.talking = Timer.scheduledTimer(withTimeInterval: 0.04, repeats: true) { _ in
                            let t = Date().timeIntervalSinceReferenceDate
                            self.hud.setLevel(0.7, (0..<5).map { 0.5 + 0.45 * sin(t * (6 + Double($0) * 1.9) + Double($0)) })
                        }
                    } else { self.hud.model.level = 0 }
                }
            }
            return
        }
        if CommandLine.arguments.contains("--short") {
            DispatchQueue.main.asyncAfter(deadline: .now() + 5) { self.hud.say("İkinci cevap da net gelmeli.", for: 1.2) }
        }
        hud.say("Üç toplantın var. İlki 10.00'da, tasarım ekibiyle.", for: CommandLine.arguments.contains("--short") ? 3 : 60)
        let samples: [(String, Job.State, String, String)] = [
            ("Haftalık rapor taslağı", .done, "", "- 4 iş bitti, 2 iş sürüyor\n- En büyük risk: test ortamı\n- Sonraki adım: gözden geçirme"),
            ("Uçak bileti araştır", .working, "Webde arıyor", ""), ("Ekibe özet gönder", .approval, "Onayını bekliyor", "")]
        for (i, sample) in samples.enumerated() {
            let job = Job(id: 90 + i, title: sample.0)
            (job.state, job.step, job.text) = (sample.1, sample.2, sample.3)
            if job.state == .approval {
                job.approval = Job.Approval(request: "", service: "Gmail", action: "send message",
                                            details: [("to", "ekip@example.com"), ("subject", "Haftalık özet"), ("body", "Merhaba, bu haftanın özeti ektedir.")], input: [:])
            }
            jobs.all.insert(job, at: 0)
        }
        showJobs(true)
        if let kind = option("--ask") {
            showJobs(false)
            jobs.all = []
            hud.rest()
            let job = Job(id: 70, title: "Örnek")
            job.state = .approval
            job.approval = kind == "delete" ? Job.Approval(request: "", service: "Google Drive", action: "delete file", details: [("file_name", "Eski sunum taslağı.pdf"), ("id", "1xY7")], input: [:])
                : kind == "mail" ? Job.Approval(request: "", service: "Gmail", action: "send message", details: [("body", "Merhaba,\n\nBu haftanın özeti ekte. Üç iş bitti, ikisi sürüyor. En büyük risk test ortamı, pazartesi netleşecek.\n\nİyi hafta sonları"), ("subject", "Haftalık özet"), ("to", "[\"ekip@example.com\",\"ali@example.com\"]")], input: [:])
                : Job.Approval(request: "", service: "chat", action: "send message", details: [("text", "evet, onda görüşürüz"), ("to", "Ali")], input: [:])
            jobs.all = [job]
            return
        }
        if let words = option("--words") { hud.say(words, for: 60); showJobs(false); return }
        hud.show(Card(kind: .text, title: "Tanıtım paragrafı", body: "Otag, Mac'inde sesle çalışan bir yardımcıdır. Sen işine devam ederken verdiğin görevleri arka planda yürütür ve sonucu önüne getirir."))
        if CommandLine.arguments.contains("--more") {
            hud.show(Card(kind: .table, title: "Karşılaştırma", body: "Model | Hız | Fiyat\nA | Hızlı | 10\nB | Orta | 6"))
            hud.show(Card(kind: .choices, title: "Hangisi olsun?", body: "İlk taslak\nKısa hali\nDaha resmi"))
        }
    }

    private func listen(muted: Bool) {
        let listener = Listener(locale: option("--locale") ?? Settings.speech, hints: Instant.appNames + ["mouse", "cursor", "imleç", "mouse'uma bak", "cursor'uma bak", "şuna bak"], whisper: whisper)
        self.listener = listener
        listener.onPartial = { [weak self] words in
            DispatchQueue.main.async {
                guard let self else { return }
                self.lastWords = Date()
                if self.busy == 0, Camera.isMeant(words) { self.hud.camera.getReady() }
                if self.pointedAt == nil, App.points(words) { self.pointedAt = (App.mouse(), Date()) }
                if self.busy > 0 { if App.isStop(words) { self.agent.stop() } } else {
                    self.hud.listening()
                }
            }
        }
        listener.onPause = { [weak self] in DispatchQueue.main.async { self?.hud.working() } }
        // While the page flows, a "dur" must not wait for a pause.
        listener.urgent = { Glide.shared.isOn && Glide.word(endingIn: $0) != nil ? $0 : Instant.mediaCommand(endingIn: $0) }
        listener.inHurry = { Glide.shared.isOn }
        listener.isClear = { App.isStop($0) || Camera.isMeant($0) || Glide.request($0) != nil || Instant.match($0) != nil }
        listener.onUtterance = { [weak self] words, delay, other, unsure in
            DispatchQueue.main.async { self?.hear(words, delay, other, unsure) }
        }
        listener.onLevel = { [weak self] in self?.hud.setLevel($0, $1) }
        listener.onProblem = { [weak self] problem in
            print(problem)
            DispatchQueue.main.async {
                self?.hud.setResting(.problem)
                self?.hud.say(L("Ses sorunu: \(problem)", "Sound problem: \(problem)"), .problem)
            }
        }
        let file = option("--voice-file").map { URL(fileURLWithPath: $0) }
        Task { [weak self] in
            if file == nil, await !AVCaptureDevice.requestAccess(for: .audio) {
                listener.onProblem(L("mikrofon izni yok (Sistem Ayarları > Gizlilik ve Güvenlik > Mikrofon)", "no permission for the microphone (System Settings > Privacy & Security > Microphone)"))
                return
            }
            do {
                try await listener.start(file: file)
                print("Listening")
                await MainActor.run {
                    self?.hud.setResting(.idle)
                    // An update must not turn a microphone back on that the user had turned off.
                    if let wait = option("--unmute-at").flatMap(Double.init) { // For tests.
                        DispatchQueue.main.asyncAfter(deadline: .now() + wait) { self?.setMuted(false, by: "test") }
                    }
                    if muted { self?.setMuted(true, by: "start") }
                }
            } catch { listener.onProblem(error.localizedDescription) }
        }
    }

    private static func plain(_ words: String) -> String {
        words.lowercased(with: Locale(identifier: "tr_TR")).trimmingCharacters(in: CharacterSet(charactersIn: " .,!?"))
    }

    private static func isStop(_ words: String) -> Bool {
        let said = plain(words).split { !$0.isLetter }.map(String.init)
        let stops: Set = ["dur", "durdur", "iptal", "stop", "yeter", "cancel"]
        // "Dur ya, tamam dur" is a stop; "müziği durdur" is a task.
        let filler: Set = ["ya", "tamam", "bi", "bir", "dakika", "saniye", "artık", "lütfen", "hayır", "yok", "ok", "okay", "please", "now", "it"]
        return said.contains { stops.contains($0) } && said.allSatisfy { stops.contains($0) || filler.contains($0) }
    }

    private func hear(_ words: String, _ delay: Double, _ other: String?, _ unsure: Bool) {
        print("\n> heard: \(words)   (\(String(format: "%.2f", delay))s after the last sound)\(other.map { "   other: \($0)" } ?? "")")
        // Only from this sentence: an older one may have been dropped without being used.
        let point = pointedAt.flatMap { -$0.at.timeIntervalSinceNow < 12 ? $0.spot : nil }
        pointedAt = nil
        // It opened for words that turned out to mean something else.
        if hud.camera.isAhead, !Camera.isMeant(words) { hud.camera.close() }
        if hud.camera.isOpen {
            let said = App.plain(words)
            if App.isStop(words) || ["vazgeç", "hayır", "kapat", "cancel"].contains(said) { hud.camera.cancel(); return }
        }
        if decide(words, other: other, unsure: unsure, before: delay) { return }
        // "yukarı" acted at once; the rest of "yukarı kaydır" comes a moment later.
        if Glide.shared.isOn, Glide.shared.isRest(words) { return }
        if Glide.shared.isOn, let word = Glide.word(endingIn: words) {
            print("  glide: \(word)")
            Glide.shared.apply(word)
            return
        }
        if App.isStop(words), Glide.shared.justEnded, busy == 0 { hud.rest(); return }
        if App.isStop(words) {
            if busy > 0 { agent.stop(); return }
            // Nothing to stop here, so they mean what is playing.
            if !CommandLine.arguments.contains("--dry") { _ = Actions.media(play: false) }
            hud.hint(L("Duraklattım", "Paused"))
            return
        }
        if ["stop listening", "pause listening"].contains(App.plain(words)) || ["dinlemeyi", "mikrofonu"].contains(where: { what in
            ["bırak", "kapat", "durdur", "duraklat", "kes"].contains { App.plain(words) == "\(what) \($0)" } }) {
            setMuted(true, by: "voice")
            return
        }
        // A media key does not disturb a running task, so it need not go through it.
        if Instant.mediaCommand(endingIn: words) != nil, let action = Instant.match(words) {
            print("  instant: \(action.name)")
            if !CommandLine.arguments.contains("--dry") { action.run() }
            hud.hint(action.name == "play" ? L("Devam ettirdim", "Playing") : L("Duraklattım", "Paused"))
            return
        }
        if App.points(words) || (point != nil && !Camera.isMeant(words)) { agent.pointer = point ?? App.mouse() }
        submit(words, heard: true, other: other, unsure: unsure)
    }

    /// A yes or no to what waits under the orb.
    private func decide(_ words: String, other: String? = nil, unsure: Bool = false, before: Double = 0) -> Bool {
        let waiting = hud.model.approvals
        guard !waiting.isEmpty else { return false }
        guard let yes = Verdict.of(words, other: other, unsure: unsure) else {
            // Nearly a yes. Say what is missing instead of guessing or keeping quiet.
            guard Verdict.agrees(words) || Verdict.of(words) == true || other.map({ Verdict.of($0) == true }) == true else { return false }
            print("  not a full yes")
            hud.say(L("Onaylıyorsan \"onaylıyorum\" de ya da düğmeye bas.", "If that was a yes, say \"approve\" or use the button."), .question, for: 5)
            return true
        }
        // The sentence must have begun after the card could be read.
        let spoken = before + Double(words.count) * 0.06
        guard -hud.askedAt.timeIntervalSinceNow - spoken > 0.6 else { print("  said before the approval was shown"); return true }
        guard waiting.count == 1, let job = waiting.first else {
            hud.hint(L("Birden fazla onay var, hangisi olduğunu düğmeyle seç.", "More than one approval is waiting. Pick it with its button."), .question)
            return true
        }
        print("  by voice: \(yes ? "yes" : "no")")
        jobs.decide(job, yes)
        hud.hint(yes ? L("Onayladın, yapıyorum", "Approved, doing it") : L("Tamam, yapmıyorum", "All right, I will not"))
        return true
    }

    private func submit(_ task: String, heard: Bool, other: String? = nil, unsure: Bool = false) {
        openQuestion = false
        Ink.shared.clearMarks()
        // Whatever comes next needs a page that stands still.
        Glide.shared.stop(.asked)
        if busy == 0, let request = Glide.request(task) {
            print("  glide: \(request.up ? "up" : "down") \(Int(request.speed))")
            glide(request, Picture.windowFrame())
            return
        }
        hud.working()
        let note = (other.map { "Second recognizer: \($0)" } ?? "") + (unsure ? " Recognition was unsure." : "")
        if busy > 0 { agent.tell(note.isEmpty ? task : "\(task) (\(note))"); return }
        perform(task) { agent in
            if !heard { usleep(60_000) }
            return agent.run(task, heard: heard, note: note)
        }
    }

    private func glide(_ request: Glide.Request, _ place: CGRect?) {
        if !CommandLine.arguments.contains("--dry") { Glide.shared.start(request, over: place) }
        hud.hint(L("Kayıyor. Durması için \"dur\" de.", "Scrolling. Say \"stop\" to stop."))
    }

    private func perform(_ words: String, _ job: @escaping (Agent) -> Agent.Outcome?) {
        if busy == 0 { steps = [] }
        current = words
        busy += 1
        work.async { [agent, weak self] in
            let outcome = job(agent)
            DispatchQueue.main.async {
                guard let self else { return }
                self.busy -= 1
                // Said in the moment between the last step and now.
                let late = self.busy == 0 ? agent.takeMail() : []
                if !late.isEmpty { self.submit(late.joined(separator: " "), heard: true) } else if let outcome {
                    self.present(outcome, words)
                }
            }
        }
    }

    private func present(_ outcome: Agent.Outcome, _ words: String) {
        openQuestion = false
        switch outcome {
        case .answer(let text):
            print("answer: \(text)")
            store.add(user: words, otag: text, app: agent.place, steps: steps)
            hud.say(text.isEmpty ? L("Tamam", "OK") : text)
        case .question(let text):
            openQuestion = true
            print("question: \(text)")
            store.add(user: words, otag: text, asked: true, app: agent.place, steps: steps)
            hud.say(text, .question)
        case .more:
            hud.say(L("Devam et, dinliyorum", "Go on, I am listening"), .question, for: 8)
            finishLater(words)
        case .ignored:
            // Silence would look like a fault.
            hud.say(L("Bana değil sandım. Banaysa \"sana dedim\" de.", "I thought that was not for me. If it was, say \"I meant you\"."), .muted, for: 3.5)
        case .stopped: hud.hint(L("Durdum", "Stopped"))
        case .problem(let text): hud.say(L("Olmadı: \(text)", "That failed: \(text)"), .problem)
        }
    }

    // MARK: - Background jobs and cards

    private func connectJobs() {
        jobs.prepare()
        hud.onChoice = { [weak self] in
            print("\n> chose: \($0)")
            self?.submit($0, heard: false)
        }
        hud.onClick = { [weak self] in self?.setMuted(self?.listener?.isMuted == false, by: "orb") }
        jobs.onNews = { [weak self] job in
            guard let self else { return }
            // It shows by itself under the orb.
            if job.state == .approval { return }
            if job.isLookup {
                print("looked up: \(job.text)")
                self.store.answer(job.words, job.text, steps: job.trail)
                // A task on the screen keeps its place there; then the answer goes on a card.
                if self.busy > 0 { self.hud.show(Card(kind: .text, title: job.title, body: job.text)) } else {
                    self.hud.say(job.state == .failed ? L("Bakamadım: \(job.text)", "I could not look it up: \(job.text)") : job.text, job.state == .question ? .question : job.state == .failed ? .problem : .idle)
                }
                return
            }
            self.showJobs(true)
            guard self.busy == 0 else { return }
            switch job.state {
            case .done: self.hud.hint(L("\(job.title): bitti", "\(job.title): done"))
            case .failed: self.hud.hint(L("\(job.title): olmadı", "\(job.title): failed"), .problem)
            case .question: self.hud.say(job.text, .question)
            default: break
            }
        }
        jobs.onEnd = { [weak self] job in if !job.isLookup { self?.store.add(job, ok: job.state == .done) } }
        hud.carry.onRest = { [weak self] in if self?.jobPanel != nil { self?.showJobs(false); self?.showJobs(true) } }
        hud.onDecision = { [weak self] in self?.jobs.decide($0, $1) }
        jobWatch = jobs.objectWillChange.sink { [weak self] in
            DispatchQueue.main.async { self.map { 
                $0.hud.model.jobs = $0.jobs.listed.filter(\.isOpen).count
                $0.hud.follow(looking: $0.jobs.all.contains { $0.isLookup && ($0.state == .starting || $0.state == .working) }, approvals: $0.jobs.all.filter { $0.approval != nil }.reversed())
            } }
        }
        agent.jobs = { [weak self] in
            let text = DispatchQueue.main.sync { self?.jobs.summary ?? "" }
            return text.isEmpty ? "" : "Background jobs:\n\(text)\n"
        }
        agent.closeCamera = { [weak self] in DispatchQueue.main.async { self?.hud.camera.close() } }
        agent.camera = { [weak self] hint in
            let wait = DispatchSemaphore(value: 0)
            var result = Camera.Result.cancelled
            DispatchQueue.main.async {
                guard let self else { wait.signal(); return }
                self.hud.camera.look(hint) { result = $0; wait.signal() }
            }
            wait.wait()
            return result
        }
        agent.drawing = { [weak self] title in
            DispatchQueue.main.sync {
                let found = title.isEmpty ? Ink.shared.picture().map { (title: L("Çizim", "Drawing"), png: $0) } ?? self?.store.drawing("") : self?.store.drawing(title)
                return found.flatMap { one in Ink.onPaper(one.png).map { (one.title, $0) } }
            }
        }
        agent.show = { [weak self] what in DispatchQueue.main.async { self?.put(what) } }
    }

    private func put(_ what: Agent.Show) {
        switch what {
        case .job(let title, let instructions):
            jobs.start(title, instructions)
            showJobs(true)
        case .check(let title, let instructions): jobs.start(title, instructions, lookup: true).words = current
        case .tell(let id, let text): if let job = jobs.all.first(where: { $0.id == id }) { jobs.answer(job, text) }
        case .stopJob(let id): if let job = jobs.all.first(where: { $0.id == id }) { jobs.stop(job) }
        case .card(let card):
            print("  card \(card.kind): \(card.title)")
            hud.show(card)
        case .jobs(let on): showJobs(on)
        case .closeCards: hud.closeCards()
        case .save(let title, let text):
            store.save(title, text)
            print("  saved: \(title)")
        case .saveDrawing(let title):
            store.save(title.isEmpty ? L("Çizim", "Drawing") : title, "", picture: Ink.shared.picture())
            print("  saved a drawing: \(title)")
        case .remember(let name, let meaning):
            store.remember(name, meaning)
            steps.append(L("Aklıma yazdım: \(name)", "Remembered: \(name)"))
            print("  remembered \(name): \(meaning)")
        case .forget(let name):
            store.forget(name)
            print("  forgot \(name)")
        case .home: home.show()
        case .glide(let request, let place): glide(request, place)
        }
    }

    private func showJobs(_ on: Bool) {
        if !on {
            if let panel = jobPanel {
                panel.ignoresMouseEvents = true
                panel.fade(to: 0, over: 0.28) { panel.orderOut(nil) }
            }
            jobPanel = nil
        } else if jobPanel == nil {
            // On the other side when the orb and its answers are on the right.
            let taken = hud.carry.home.x > GlassPanel.stageSize.width - 560 && hud.carry.home.y < GlassPanel.stageSize.height * 0.55
            let panel = GlassPanel(taken ? .topLeft(dx: 14, dy: 14) : .topRight(dx: 14, dy: 14), clicks: true) {
                JobPanel(jobs: jobs, close: { [weak self] in self?.showJobs(false) }, open: { [weak self] job in
                    self?.hud.show(Card(kind: .text, title: job.title, body: job.text))
                })
            }
            jobPanel = panel
            panel.alphaValue = 0
            panel.orderFrontRegardless()
            panel.fade(to: 1, over: 0.22)
        }
    }

    /// A cut-off request must not hang: if nothing follows, act on it or ask.
    private func finishLater(_ words: String) {
        DispatchQueue.main.asyncAfter(deadline: .now() + 4) { [weak self] in
            guard let self, self.busy == 0 else { return }
            if -self.lastWords.timeIntervalSinceNow < 2.5 { self.finishLater(words); return }
            self.perform(words) { $0.runUnfinished() }
        }
    }

    /// An app opened from Finder has no terminal. Holds only the current run.
    private func logToFile() {
        guard isatty(STDOUT_FILENO) == 0, option("--voice-file") == nil else { return }
        let path = FileManager.default.homeDirectoryForCurrentUser.path + "/Library/Logs/Otag.log"
        freopen(path, "w", stdout)
        setvbuf(stdout, nil, _IOLBF, 0)
    }

    private func buildMenu() {
        muteItem.menu?.removeItem(muteItem) // It moves to the new menu when the language changes.
        let menu = NSMenu()
        let open = NSMenuItem(title: L("Otag'ı aç", "Open Otag"), action: #selector(showHome), keyEquivalent: "o")
        open.target = self
        menu.addItem(open)
        menu.addItem(.separator())
        muteItem.target = self
        menu.addItem(muteItem)
        menu.addItem(.separator())
        menu.addItem(withTitle: L("Otag'dan çık", "Quit Otag"), action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        menuBar.menu = menu
        showMuted(false)
    }

    @objc private func showHome() { home.show() }

    /// Opening the app again, from Finder, the Dock or Spotlight, shows its window.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows: Bool) -> Bool {
        home.show()
        return false
    }

    @objc private func toggleMute() { setMuted(listener?.isMuted == false, by: "menu") }

    private func setMuted(_ on: Bool, by source: String) {
        listener?.setMuted(on)
        pointedAt = nil
        showMuted(on)
        print("\(on ? "Muted" : "Listening again") (\(source))")
        hud.setResting(on ? .muted : .idle)
        hud.hint(on ? L("Dinlemiyorum. Küreye tıklayınca dinlerim.", "Not listening. Click the orb and I will.") : L("Dinliyorum", "Listening"), on ? .muted : .idle)
    }

    private func showMuted(_ on: Bool) {
        menuBar.button?.image = MenuIcon.image(muted: on)
        menuBar.button?.setAccessibilityLabel(on ? L("Otag dinlemiyor", "Otag is not listening") : L("Otag dinliyor", "Otag is listening"))
        muteItem.title = on ? L("Dinlemeye başla", "Start listening") : L("Dinlemeyi duraklat", "Pause listening")
    }

    func applicationWillTerminate(_ notification: Notification) {
        agent.brain.stop()
        whisper.stop()
        jobs.shutDown()
        store.writeNow()
    }

    /// Closing the window must not stop the assistant.
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    func show() {
        if listener?.isMuted == true { setMuted(false, by: "shortcut") }
        hud.startTyping()
    }

    private func watchEscape() {
        NSEvent.addGlobalMonitorForEvents(matching: .keyDown) { [agent, weak self] event in
            guard !Actions.isOurs(event) else { return }
            Glide.shared.stop(.user)
            if event.keyCode == 53 { agent.stop(); Ink.shared.clear(); self?.hud.camera.cancel() }
        }
        // Once the user scrolls or clicks, a drawing no longer sits on what it points at.
        NSEvent.addGlobalMonitorForEvents(matching: [.scrollWheel, .leftMouseDown]) { event in
            Ink.shared.clearMarks()
            // The user's own wheel or click takes over.
            if !Actions.isOurs(event) { Glide.shared.stop(.user) }
        }
    }

    private func registerHotKey() {
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, _, data in
            Unmanaged<App>.fromOpaque(data!).takeUnretainedValue().show()
            return noErr
        }, 1, &spec, Unmanaged.passUnretained(self).toOpaque(), nil)
        var ref: EventHotKeyRef?
        let result = RegisterEventHotKey(UInt32(kVK_Space), UInt32(controlKey | optionKey),
                                         EventHotKeyID(signature: 0x44495645, id: 1),
                                         GetApplicationEventTarget(), 0, &ref)
        if result != noErr { print("Control+Option+Space is taken by another app (\(result)).") }
    }
}

let delegate = App(agent: Agent(brain: Settings.shared.provider.brain(), dry: CommandLine.arguments.contains("--dry")))
let application = NSApplication.shared
application.setActivationPolicy(.accessory)
application.delegate = delegate
application.run()
