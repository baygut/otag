import AppKit
import AVFoundation
import Carbon.HIToolbox
import Combine
import SwiftUI

setvbuf(stdout, nil, _IOLBF, 0)

func option(_ name: String) -> String? {
    guard let i = CommandLine.arguments.firstIndex(of: name), i + 1 < CommandLine.arguments.count else { return nil }
    return CommandLine.arguments[i + 1]
}

final class App: NSObject, NSApplicationDelegate {
    let agent: Agent
    let work = DispatchQueue(label: "otag.agent")
    lazy var hud = Hud()
    let jobs = Jobs()
    let cards = Cards()
    private var jobPanel: GlassPanel?
    private var backdrop: NSWindow?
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
        words.lowercased(with: Locale(identifier: "tr_TR")).split { !$0.isLetter }.contains { pointing.contains(String($0)) }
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
        do { try agent.brain.start() } catch { print("Cannot start claude: \(error)"); exit(1) }
        watchEscape()

        let tasks = CommandLine.arguments.indices.filter { CommandLine.arguments[$0] == "--task" }
            .map { CommandLine.arguments[$0 + 1] }
        agent.report = { print($0) }
        if !tasks.isEmpty {
            work.async { [agent] in
                agent.warmUp()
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
        Type.load()
        connectJobs()
        hud.onTyped = { [weak self] text in
            print("\n> \(text)")
            self?.submit(text, heard: false)
        }
        agent.step = { [weak self] words in DispatchQueue.main.async { self?.hud.working(words) } }
        whisper.start()
        work.async { [agent] in
            agent.warmUp()
            print("Ready (\(agent.brain.model)).")
            if let words = option("--say") { // For tests: as if it had been heard.
                DispatchQueue.main.async { self.submit(words, heard: true) }
            }
        }
        if CommandLine.arguments.contains("--backdrop") { showBackdrop() }
        if CommandLine.arguments.contains("--demo") { demo(); return }
        listen()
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
        cards.show(Card(kind: .text, title: "Tanıtım paragrafı", body: "Otag, Mac'inde sesle çalışan bir yardımcıdır. Sen işine devam ederken verdiğin görevleri arka planda yürütür ve sonucu önüne getirir."))
        if CommandLine.arguments.contains("--more") {
            cards.show(Card(kind: .table, title: "Karşılaştırma", body: "Model | Hız | Fiyat\nA | Hızlı | 10\nB | Orta | 6"))
            cards.show(Card(kind: .choices, title: "Hangisi olsun?", body: "İlk taslak\nKısa hali\nDaha resmi"))
        }
    }

    private func listen() {
        let listener = Listener(locale: option("--locale") ?? "tr-TR", hints: Instant.appNames, whisper: whisper)
        self.listener = listener
        listener.onPartial = { [weak self] words in
            DispatchQueue.main.async {
                guard let self else { return }
                self.lastWords = Date()
                if self.pointedAt == nil, App.points(words) { self.pointedAt = (App.mouse(), Date()) }
                if self.busy > 0 { if App.isStop(words) { self.agent.stop() } } else {
                    self.hud.listening()
                }
            }
        }
        listener.urgent = { Instant.mediaCommand(endingIn: $0) }
        listener.isClear = { App.isStop($0) || Instant.match($0) != nil }
        listener.onUtterance = { [weak self] words, delay, other, unsure in
            DispatchQueue.main.async { self?.hear(words, delay, other, unsure) }
        }
        listener.onLevel = { [weak self] in self?.hud.setLevel($0) }
        listener.onProblem = { [weak self] problem in
            print(problem)
            DispatchQueue.main.async {
                self?.hud.setResting(.problem)
                self?.hud.say("Ses sorunu: \(problem)", .problem)
            }
        }
        let file = option("--voice-file").map { URL(fileURLWithPath: $0) }
        Task { [weak self] in
            if file == nil, await !AVCaptureDevice.requestAccess(for: .audio) {
                listener.onProblem("mikrofon izni yok (Sistem Ayarları > Gizlilik ve Güvenlik > Mikrofon)")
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
                    if CommandLine.arguments.contains("--muted") { self?.setMuted(true, by: "start") }
                }
            } catch { listener.onProblem(error.localizedDescription) }
        }
    }

