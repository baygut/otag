import SwiftUI

/// The app's own window: what happened, what is running, what was saved, and what Otag can reach.
final class HomeWindow: NSObject, NSWindowDelegate {
    private var window: NSWindow?
    private let make: () -> AnyView

    init(_ make: @escaping () -> AnyView) { self.make = make }

    func show() {
        if window == nil {
            let new = MainWindow(contentRect: NSRect(x: 0, y: 0, width: 1020, height: 700),
                               styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView], backing: .buffered, defer: false)
            new.title = "Otag"
            new.titleVisibility = .hidden
            new.titlebarAppearsTransparent = true
            // An empty toolbar moves the window's buttons in from the corner, onto the sidebar.
            new.toolbar = NSToolbar()
            new.toolbarStyle = .unified
            new.titlebarSeparatorStyle = .none
            new.isReleasedWhenClosed = false
            new.minSize = NSSize(width: 820, height: 520)
            new.appearance = NSAppearance(named: .darkAqua)
            new.backgroundColor = NSColor(srgbRed: 0.086, green: 0.078, blue: 0.071, alpha: 1)
            new.delegate = self
            // The window decides its size, not the content.
            let host = NSHostingView(rootView: make())
            host.sizingOptions = []
            new.contentView = host
            new.setFrameAutosaveName("OtagHome2")
            if !new.setFrameUsingName("OtagHome2") { new.center() }
            window = new
        }
        // With its window open Otag is a normal app, with a Dock icon; without, it stays out of the way.
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    func windowWillClose(_ notification: Notification) { NSApp.setActivationPolicy(.accessory) }
}

/// Keeps its glass, and so the orb, in full colour when another app is in front: that is when Otag works.
private final class MainWindow: NSWindow {
    @objc(_hasActiveAppearance) private var drawsAsActive: Bool { true }
    @objc(_hasActiveAppearanceIgnoringKeyFocus) private var drawsAsActiveToo: Bool { true }
}

struct HomeView: View {
    enum Page: String, CaseIterable, Identifiable {
        case flow, jobs, saved, known, services, settings
        var id: String { rawValue }
        var title: String { self == .flow ? L("Akış", "Timeline") : self == .jobs ? L("Görevler", "Jobs") : self == .saved ? L("Kaydedilenler", "Saved") : self == .known ? L("Bildiklerim", "What I know") : self == .services ? L("Servisler", "Services") : L("Ayarlar", "Settings") }
        var icon: String { self == .flow ? "text.line.first.and.arrowtriangle.forward" : self == .jobs ? "checklist" : self == .saved ? "bookmark" : self == .known ? "brain" : self == .services ? "puzzlepiece.extension" : "slider.horizontal.3" }
    }

    @ObservedObject var store: Store
    @ObservedObject var jobs: Jobs
    @ObservedObject var hud: Hud.Model
    @StateObject private var services = Services()
    @ObservedObject private var settings = Settings.shared
    let renew: () -> Void
    let toggle: () -> Void
    let say: (String) -> Void
    let open: (Card) -> Void
    @State private var page = Page(rawValue: option("--page") ?? "") ?? .flow

