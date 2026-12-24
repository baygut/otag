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
        /// Where a click is meant for Otag, by name, in window coordinates from the top left.
        var hot: [String: CGRect] = [:]
    }

    let model = Model()
    var onTyped: (String) -> Void = { _ in }
    var onClick: () -> Void = {}
    /// The user chose an option on a card; it counts as something they said.
    var onChoice: (String) -> Void = { _ in }
    private var stage: GlassPanel!
    private var resting = Mood.muted
    private var clear: DispatchWorkItem?
    private var lastLevel = Date.distantPast
    private var watchers: [Any] = []
    private var leaving: Timer?

    override init() {
        super.init()
        stage = GlassPanel(.stage, clicks: false) {
            StageView(model: model, click: { [weak self] in self?.onClick() }, send: { [weak self] in self?.typed($0) },
                      close: { [weak self] in self?.close($0) }, choose: { [weak self] card, line in
                          self?.close(card.id)
                          self?.onChoice(line)
                      })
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
        let mine = f.contains(p) && model.hot.values.contains { $0.contains(at) }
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

    func setResting(_ mood: Mood) {
        resting = mood
        if model.text.isEmpty && model.step.isEmpty { model.mood = mood }
        if mood == .muted { model.level = 0 }
    }

    /// Something is being heard. The words themselves are not shown.
    func listening() { if model.mood != .question && model.mood != .working { model.mood = resting } }

    private func change(_ text: String, _ step: String, _ mood: Mood) {
        withAnimation(.spring(duration: 0.45, bounce: 0.22)) {
            model.mood = mood
            model.text = text
            model.step = step
        }
    }

    func working(_ step: String = "") {
        clear?.cancel()
        change("", step, .working)
        guard step.isEmpty else { return }
        // Quick answers need no words; after a moment say that it is being thought about.
        let item = DispatchWorkItem { [weak self] in
            guard let self, self.model.mood == .working else { return }
            self.change("", L("Düşünüyorum", "Thinking"), .working)
        }
        clear = item
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.45, execute: item)
    }

    func say(_ text: String, _ mood: Mood = .idle, for seconds: Double? = nil) {
        clear?.cancel()
        change(text, "", mood == .idle ? resting : mood)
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
                self.model.mood = self.resting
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
    @ObservedObject private var settings = Settings.shared
    let click: () -> Void
    let send: (String) -> Void
    let close: (UUID) -> Void
    let choose: (Card, String) -> Void
    @FocusState private var focused: Bool

    var body: some View {
        VStack(spacing: 12) {
                Orb(mood: model.mood, voice: { [model] in (model.level, model.tones) }, size: settings.orb)
                    .overlay(alignment: .bottomTrailing) {
                        if model.jobs > 0 {
                            Text("\(model.jobs)").font(Type.body(10, .semibold)).foregroundStyle(Otag.ink)
                                .frame(width: 17, height: 17).background(Circle().fill(Otag.peach)).offset(x: 9 - settings.orb * 0.08, y: 6 - settings.orb * 0.08)
                                .transition(.scale)
                        }
                    }
                    .padding(.top, 10).padding(.horizontal, 12)
                    .contentShape(Rectangle()).onTapGesture(perform: click)
                    .modifier(Hot(name: "mark", model: model))
                    .help(L("Görevleri göster veya gizle", "Show or hide the jobs"))
            GlassEffectContainer(spacing: 8) { VStack(spacing: 12) {
                bubble
                ForEach(model.cards) { card in
                    CardView(card: card, close: { close(card.id) }, choose: { choose(card, $0) })
                        .modifier(Hot(name: card.id.uuidString, model: model))
                        .transition(.asymmetric(insertion: .scale(scale: 0.86, anchor: .top).combined(with: .opacity), removal: .scale(scale: 0.95).combined(with: .opacity)))
                }
            } }
            Spacer(minLength: 0)
        }
        .frame(maxWidth: .infinity)
        .frame(width: GlassPanel.stageSize.width, height: GlassPanel.stageSize.height, alignment: .top)
        .coordinateSpace(name: "stage")
    }

    @ViewBuilder private var bubble: some View {
        if model.typing {
            TextField(L("Ne yapayım?", "What shall I do?"), text: $model.draft)
                .textFieldStyle(.plain).font(Type.body(15)).focused($focused)
                .onSubmit { send(model.draft) }
                .onExitCommand { send("") }
                .frame(width: 360).padding(.horizontal, 20).padding(.vertical, 13)
                .glassEffect(.regular, in: .capsule)
                .modifier(Hot(name: "field", model: model))
                .onAppear { focused = true }
                .transition(.scale(scale: 0.8, anchor: .top).combined(with: .opacity))
        } else if !model.text.isEmpty {
            Hug(most: 400) {
                Text(model.text).font(Type.body(14, .medium)).lineSpacing(3).lineLimit(14).multilineTextAlignment(.leading)
            }
                .padding(.horizontal, 20).padding(.vertical, 14)
                .glassEffect(model.mood == .question ? .regular.tint(Otag.orange.opacity(0.32)) : .regular, in: .rect(cornerRadius: 24))
                .transition(.scale(scale: 0.8, anchor: .top).combined(with: .opacity))
        } else if !model.step.isEmpty {
            Hug(most: 280) { Text(model.step).font(Type.body(12, .medium)).lineLimit(1).contentTransition(.opacity) }
                .padding(.horizontal, 14).padding(.vertical, 7)
                .glassEffect(.regular, in: .capsule)
                .transition(.scale(scale: 0.8, anchor: .top).combined(with: .opacity))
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
private struct Hot: ViewModifier {
    let name: String
    let model: Hud.Model

    func body(content: Content) -> some View {
        content
            .onGeometryChange(for: CGRect.self) { $0.frame(in: .named("stage")) } action: { model.hot[name] = $0 }
            .onDisappear { model.hot[name] = nil }
    }
}
