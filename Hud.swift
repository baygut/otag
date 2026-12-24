import SwiftUI

/// Otag at the top of the screen: its face, what it says, and the cards it lays out, in one column of glass.
/// The window keeps one size. Only its content moves, so nothing is ever cut off, and glass parts can flow
/// out of each other.
final class Hud: NSObject {
    final class Model: ObservableObject {
        @Published var mood = Mood.muted
        /// Not published: the orb looks at them at each frame.
        var level = 0.0
        var tones: [Double] = []
        @Published var text = ""
        @Published var step = ""
        @Published var typing = false
        @Published var draft = ""
        /// Running background jobs, shown as a small number.
        @Published var jobs = 0
        /// Newest first.
        @Published var cards: [Card] = []
        /// Jobs that wait for a yes, oldest first.
        @Published var approvals: [Job] = []
        /// Where a click is meant for Otag, by name, in window coordinates from the top left.
        var hot: [String: CGRect] = [:]
    }

    let model = Model()
    let camera = Camera()
    let carry = Carry()
    var onTyped: (String) -> Void = { _ in }
    var onClick: () -> Void = {}
    /// The user chose an option on a card; it counts as something they said.
    var onChoice: (String) -> Void = { _ in }
    var onDecision: (Job, Bool) -> Void = { _, _ in }
    private var stage: GlassPanel!
    private var resting = Mood.muted
    /// Something is being looked up: the orb goes on turning after "Bakıyorum".
    private var isLooking = false
    /// Since when the newest approval can be seen. A yes from before that was about something else.
    private(set) var askedAt = Date.distantPast
    private var calm: Mood { resting != .idle ? resting : !model.approvals.isEmpty ? .question : isLooking ? .working : .idle }
    private var clear: DispatchWorkItem?
    private var lastLevel = Date.distantPast
    private var watchers: [Any] = []
    private var leaving: Timer?

    override init() {
        super.init()
        stage = GlassPanel(.stage, clicks: false) {
            StageView(model: model, camera: camera, carry: carry, click: { [weak self] in self?.onClick() }, send: { [weak self] in self?.typed($0) },
                      close: { [weak self] in self?.close($0) }, choose: { [weak self] card, line in
                          self?.close(card.id)
                          self?.onChoice(line)
                      }, decide: { [weak self] in self?.onDecision($0, $1) })
        }
        stage.orderFrontRegardless()
        // The stage covers a part of the user's screen. It takes the mouse only over something of its own.
        let follow: () -> Void = { [weak self] in self?.followMouse() }
        watchers = [NSEvent.addGlobalMonitorForEvents(matching: [.mouseMoved, .leftMouseDragged]) { _ in follow() },
                    NSEvent.addLocalMonitorForEvents(matching: [.mouseMoved, .leftMouseDragged]) { follow(); return $0 }].compactMap { $0 }
    }

    private func followMouse() {
        let p = NSEvent.mouseLocation, f = stage.frame
        let at = CGPoint(x: p.x - f.minX, y: f.maxY - p.y)
        let mine = carry.isCarried || f.contains(p) && model.hot.values.contains { $0.contains(at) }
        if stage.ignoresMouseEvents == mine {
            stage.ignoresMouseEvents = !mine
            if option("--store") != nil { print("mouse: \(mine ? "Otag" : "the app behind")") } // For tests.
            // While the stage has the mouse, moves over its empty parts reach nobody, so look instead of waiting.
            leaving?.invalidate()
            leaving = mine ? Timer.scheduledTimer(withTimeInterval: 0.05, repeats: true) { [weak self] _ in self?.followMouse() } : nil
        }
        // Text on a card can be edited, so the window may take the keyboard, but only then.
        stage.takesKeys = model.typing || (mine && model.cards.contains { $0.kind == .text })
    }

    func setLevel(_ value: Double, _ tones: [Double]) {
        guard -lastLevel.timeIntervalSinceNow > 0.03 else { return }
        lastLevel = Date()
        DispatchQueue.main.async {
            self.model.level = value > 0.02 ? value : 0
            self.model.tones = tones
        }
    }

    /// What the jobs in the background need from the orb.
    func follow(looking: Bool, approvals: [Job]) {
        let same = approvals.map(\.id) == model.approvals.map(\.id)
        guard looking != isLooking || !same else { return }
        isLooking = looking
        withAnimation(.spring(duration: 0.45, bounce: 0.2)) {
            if !same { model.approvals = approvals; askedAt = Date() }
            if model.text.isEmpty && model.step.isEmpty && model.mood != .working || !looking && model.text.isEmpty && model.step.isEmpty { model.mood = calm }
        }
        followMouse()
    }