    var body: some View {
        HStack(spacing: 0) {
            sidebar.frame(width: 212).padding(HomeView.gap)
            Group {
                switch page {
                case .flow: FlowPage(store: store, jobs: jobs, say: say, open: open)
                case .jobs: JobsPage(store: store, jobs: jobs, say: say)
                case .saved: SavedPage(store: store, open: open)
                case .known: KnownPage(store: store, renew: renew)
                case .services: ServicesPage(services: services)
                case .settings: SettingsPage(settings: settings)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        // Every text is made anew when the language changes.
        .id(settings.language)
        .background(Tone.ground)
        .foregroundStyle(Tone.text)
        .tint(Otag.orange)
        .ignoresSafeArea()
        .onAppear { services.refresh() }
        .onChange(of: settings.provider) { services.refresh() }
    }

    private var waiting: Int { jobs.listed.filter { $0.state == .approval || $0.state == .question }.count }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 4) {
            VStack(alignment: .leading, spacing: 12) {
                Orb(mood: hud.mood, voice: { [hud] in (hud.level, hud.tones) }, size: 58)
                VStack(alignment: .leading, spacing: 2) {
                    Text("Otag").font(Type.heading(20))
                    Text(status).font(Type.body(12)).foregroundStyle(Tone.soft).transaction { $0.animation = nil }
                }
            }
            .padding(.leading, 10).padding(.top, 50).padding(.bottom, 22)
            ForEach(Page.allCases) { item in
                Button { page = item } label: {
                    HStack(spacing: 10) {
                        Image(systemName: item.icon).font(.system(size: 13, weight: .medium)).frame(width: 18)
                            .foregroundStyle(page == item ? Otag.orange : Tone.soft)
                        Text(item.title).font(Type.body(13, page == item ? .semibold : .medium))
                        Spacer()
                        if let count = count(item) {
                            Text("\(count)").font(Type.body(11, .medium)).monospacedDigit().foregroundStyle(item == .jobs && waiting > 0 ? Otag.ink : Tone.soft)
                                .padding(.horizontal, item == .jobs && waiting > 0 ? 7 : 0).padding(.vertical, 2)
                                .background { if item == .jobs && waiting > 0 { Capsule().fill(Otag.orange) } }
                        }
                    }
                    .padding(.horizontal, 10).frame(height: 34)
                    .background(.white.opacity(page == item ? 0.10 : 0), in: .rect(cornerRadius: 10))
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
            }
            Spacer()
            Button(action: toggle) {
                Label(hud.mood == .muted ? L("Dinlemeye başla", "Start listening") : L("Dinlemeyi duraklat", "Pause listening"), systemImage: hud.mood == .muted ? "mic.fill" : "mic.slash")
                    .font(Type.body(12, .semibold)).frame(maxWidth: .infinity)
            }
            .buttonStyle(OtagButton(kind: hud.mood == .muted ? .main : .plain))
        }
        .padding(12)
        .frame(maxHeight: .infinity)
        .glassEffect(.regular, in: .rect(cornerRadius: HomeView.windowRadius - HomeView.gap))
    }

    /// The sidebar's corners share their centre with the window's, so the gap is the same all the way round.
    private static let windowRadius: CGFloat = 17, gap: CGFloat = 6

    private var status: String {
        if waiting > 0 { return L("\(waiting) görev seni bekliyor", waiting == 1 ? "1 job needs you" : "\(waiting) jobs need you") }
        switch hud.mood {
        case .muted: return L("Mikrofon kapalı", "Microphone off")
        case .working: return hud.step.isEmpty ? L("Düşünüyor", "Thinking") : hud.step
        case .question: return L("Cevabını bekliyor", "Waiting for your answer")
        case .problem: return L("Bir sorun var", "Something is wrong")
        case .idle: return L("Dinliyor", "Listening")
        }
    }

    private func count(_ item: Page) -> Int? {
        switch item {
        case .flow, .settings: return nil
        case .jobs: let n = waiting > 0 ? waiting : jobs.listed.filter(\.isOpen).count; return n > 0 ? n : nil
        case .saved: return store.saved.isEmpty ? nil : store.saved.count
        case .known: return store.facts.isEmpty ? nil : store.facts.count
        case .services: let n = services.items.filter(\.ready).count; return n > 0 ? n : nil
        }
    }
}

/// Warm neutrals for the content, which stays flat: glass is for what floats above it.
private enum Tone {
    static let ground = Color(hex: 0x161412)
    static let raised = Color(hex: 0x211E1B)
    static let line = Color(hex: 0x35302B)
    static let text = Color(hex: 0xF3EFE8)
    static let body = Color(hex: 0xD3CCC2)
    static let soft = Color(hex: 0xA39A8E)
}

private func clock(_ d: Date) -> String { d.formatted(.dateTime.hour(.twoDigits(amPM: .omitted)).minute(.twoDigits).locale(Settings.locale)) }
private func dayName(_ d: Date) -> String {
    if Calendar.current.isDateInToday(d) { return L("Bugün", "Today") }
    if Calendar.current.isDateInYesterday(d) { return L("Dün", "Yesterday") }
    return d.formatted(.dateTime.day().month(.wide).weekday(.wide).locale(Settings.locale))
}
private func duration(_ s: Double) -> String { s < 60 ? "\(max(1, Int(s))) \(L("sn", "s"))" : "\(Int(s) / 60) \(L("dk", "min")) \(Int(s) % 60) \(L("sn", "s"))" }

/// A page's name with one line that says where things stand.
private struct PageHead<Extra: View>: View {
    let title: String
    let line: String
    @ViewBuilder var extra: Extra

    var body: some View {
        HStack(alignment: .firstTextBaseline) {
            VStack(alignment: .leading, spacing: 5) {
                Text(title).font(Type.heading(28))
                Text(line).font(Type.body(13)).foregroundStyle(Tone.soft)
            }
            Spacer()
            extra
        }
        .padding(.top, 34).padding(.bottom, 22)
    }
}

private struct Nothing: View {
    let icon: String
    let title: String
    let text: String

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Image(systemName: icon).font(.system(size: 22)).foregroundStyle(Otag.orange)
            Text(title).font(Type.body(15, .semibold))
            Text(text).font(Type.body(13)).foregroundStyle(Tone.soft).lineSpacing(3).frame(maxWidth: 360, alignment: .leading)
        }
        .padding(.top, 24).frame(maxWidth: .infinity, alignment: .leading)
    }
}

// MARK: - The flow of the day

private struct FlowPage: View {
    @ObservedObject var store: Store
    @ObservedObject var jobs: Jobs
    let say: (String) -> Void
    let open: (Card) -> Void
    @State private var draft = ""
    @State private var forget = false

    private enum Event: Identifiable {
        case turn(Store.Turn), job(Store.OldJob), saved(Store.Saved)
        var id: UUID { switch self { case .turn(let t): t.id; case .job(let j): j.id; case .saved(let s): s.id } }
        var at: Date { switch self { case .turn(let t): t.at; case .job(let j): j.at; case .saved(let s): s.at } }
    }

    private var days: [(day: Date, events: [Event])] {
        let all = store.turns.suffix(120).map(Event.turn) + store.jobs.map(Event.job) + store.saved.prefix(40).map(Event.saved)
        return Dictionary(grouping: all) { Calendar.current.startOfDay(for: $0.at) }
            .map { ($0.key, $0.value.sorted { $0.at < $1.at }) }.sorted { $0.0 < $1.0 }.suffix(7).map { $0 }
    }