    private static func plain(_ words: String) -> String {
        words.lowercased(with: Locale(identifier: "tr_TR")).trimmingCharacters(in: CharacterSet(charactersIn: " .,!?"))
    }

    private static func isStop(_ words: String) -> Bool {
        let said = plain(words).split { !$0.isLetter }.map(String.init)
        let stops: Set = ["dur", "durdur", "iptal", "stop", "yeter"]
        // "Dur ya, tamam dur" is a stop; "müziği durdur" is a task.
        let filler: Set = ["ya", "tamam", "bi", "bir", "dakika", "saniye", "artık", "lütfen", "hayır", "yok"]
        return said.contains { stops.contains($0) } && said.allSatisfy { stops.contains($0) || filler.contains($0) }
    }

    private func hear(_ words: String, _ delay: Double, _ other: String?, _ unsure: Bool) {
        print("\n> heard: \(words)   (\(String(format: "%.2f", delay))s after the last sound)\(other.map { "   other: \($0)" } ?? "")")
        // Only from this sentence: an older one may have been dropped without being used.
        let point = pointedAt.flatMap { -$0.at.timeIntervalSinceNow < 12 ? $0.spot : nil }
        pointedAt = nil
        if App.isStop(words) {
            if busy > 0 { agent.stop(); return }
            // Nothing to stop here, so they mean what is playing.
            if !CommandLine.arguments.contains("--dry") { _ = Actions.media(play: false) }
            hud.hint("Duraklattım")
            return
        }
        if ["dinlemeyi", "mikrofonu"].contains(where: { what in
            ["bırak", "kapat", "durdur", "duraklat", "kes"].contains { App.plain(words) == "\(what) \($0)" } }) {
            setMuted(true, by: "voice")
            return
        }
        // A media key does not disturb a running task, so it need not go through it.
        if Instant.mediaCommand(endingIn: words) != nil, let action = Instant.match(words) {
            print("  instant: \(action.name)")
            if !CommandLine.arguments.contains("--dry") { action.run() }
            hud.hint(action.name == "play" ? "Devam ettirdim" : "Duraklattım")
            return
        }
        if App.points(words) || point != nil { agent.pointer = point ?? App.mouse() }
        submit(words, heard: true, other: other, unsure: unsure)
    }

    private func submit(_ task: String, heard: Bool, other: String? = nil, unsure: Bool = false) {
        openQuestion = false
        Ink.shared.clearMarks()
        hud.working()
        let note = (other.map { "Second recognizer: \($0)" } ?? "") + (unsure ? " Recognition was unsure." : "")
        if busy > 0 { agent.tell(note.isEmpty ? task : "\(task) (\(note))"); return }
        perform(task) { agent in
            if !heard { usleep(60_000) }
            return agent.run(task, heard: heard, note: note)
        }
    }