    func setResting(_ mood: Mood) {
        resting = mood
        if model.text.isEmpty && model.step.isEmpty { model.mood = calm }
        if mood == .muted { model.level = 0 }
    }

    /// Something is being heard. The words themselves are not shown.
    func listening() { if model.mood != .question && model.mood != .working { model.mood = calm } }

    private func change(_ text: String, _ step: String, _ mood: Mood) {
        withAnimation(.spring(duration: 0.45, bounce: 0.22)) {
            model.mood = mood
            model.text = text
            model.step = step
        }
    }

    /// The orb itself shows the thinking; words come only with a step that says more.
    func working(_ step: String = "") {
        clear?.cancel()
        change("", step, .working)
    }

    func say(_ text: String, _ mood: Mood = .idle, for seconds: Double? = nil) {
        clear?.cancel()
        change(text, "", mood == .idle ? calm : mood)
        // Time to notice it, plus time to read it.
        rest(after: seconds ?? (mood == .question ? 60 : min(25, 5 + Double(text.count) * 0.07)))
    }

    func hint(_ text: String, _ mood: Mood = .idle) { say(text, mood, for: 2.5) }

    func rest(after seconds: Double = 0) {
        clear?.cancel()
        let item = DispatchWorkItem { [weak self] in
            guard let self, !self.model.typing else { return }
            withAnimation(.smooth(duration: 0.5)) {
                self.model.text = ""
                self.model.step = ""
                self.model.mood = self.calm
            }
        }
        clear = item
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds, execute: item)
    }

    // MARK: - Cards

    func show(_ card: Card) {
        withAnimation(.spring(duration: 0.5, bounce: 0.2)) {
            model.cards.insert(card, at: 0)
            // Three at most, so that the screen stays the user's.
            if model.cards.count > 3 { model.cards.removeLast(model.cards.count - 3) }
        }
    }

    func close(_ id: UUID) {
        withAnimation(.smooth(duration: 0.4)) { model.cards.removeAll { $0.id == id } }
        followMouse()
    }

    func closeCards() { withAnimation(.smooth(duration: 0.4)) { model.cards = [] } }

    // MARK: - Typing

    func startTyping() {
        clear?.cancel()
        withAnimation(.spring(duration: 0.4, bounce: 0.2)) {
            model.text = ""
            model.step = ""
            model.typing = true
        }
        stage.takesKeys = true
        stage.makeKeyAndOrderFront(nil)
    }

    private func typed(_ text: String) {
        withAnimation(.smooth(duration: 0.3)) { model.typing = false }
        model.draft = ""
        stage.takesKeys = false
        // Ordering out gives the keyboard back to the app underneath.
        stage.orderOut(nil)
        stage.orderFrontRegardless()
        let clean = text.trimmingCharacters(in: .whitespaces)
        if !clean.isEmpty { onTyped(clean) }
    }
}

private struct StageView: View {
    @ObservedObject var model: Hud.Model
    @ObservedObject var camera: Camera
    @ObservedObject var carry: Carry
    @ObservedObject private var settings = Settings.shared
    let click: () -> Void
    let send: (String) -> Void
    let close: (UUID) -> Void
    let choose: (Card, String) -> Void
    let decide: (Job, Bool) -> Void
    @FocusState private var focused: Bool

    var body: some View {
        GeometryReader { space in
            let area = space.size, half = 232.0
            // Below the orb in the upper part of the screen, above it in the lower, and always all on the screen.
            let up = carry.home.y > area.height * 0.55, x = min(area.width - half, max(half, carry.home.x))
            let side: HorizontalAlignment = carry.home.x < half - 20 ? .leading : carry.home.x > area.width - half + 20 ? .trailing : .center
            let gap = settings.orb / 2 + 12, room = up ? carry.home.y - gap : area.height - carry.home.y - gap
            ZStack {
                stack(up, side)
                    .frame(width: 2 * half - 24, height: max(80, room), alignment: Alignment(horizontal: side, vertical: up ? .bottom : .top))
                    .position(x: x, y: up ? max(80, room) / 2 : carry.home.y + gap + max(80, room) / 2)
                    .opacity(carry.isCarried ? 0 : 1).scaleEffect(carry.isCarried ? 0.96 : 1).allowsHitTesting(!carry.isCarried)
                OrbSpot(model: model, carry: carry, motion: carry.motion, size: settings.orb, click: click)
            }
            .onChange(of: [area.width, area.height, settings.orb], initial: true) { carry.fit(area, settings.orb) }
        }
        .coordinateSpace(name: "stage")
    }