    private var summary: String {
        let today = Calendar.current.isDateInToday
        let talks = store.turns.filter { today($0.at) }.count, done = store.jobs.filter { today($0.at) && $0.ok }.count, kept = store.saved.filter { today($0.at) }.count
        let parts = [talks > 0 ? L("\(talks) konuşma", some(talks, "exchange")) : nil, done > 0 ? L("\(done) görev bitti", some(done, "job") + " done") : nil, kept > 0 ? L("\(kept) şey kaydedildi", "\(kept) saved") : nil].compactMap { $0 }
        return parts.isEmpty ? L("Bugün henüz bir şey yok.", "Nothing yet today.") : L("Bugün ", "Today: ") + parts.joined(separator: ", ") + "."
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 0) {
                PageHead(title: L("Akış", "Timeline"), line: summary) {
                    if !store.turns.isEmpty {
                        Menu { Button(L("Konuşma ve görev geçmişini sil", "Delete conversation and job history"), role: .destructive) { forget = true } } label: { Image(systemName: "ellipsis") }
                            .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden).foregroundStyle(Tone.soft)
                            .confirmationDialog(L("Konuşma ve görev geçmişi silinsin mi?", "Delete the conversation and job history?"), isPresented: $forget) {
                                Button(L("Sil", "Delete"), role: .destructive) { store.forgetConversation() }
                            } message: { Text(L("Kaydettiklerin kalır.", "What you saved stays.")) }
                    }
                }
                ForEach(jobs.listed.filter(\.isOpen)) { LiveRow(job: $0, jobs: jobs) }
                if days.isEmpty {
                    Nothing(icon: "waveform", title: L("Konuşmaya başla", "Start talking"), text: L("Söylediklerin, Otag'ın yaptıkları ve biten görevler burada saat saat durur. Kaldığın yeri buradan bulursun.", "What you said, what Otag did and the jobs it finished are kept here by the hour, so you can pick up where you left off."))
                }
                ForEach(days, id: \.day) { day in
                    Text(dayName(day.day)).font(Type.body(13, .semibold)).frame(maxWidth: .infinity).padding(.top, 28).padding(.bottom, 8)
                    ForEach(Array(day.events.enumerated()), id: \.element.id) { i, event in
                        let near = i > 0 && event.at.timeIntervalSince(day.events[i - 1].at) < 240
                        // The hour is said once for things that belong together.
                        if !near {
                            Text(clock(event.at)).font(Type.body(11.5)).monospacedDigit().foregroundStyle(Tone.soft)
                                .frame(maxWidth: .infinity).padding(.top, i == 0 ? 0 : 20)
                        }
                        row(event).padding(.top, 12)
                    }
                }
                Color.clear.frame(height: 92)
            }
            .frame(maxWidth: 720).padding(.horizontal, 30).frame(maxWidth: .infinity)
        }
        .defaultScrollAnchor(.bottom)
        .overlay(alignment: .bottom) { composer }
    }

    @ViewBuilder private func row(_ event: Event) -> some View {
        switch event {
        case .turn(let turn): TurnRow(turn: turn, save: { store.save(String(turn.user.prefix(48)), turn.otag) })
        case .job(let job):
            VStack(alignment: .leading, spacing: 8) {
                HStack(spacing: 8) {
                    Image(systemName: job.ok ? "checkmark.circle.fill" : "exclamationmark.circle.fill").foregroundStyle(job.ok ? Otag.green : Otag.red)
                    Text(job.title).font(Type.body(14, .semibold))
                    Text(job.seconds.map { L("Arka planda \(duration($0))", "In the background, \(duration($0))") } ?? L("Arka planda", "In the background")).font(Type.body(12)).foregroundStyle(Tone.soft)
                }
                Markdown(text: job.text, size: 13, lines: 7).foregroundStyle(Tone.body).textSelection(.enabled)
                Button(L("Tamamını aç", "Open it all")) { open(Card(kind: .text, title: job.title, body: job.text)) }.buttonStyle(.plain).font(Type.body(12, .medium)).foregroundStyle(Otag.accent)
            }
            .modifier(Said(by: .otag))
        case .saved(let item):
            HStack(alignment: .top, spacing: 14) {
                if let picture = store.picture(item) {
                    Image(nsImage: picture).resizable().scaledToFit().frame(width: 150, height: 150).background(Color(hex: 0xFBF7F0), in: .rect(cornerRadius: 12))
                }
                VStack(alignment: .leading, spacing: 5) {
                    Label(item.title, systemImage: "bookmark.fill").font(Type.body(14, .semibold)).labelStyle(TintedIcon())
                    if !item.text.isEmpty { Markdown(text: item.text, size: 13, lines: 4).foregroundStyle(Tone.body) }
                }
            }
            .modifier(Said(by: .otag))
        }
    }

    private var composer: some View {
        HStack(spacing: 10) {
            TextField(L("Yaz ya da sadece konuş", "Type, or just talk"), text: $draft).textFieldStyle(.plain).font(Type.body(14)).onSubmit(send)
            Button(action: send) { Image(systemName: "arrow.up").font(.system(size: 13, weight: .bold)) }
                .buttonStyle(OtagButton(kind: .round)).opacity(draft.isEmpty ? 0.35 : 1).disabled(draft.isEmpty).help(L("Gönder", "Send"))
        }
        .padding(.leading, 20).padding(.trailing, 10).frame(height: 48)
        .glassEffect(.regular.interactive(), in: .capsule)
        .frame(maxWidth: 660).padding(.horizontal, 30).padding(.bottom, 20)
    }

    private func send() {
        let text = draft.trimmingCharacters(in: .whitespaces)
        draft = ""
        if !text.isEmpty { say(text) }
    }
}