    private func perform(_ words: String, _ job: @escaping (Agent) -> Agent.Outcome?) {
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
            hud.say(text.isEmpty ? "Tamam" : text)
        case .question(let text):
            openQuestion = true
            print("question: \(text)")
            hud.say(text, .question)
        case .more:
            hud.say("Devam et, dinliyorum", .question, for: 8)
            finishLater(words)
        case .ignored: hud.rest()
        case .stopped: hud.hint("Durdum")
        case .problem(let text): hud.say("Olmadı: \(text)", .problem)
        }
    }

    // MARK: - Background jobs and cards

    private func connectJobs() {
        jobs.prepare()
        cards.onChoice = { [weak self] in
            print("\n> chose: \($0)")
            self?.submit($0, heard: false)
        }
        hud.onClick = { [weak self] in self?.showJobs(self?.jobPanel == nil) }
        jobs.onNews = { [weak self] job in
            guard let self else { return }
            self.showJobs(true)
            guard self.busy == 0 else { return }
            switch job.state {
            case .done: self.hud.hint("\(job.title): bitti")
            case .failed: self.hud.hint("\(job.title): olmadı", .problem)
            case .approval: self.hud.say("\(job.title) onayını bekliyor", .question, for: 8)
            case .question: self.hud.say(job.text, .question)
            default: break
            }
        }
        jobWatch = jobs.objectWillChange.sink { [weak self] in
            DispatchQueue.main.async { self.map { $0.hud.model.jobs = $0.jobs.all.filter(\.isOpen).count } }
        }
        agent.jobs = { [weak self] in
            let text = DispatchQueue.main.sync { self?.jobs.summary ?? "" }
            return text.isEmpty ? "" : "Background jobs:\n\(text)\n"
        }
        agent.show = { [weak self] what in DispatchQueue.main.async { self?.put(what) } }
    }

    private func put(_ what: Agent.Show) {
        switch what {
        case .job(let title, let instructions):
            jobs.start(title, instructions)
            showJobs(true)
        case .tell(let id, let text): if let job = jobs.all.first(where: { $0.id == id }) { jobs.answer(job, text) }
        case .stopJob(let id): if let job = jobs.all.first(where: { $0.id == id }) { jobs.stop(job) }
        case .card(let card):
            print("  card \(card.kind): \(card.title)")
            cards.show(card)
        case .jobs(let on): showJobs(on)
        case .closeCards: cards.closeAll()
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
            let panel = GlassPanel(.topRight(dx: 14, dy: 14), clicks: true) {
                JobPanel(jobs: jobs, close: { [weak self] in self?.showJobs(false) }, open: { [weak self] job in
                    self?.cards.show(Card(kind: .text, title: job.title, body: job.text))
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
        let menu = NSMenu()
        muteItem.target = self
        menu.addItem(muteItem)
        menu.addItem(.separator())
        menu.addItem(withTitle: "Otag'dan çık", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        menuBar.menu = menu
        showMuted(false)
    }

    @objc private func toggleMute() { setMuted(listener?.isMuted == false, by: "menu") }

    private func setMuted(_ on: Bool, by source: String) {
        listener?.setMuted(on)
        pointedAt = nil
        showMuted(on)
        print("\(on ? "Muted" : "Listening again") (\(source))")
        hud.setResting(on ? .muted : .idle)
        hud.hint(on ? "Dinlemiyorum. Control+Option+Space ile devam et." : "Dinliyorum", on ? .muted : .idle)
    }

    private func showMuted(_ on: Bool) {
        menuBar.button?.image = MenuIcon.image(muted: on)
        menuBar.button?.setAccessibilityLabel(on ? "Otag dinlemiyor" : "Otag dinliyor")
        muteItem.title = on ? "Dinlemeye başla" : "Dinlemeyi duraklat"
    }

    func applicationWillTerminate(_ notification: Notification) {
        agent.brain.stop()
        whisper.stop()
        jobs.shutDown()
    }

    func show() {
        if listener?.isMuted == true { setMuted(false, by: "shortcut") }
        hud.startTyping()
    }

    private func watchEscape() {
        NSEvent.addGlobalMonitorForEvents(matching: .keyDown) { [agent] event in
            let ours = event.cgEvent?.getIntegerValueField(.eventSourceUserData) == Actions.signature
            if event.keyCode == 53 && !ours { agent.stop(); Ink.shared.clear() }
        }
        // Once the user scrolls or clicks, a drawing no longer sits on what it points at.
        NSEvent.addGlobalMonitorForEvents(matching: [.scrollWheel, .leftMouseDown]) { _ in Ink.shared.clearMarks() }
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

let brain = Brain(model: option("--model") ?? "sonnet", effort: option("--effort") ?? "low")
let delegate = App(agent: Agent(brain: brain, dry: CommandLine.arguments.contains("--dry")))
let application = NSApplication.shared
application.setActivationPolicy(.accessory)
application.delegate = delegate
application.run()