    /// What it says and lays out, the newest next to the orb.
    private func stack(_ up: Bool, _ side: HorizontalAlignment) -> some View {
        let from: UnitPoint = up ? .bottom : .top
        return GlassEffectContainer(spacing: 8) {
            VStack(alignment: side, spacing: 12) {
                if !up { bubble(from) }
                if !up { cameraCard(from) }
                ForEach(up ? model.cards.reversed() : []) { cardView($0, from) }
                ForEach(up ? model.approvals.prefix(2).reversed() : Array(model.approvals.prefix(2))) { job in
                    ApprovalCard(job: job) { decide(job, $0) }.modifier(Hot(name: "approval\(job.id)", model: model)).transition(growing(from))
                }
                ForEach(up ? [] : model.cards) { cardView($0, from) }
                if up { cameraCard(from) }
                if up { bubble(from) }
            }
        }
    }

    private func growing(_ from: UnitPoint) -> AnyTransition {
        .asymmetric(insertion: .scale(scale: 0.86, anchor: from).combined(with: .opacity), removal: .scale(scale: 0.95).combined(with: .opacity))
    }

    private func cardView(_ card: Card, _ from: UnitPoint) -> some View {
        CardView(card: card, close: { close(card.id) }, choose: { choose(card, $0) }).modifier(Hot(name: card.id.uuidString, model: model)).transition(growing(from))
    }

    @ViewBuilder private func cameraCard(_ from: UnitPoint) -> some View {
        if camera.isOpen { CameraCard(camera: camera).modifier(Hot(name: "camera", model: model)).transition(growing(from)) }
    }

    @ViewBuilder private func bubble(_ from: UnitPoint) -> some View {
        if model.typing {
            TextField(L("Ne yapayım?", "What shall I do?"), text: $model.draft)
                .textFieldStyle(.plain).font(Type.body(15)).focused($focused)
                .onSubmit { send(model.draft) }
                .onExitCommand { send("") }
                .frame(width: 360).padding(.horizontal, 20).padding(.vertical, 13)
                .glassEffect(.regular, in: .capsule)
                .modifier(Hot(name: "field", model: model))
                .onAppear { focused = true }
                .transition(.scale(scale: 0.8, anchor: from).combined(with: .opacity))
        } else if !model.text.isEmpty {
            Hug(most: 400) { Markdown(text: model.text, weight: .medium, lines: 16) }
                .padding(.horizontal, 20).padding(.vertical, 14)
                .glassEffect(model.mood == .question ? .regular.tint(Otag.orange.opacity(0.32)) : .regular, in: .rect(cornerRadius: 24))
                .modifier(Hot(name: "links", model: model, if: model.text.contains("http") || model.text.contains("](")))
                .transition(.scale(scale: 0.8, anchor: from).combined(with: .opacity))
        } else if !model.step.isEmpty {
            Hug(most: 280) { Text(model.step).font(Type.body(12, .medium)).lineLimit(1).contentTransition(.opacity) }
                .padding(.horizontal, 14).padding(.vertical, 7)
                .glassEffect(.regular, in: .capsule)
                .transition(.scale(scale: 0.8, anchor: from).combined(with: .opacity))
        }
    }
}

/// As wide as its text, up to a limit. A frame with a maximum width would always take all of it.
private struct Hug: Layout {
    let most: CGFloat

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        subviews.first?.sizeThatFits(ProposedViewSize(width: min(most, proposal.width ?? most), height: nil)) ?? .zero
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        subviews.first?.place(at: bounds.origin, proposal: ProposedViewSize(bounds.size))
    }
}

/// Reports where a view is, so that clicks there go to Otag and not to the app behind it.
struct Hot: ViewModifier {
    let name: String
    let model: Hud.Model
    var `if` = true

    func body(content: Content) -> some View {
        content
            .onGeometryChange(for: CGRect.self) { $0.frame(in: .named("stage")) } action: { model.hot[name] = `if` ? $0 : nil }
            .onChange(of: `if`) { _, on in if !on { model.hot[name] = nil } }
            .onDisappear { model.hot[name] = nil }
    }
}