private struct TintedIcon: LabelStyle {
    func makeBody(configuration: Configuration) -> some View {
        HStack(spacing: 7) { configuration.icon.font(.system(size: 12)).foregroundStyle(Otag.orange); configuration.title }
    }
}

/// Puts words on their speaker's side: the user's on the right in warm orange, Otag's on the left.
private struct Said: ViewModifier {
    enum Speaker { case user, otag }
    let by: Speaker

    func body(content: Content) -> some View {
        HStack(spacing: 0) {
            if by == .user { Spacer(minLength: 110) }
            content.padding(.horizontal, 15).padding(.vertical, 10)
                .background(by == .user ? AnyShapeStyle(Color(hex: 0x5A2C14)) : AnyShapeStyle(Tone.raised),
                            in: .rect(topLeadingRadius: 17, bottomLeadingRadius: by == .otag ? 5 : 17, bottomTrailingRadius: by == .user ? 5 : 17, topTrailingRadius: 17))
            if by == .otag { Spacer(minLength: 70) }
        }
    }
}

/// What the user said, what came of it, and, on request, every step on the way.
private struct TurnRow: View {
    let turn: Store.Turn
    let save: () -> Void
    @State private var steps = false
    @State private var over = false
    @State private var kept = false

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(turn.user).font(Type.body(14)).foregroundStyle(Otag.peach).lineSpacing(3).textSelection(.enabled).modifier(Said(by: .user))
                .accessibilityLabel(L("Sen: ", "You: ") + turn.user)
            if !turn.otag.isEmpty {
                Markdown(text: turn.otag).foregroundStyle(Tone.text).textSelection(.enabled).modifier(Said(by: .otag))
                    .accessibilityLabel("Otag: " + turn.otag)
            }
            HStack(spacing: 12) {
                if let app = turn.app, !app.isEmpty { HStack(spacing: 5) { AppIcon(name: app); Text(app) } }
                if let done = turn.steps, !done.isEmpty {
                    Button { withAnimation(.smooth(duration: 0.25)) { steps.toggle() } } label: {
                        HStack(spacing: 4) { Text(L("\(done.count) adım", some(done.count, "step"))); Image(systemName: "chevron.right").font(.system(size: 8, weight: .bold)).rotationEffect(.degrees(steps ? 90 : 0)) }
                    }
                    .buttonStyle(.plain)
                }
                if !turn.otag.isEmpty {
                    Group {
                        Button(L("Kopyala", "Copy")) { NSPasteboard.general.clearContents(); NSPasteboard.general.setString(turn.otag, forType: .string) }
                        Button(kept ? L("Kaydedildi", "Saved") : L("Kaydet", "Save")) { if !kept { save(); kept = true } }
                    }
                    .buttonStyle(.plain).opacity(over ? 1 : 0)
                }
            }
            .font(Type.body(11.5)).foregroundStyle(Tone.soft).frame(height: 14).padding(.leading, 15).padding(.top, -2)
            if steps, let done = turn.steps {
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(Array(done.enumerated()), id: \.offset) { i, step in
                        HStack(alignment: .firstTextBaseline, spacing: 9) {
                            Text("\(i + 1)").monospacedDigit().foregroundStyle(Tone.soft).frame(width: 14, alignment: .trailing)
                            Text(step).foregroundStyle(Tone.body)
                        }
                    }
                }
                .font(Type.body(12)).padding(12).background(Tone.raised, in: .rect(cornerRadius: 10))
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle()).onHover { over = $0 }
    }
}

private struct AppIcon: View {
    let name: String

    var body: some View {
        if let app = NSWorkspace.shared.runningApplications.first(where: { $0.localizedName == name }), let icon = app.icon {
            Image(nsImage: icon).resizable().frame(width: 14, height: 14)
        }
    }
}

/// A running job where the eye already is, with its question or approval in place.
private struct LiveRow: View {
    @ObservedObject var job: Job
    let jobs: Jobs
    @State private var reply = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 10) {
                if job.state == .approval || job.state == .question { Image(systemName: "hand.raised.fill").foregroundStyle(Otag.orange) } else { ProgressView().controlSize(.small) }
                VStack(alignment: .leading, spacing: 1) {
                    Text(job.title).font(Type.body(14, .semibold))
                    TimelineView(.periodic(from: job.started, by: 1)) { now in
                        Text("\(job.state == .approval ? L("Onayını bekliyor", "Needs your approval") : job.state == .question ? L("Cevabını bekliyor", "Waiting for your answer") : job.step), \(duration(now.date.timeIntervalSince(job.started)))")
                            .font(Type.body(12)).foregroundStyle(Tone.soft).monospacedDigit()
                    }
                }
                Spacer()
                Button(L("Durdur", "Stop")) { jobs.stop(job) }.buttonStyle(OtagButton()).font(Type.body(12, .medium))
            }
            if job.state == .question {
                Markdown(text: job.text, size: 13).foregroundStyle(Tone.body)
                TextField(L("Cevabın", "Your answer"), text: $reply).textFieldStyle(.plain).font(Type.body(13)).padding(.horizontal, 12).frame(height: 34)
                    .background(.black.opacity(0.3), in: .rect(cornerRadius: 9)).onSubmit { if !reply.isEmpty { jobs.answer(job, reply); reply = "" } }
            }
        }
        .padding(16).background(Tone.raised, in: .rect(cornerRadius: 14)).padding(.bottom, 10)
    }
}

// MARK: - Jobs

private struct JobsPage: View {
    @ObservedObject var store: Store
    @ObservedObject var jobs: Jobs
    let say: (String) -> Void
    @State private var chosen: UUID?

    private var current: Store.OldJob? { store.jobs.first { $0.id == chosen } ?? store.jobs.first }

    var body: some View {
        let open = jobs.listed.filter(\.isOpen)
        VStack(alignment: .leading, spacing: 0) {
            PageHead(title: L("Görevler", "Jobs"), line: open.isEmpty ? (store.jobs.isEmpty ? L("Şu an çalışan görev yok.", "No job is running.") : L("Şu an çalışan görev yok, \(store.jobs.count) tanesi bitti.", "No job is running, \(store.jobs.count) finished.")) : L("\(open.count) görev sürüyor.", some(open.count, "job") + " running.")) { EmptyView() }
            ForEach(open) { LiveRow(job: $0, jobs: jobs) }
            if store.jobs.isEmpty && open.isEmpty {
                Nothing(icon: "checklist", title: L("Bir iş devret", "Hand over a job"), text: L("\"Okunmamış maillerime bak, ben devam edeyim\" de. Otag arka planda çalışır, bitince sonucu burada bulursun.", "Say \"Look through my unread mail while I go on\". Otag works in the background, and the result is here when it is done."))
                Spacer()
            } else if !store.jobs.isEmpty {
                HStack(alignment: .top, spacing: 26) {
                    ScrollView {
                        VStack(spacing: 2) {
                            ForEach(store.jobs) { job in
                                Button { chosen = job.id } label: {
                                    HStack(alignment: .top, spacing: 9) {
                                        Image(systemName: job.ok ? "checkmark.circle.fill" : "exclamationmark.circle.fill").font(.system(size: 13)).foregroundStyle(job.ok ? Otag.green : Otag.red).padding(.top, 1)
                                        VStack(alignment: .leading, spacing: 2) {
                                            Text(job.title).font(Type.body(13, .medium)).lineLimit(2).multilineTextAlignment(.leading)
                                            Text("\(dayName(job.at)) \(clock(job.at))").font(Type.body(11.5)).foregroundStyle(Tone.soft)
                                        }
                                        Spacer(minLength: 0)
                                    }
                                    .padding(10).background(.white.opacity(job.id == current?.id ? 0.08 : 0), in: .rect(cornerRadius: 10)).contentShape(Rectangle())
                                }
                                .buttonStyle(.plain)
                            }
                        }
                    }
                    .scrollIndicators(.never).frame(width: 236)
                    if let job = current { detail(job) }
                }
            }
        }
        .padding(.horizontal, 30)
    }

    private func detail(_ job: Store.OldJob) -> some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                VStack(alignment: .leading, spacing: 5) {
                    Text(job.title).font(Type.body(18, .semibold))
                    Text([dayName(job.at) + " " + clock(job.at), job.seconds.map { L("\(duration($0)) sürdü", "took \(duration($0))") }, job.ok ? nil : L("Tamamlanamadı", "Not completed")].compactMap { $0 }.joined(separator: ", "))
                        .font(Type.body(12)).foregroundStyle(Tone.soft)
                }
                Markdown(text: job.text).foregroundStyle(Tone.body).textSelection(.enabled)
                HStack(spacing: 8) {
                    CopyButton(text: job.text)
                    Button(L("Kaydet", "Save")) { store.save(job.title, job.text) }.buttonStyle(OtagButton())
                    if let again = job.instructions { Button(L("Yeniden çalıştır", "Run again")) { jobs.start(job.title, again) }.buttonStyle(OtagButton()) }
                }
                .font(Type.body(12, .medium))
                if let steps = job.steps, !steps.isEmpty {
                    VStack(alignment: .leading, spacing: 7) {
                        Text(L("Nasıl yaptı", "How it was done")).font(Type.body(13, .semibold)).padding(.top, 8)
                        ForEach(Array(steps.enumerated()), id: \.offset) { i, step in
                            HStack(spacing: 9) { Text("\(i + 1)").monospacedDigit().foregroundStyle(Tone.soft).frame(width: 16, alignment: .trailing); Text(step).foregroundStyle(Tone.body) }.font(Type.body(12.5))
                        }
                    }
                }
            }
            .frame(maxWidth: 560, alignment: .leading).padding(.bottom, 30).frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

// MARK: - Saved things

private struct SavedPage: View {
    @ObservedObject var store: Store
    let open: (Card) -> Void
    @State private var search = ""

    private var shown: [Store.Saved] {
        search.isEmpty ? store.saved : store.saved.filter { ($0.title + " " + $0.text).range(of: search, options: [.caseInsensitive, .diacriticInsensitive], locale: Settings.locale) != nil }
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 0) {
                PageHead(title: L("Kaydedilenler", "Saved"), line: store.saved.isEmpty ? L("Henüz bir şey kaydetmedin.", "You have not saved anything yet.") : L("\(store.saved.count) kayıt, \(store.saved.filter { $0.picture != nil }.count) tanesi çizim.", "\(store.saved.count) saved, \(some(store.saved.filter { $0.picture != nil }.count, "drawing")).")) {
                    if store.saved.count > 1 {
                        TextField(L("Ara", "Search"), text: $search).textFieldStyle(.plain).font(Type.body(13)).padding(.horizontal, 14).frame(width: 190, height: 32).background(Tone.raised, in: .capsule)
                    }
                }
                if store.saved.isEmpty {
                    Nothing(icon: "bookmark", title: L("\"Bunu kaydedelim\" de", "Say \"save this\""), text: L("Son cevabı, bir görevin sonucunu ya da ekrandaki çizimi burada saklar.", "It keeps the last answer, a job's result or the drawing on the screen here."))
                } else if shown.isEmpty { Text(L("\"\(search)\" için bir şey yok.", "Nothing for \"\(search)\".")).font(Type.body(13)).foregroundStyle(Tone.soft) }
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 210, maximum: 320), spacing: 16)], alignment: .leading, spacing: 16) {
                    ForEach(shown) { SavedTile(item: $0, picture: store.picture($0), open: { show($0) }, remove: { store.remove($0) }) }
                }
                .padding(.bottom, 30)
            }
            .padding(.horizontal, 30)
        }
    }

    private func show(_ item: Store.Saved) {
        if let path = item.picture { NSWorkspace.shared.open(store.folder.appendingPathComponent(path)) } else { open(Card(kind: .text, title: item.title, body: item.text)) }
    }
}

private struct SavedTile: View {
    let item: Store.Saved
    let picture: NSImage?
    let open: (Store.Saved) -> Void
    let remove: (Store.Saved) -> Void
    @State private var over = false

    var body: some View {
        Button { open(item) } label: {
            VStack(alignment: .leading, spacing: 10) {
                Group {
                    if let picture { Image(nsImage: picture).resizable().scaledToFit().padding(10).frame(maxWidth: .infinity, maxHeight: .infinity).background(Color(hex: 0xFBF7F0)) } else {
                        Markdown(text: item.text, size: 12.5, lines: 8).foregroundStyle(Tone.body).padding(14)
                            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading).background(Tone.raised)
                    }
                }
                .frame(height: 164).clipShape(.rect(cornerRadius: 14))
                .overlay { RoundedRectangle(cornerRadius: 14).strokeBorder(over ? Otag.orange.opacity(0.7) : .clear, lineWidth: 1.5) }
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.title).font(Type.body(13, .semibold)).lineLimit(1)
                    Text("\(dayName(item.at)) \(clock(item.at))").font(Type.body(11.5)).foregroundStyle(Tone.soft)
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain).onHover { over = $0 }
        .contextMenu {
            Button(L("Aç", "Open")) { open(item) }
            if let picture, let png = picture.tiffRepresentation.flatMap({ NSBitmapImageRep(data: $0)?.representation(using: .png, properties: [:]) }).flatMap(Ink.onPaper) {
                Button(L("Resmi kopyala", "Copy image")) { Actions.copy(picture: png) }
            }
            if picture == nil { Button(L("Kopyala", "Copy")) { NSPasteboard.general.clearContents(); NSPasteboard.general.setString(item.text, forType: .string) } }
            Divider()
            Button(L("Sil", "Delete"), role: .destructive) { remove(item) }
        }
    }
}

// MARK: - What it knows

private struct KnownPage: View {
    @ObservedObject var store: Store
    /// The models read the facts when they start.
    let renew: () -> Void
    @State private var name = ""
    @State private var meaning = ""

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 0) {
                PageHead(title: L("Bildiklerim", "What I know"), line: L("Bir kez söylediğin takma adlar, yerler ve tercihler. Otag bunları tekrar sormaz.", "Names, places and preferences you told Otag once. It does not ask again.")) { EmptyView() }
                HStack(spacing: 10) {
                    field(L("Ne diyorsun", "What you call it"), $name).frame(width: 190)
                    field(L("Ne demek, nerede", "What it means, where it is"), $meaning)
                    Button(L("Ekle", "Add")) { add() }.buttonStyle(OtagButton(kind: .main)).font(Type.body(12, .semibold))
                        .disabled(name.isEmpty || meaning.isEmpty).opacity(name.isEmpty || meaning.isEmpty ? 0.45 : 1)
                }
                .padding(.bottom, 14)
                if store.facts.isEmpty {
                    Nothing(icon: "brain", title: L("Henüz bir şey bilmiyorum", "Nothing yet"), text: L("Konuşurken kendiliğinden öğrenir. \"Master session dediğim, Claude'daki şu oturum\" demen yeterli.", "It learns as you talk. Just say \"by master session I mean this chat in Claude\"."))
                }
                ForEach(store.facts) { FactRow(fact: $0, store: store, renew: renew) }
            }
            .frame(maxWidth: 720, alignment: .leading).padding(.horizontal, 30).padding(.bottom, 34).frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private func add() {
        guard !name.isEmpty, !meaning.isEmpty else { return }
        store.remember(name, meaning)
        (name, meaning) = ("", "")
        renew()
    }

    private func field(_ hint: String, _ text: Binding<String>) -> some View {
        TextField(hint, text: text).textFieldStyle(.plain).font(Type.body(13)).padding(.horizontal, 12).frame(height: 34).background(Tone.raised, in: .rect(cornerRadius: 9)).onSubmit(add)
    }
}

private struct FactRow: View {
    let fact: Store.Fact
    let store: Store
    let renew: () -> Void
    @State private var draft: String?
    @State private var over = false

    var body: some View {
        VStack(spacing: 0) {
            HStack(alignment: .firstTextBaseline, spacing: 18) {
                Text(fact.name).font(Type.body(14, .semibold)).frame(width: 180, alignment: .leading)
                if let draft {
                    TextField("", text: Binding(get: { draft }, set: { self.draft = $0 }), axis: .vertical).textFieldStyle(.plain).font(Type.body(13)).padding(8).background(Tone.raised, in: .rect(cornerRadius: 8))
                    Button(L("Kaydet", "Save")) { store.remember(fact.name, draft, id: fact.id); self.draft = nil; renew() }.buttonStyle(OtagButton(kind: .main)).font(Type.body(12, .semibold))
                } else {
                    Text(fact.meaning).font(Type.body(13)).foregroundStyle(Tone.body).lineSpacing(3).frame(maxWidth: .infinity, alignment: .leading).textSelection(.enabled)
                    HStack(spacing: 12) {
                        Button(L("Düzelt", "Edit")) { draft = fact.meaning }
                        Button(L("Unut", "Forget")) { store.forget(fact.name); renew() }
                    }
                    .buttonStyle(.plain).font(Type.body(12)).foregroundStyle(Tone.soft).opacity(over ? 1 : 0.55)
                }
            }
            .padding(.vertical, 13)
            Rectangle().fill(Tone.line).frame(height: 1)
        }
        .contentShape(Rectangle()).onHover { over = $0 }
    }
}

// MARK: - Services

private struct ServicesPage: View {
    @ObservedObject var services: Services
    private var provider: Provider { Settings.shared.provider }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 0) {
                let ready = services.items.filter(\.ready), off = services.items.filter { !$0.ready }
                PageHead(title: L("Servisler", "Services"), line: services.items.isEmpty ? (services.loading ? L("\(provider.to) soruluyor.", "Asking \(provider.name).") : L("Bağlı servis bulunamadı.", "No connected service found.")) : L("\(ready.count) servis hazır\(off.isEmpty ? "" : ", \(off.count) tanesi giriş bekliyor").", some(ready.count, "service") + " ready\(off.isEmpty ? "" : ", \(off.count) waiting for sign-in").")) {
                    Button { services.refresh() } label: { if services.loading { ProgressView().controlSize(.small) } else { Text(L("Yenile", "Refresh")) } }
                        .buttonStyle(OtagButton()).font(Type.body(12, .medium)).disabled(services.loading)
                }
                Text(provider.servicesNote).font(Type.body(13)).foregroundStyle(Tone.body).padding(.bottom, 18)
                list(ready, "checkmark.circle.fill", Otag.green, L("Hazır", "Ready"))
                if !off.isEmpty {
                    HStack(alignment: .firstTextBaseline) {
                        Text(L("Giriş bekleyenler", "Waiting for sign-in")).font(Type.body(15, .semibold))
                        Spacer()
                        Button(L("\(provider.at) aç", "Open in \(provider.name)")) { NSWorkspace.shared.open(provider.servicesPage) }
                            .buttonStyle(.plain).font(Type.body(12, .medium)).foregroundStyle(Otag.accent)
                    }
                    .padding(.top, 30).padding(.bottom, 8)
                    list(off, "person.crop.circle.badge.exclamationmark", Otag.orange, L("Yeniden giriş gerekiyor", "Sign in again"))
                }
                if !services.skills.isEmpty {
                    Text(L("Skill'ler", "Skills")).font(Type.body(15, .semibold)).padding(.top, 30).padding(.bottom, 4)
                    Text(provider.skillsNote(services.skills.count)).font(Type.body(13)).foregroundStyle(Tone.soft).padding(.bottom, 12)
                    Text(services.skills.joined(separator: ", ")).font(Type.body(13)).foregroundStyle(Tone.body).lineSpacing(5).textSelection(.enabled)
                }
            }
            .frame(maxWidth: 680, alignment: .leading).padding(.horizontal, 30).padding(.bottom, 34).frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private func list(_ items: [Services.Item], _ icon: String, _ color: Color, _ state: String) -> some View {
        VStack(spacing: 0) {
            ForEach(Array(items.enumerated()), id: \.element.id) { i, item in
                HStack(spacing: 12) {
                    Image(systemName: icon).foregroundStyle(color).font(.system(size: 13)).frame(width: 18)
                    Text(item.name).font(Type.body(14, .medium))
                    Spacer()
                    Text(state).font(Type.body(12)).foregroundStyle(Tone.soft)
                }
                .frame(height: 40)
                if i < items.count - 1 { Rectangle().fill(Tone.line).frame(height: 1).padding(.leading, 30) }
            }
        }
    }
}

// MARK: - Settings

private struct SettingsPage: View {
    @ObservedObject var settings: Settings

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 0) {
                PageHead(title: L("Ayarlar", "Settings"), line: L("Değişiklikler hemen uygulanır.", "Changes take effect at once.")) { EmptyView() }

                group(L("Küre", "Orb"))
                VStack(spacing: 14) {
                    Orb(mood: .idle, size: settings.orb).frame(height: Settings.sizes.upperBound + 12)
                    HStack(spacing: 14) {
                        Circle().fill(Tone.soft).frame(width: 7, height: 7)
                        Slider(value: $settings.orb, in: Settings.sizes, step: 2).accessibilityLabel(L("Küre boyutu", "Orb size"))
                        Circle().fill(Tone.soft).frame(width: 15, height: 15)
                        Text("\(Int(settings.orb))").font(Type.body(12)).monospacedDigit().foregroundStyle(Tone.soft).frame(width: 26, alignment: .trailing)
                    }
                }
                .padding(18).background(Tone.raised, in: .rect(cornerRadius: 14))

                group(L("Dil", "Language"))
                row(L("Varsayılan dil", "Default language"),
                    L("Seni bu dilde dinler, bu dilde cevap verir ve yazıları bu dilde gösterir. Türkçe konuşurken araya giren İngilizce terimleri de anlar.",
                      "Otag listens, answers and shows its texts in this language.")) {
                    Picker("", selection: $settings.language) { Text("Türkçe").tag("tr"); Text("English").tag("en") }.fixedSize()
                }

                group(L("Abonelik", "Subscription"))
                row(L("Claude ya da ChatGPT", "Claude or ChatGPT"), settings.provider.about) {
                    Picker("", selection: $settings.provider) { ForEach(Provider.allCases, id: \.self) { Text($0.name).tag($0) } }.fixedSize()
                }
                if let trouble = settings.trouble { Label(trouble, systemImage: "exclamationmark.triangle.fill").font(Type.body(12.5, .medium)).foregroundStyle(Otag.orange).textSelection(.enabled).padding(.bottom, 8) }

                group(L("Konuşurken", "While you talk"))
                row(L("Model", "Model"), settings.provider.about(model: settings.model)) { models($settings.model) }
                line
                row(L("Düşünme", "Thinking"), about(effort: settings.effort)) { efforts($settings.effort, settings.model) }

                group(L("Arka plandaki görevler", "Background jobs"))
                row(L("Model", "Model"), settings.provider.about(model: settings.jobModel)) { models($settings.jobModel) }
                line
                row(L("Düşünme", "Thinking"), about(effort: settings.jobEffort)) { efforts($settings.jobEffort, settings.jobModel) }

                group(L("Başlangıç", "Start"))
                row(L("Açılınca dinle", "Listen when opened"), L("Kapalıysa Otag mikrofonu kapalı başlar. Küreye tıklayınca dinler.",
                                                                 "When off, Otag starts with the microphone off. A click on the orb turns it on.")) {
                    Toggle("", isOn: $settings.listensAtStart).toggleStyle(.switch)
                }
            }
            .labelsHidden().pickerStyle(.segmented)
            .frame(maxWidth: 680, alignment: .leading).padding(.horizontal, 30).padding(.bottom, 34).frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private var line: some View { Rectangle().fill(Tone.line).frame(height: 1) }

    private func group(_ title: String) -> some View {
        Text(title).font(Type.body(15, .semibold)).padding(.top, 26).padding(.bottom, 10)
    }

    private func row(_ title: String, _ text: String, @ViewBuilder _ control: () -> some View) -> some View {
        HStack(alignment: .top, spacing: 24) {
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(Type.body(14, .medium))
                Text(text).font(Type.body(12.5)).foregroundStyle(Tone.soft).lineSpacing(2.5).fixedSize(horizontal: false, vertical: true)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            control()
        }
        .padding(.vertical, 12)
    }

    /// Side by side as long as they fit; a plan with many models gets a menu.
    @ViewBuilder private func models(_ choice: Binding<String>) -> some View {
        let all = settings.provider.models
        let picker = Picker("", selection: choice) { ForEach(all, id: \.id) { Text($0.name).tag($0.id) } }.fixedSize()
        if all.count > 4 { picker.pickerStyle(.menu) } else { picker }
    }

    /// The levels that the chosen model has.
    @ViewBuilder private func efforts(_ choice: Binding<String>, _ model: String) -> some View {
        let all = settings.provider.models.first { $0.id == model }?.efforts ?? []
        let picker = Picker("", selection: choice) { ForEach(all, id: \.self) { Text(name(effort: $0)).tag($0) } }.fixedSize()
        if all.count > 4 { picker.pickerStyle(.menu) } else { picker }
    }

    private func name(effort: String) -> String {
        switch effort {
        case "none": return L("Yok", "None")
        case "minimal": return L("En az", "Minimal")
        case "low": return L("Az", "Low")
        case "medium": return L("Orta", "Medium")
        case "high": return L("Çok", "High")
        case "xhigh": return L("Daha çok", "Extra high")
        case "max": return L("En çok", "Max")
        default: return effort.capitalized
        }
    }

    private func about(effort: String) -> String {
        switch effort {
        case "none", "minimal", "low": return L("En çabuk cevap.", "The quickest answers.")
        case "medium": return L("Biraz bekletir, daha az yanılır.", "Takes a little longer, errs less.")
        case "high": return L("Zor işler için. Belirgin şekilde bekletir.", "For hard work. Noticeably slower.")
        default: return L("En zor işler için. Çok bekletir ve kullanım hakkını hızlı tüketir.", "For the hardest work. Much slower, and uses up your limits fast.")
        }
    }
}
