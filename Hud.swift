import SwiftUI

/// The orb and what it says. The orb is small and takes clicks; the bubble lets them through.
final class Hud: NSObject {
    final class Model: ObservableObject {
        @Published var mood = Mood.muted
        @Published var level = 0.0
        @Published var text = ""
        @Published var step = ""
        /// Slightly smaller while it comes and goes.
        @Published var shown = false
        @Published var typing = false
        @Published var draft = ""
        /// Running background jobs, shown as a small number.
        @Published var jobs = 0
    }

    let model = Model()
    var onTyped: (String) -> Void = { _ in }
    var onClick: () -> Void = {}
    private var orb: GlassPanel!
    private var bubble: GlassPanel!
    private var resting = Mood.muted
    private var clear: DispatchWorkItem?
    private var lastLevel = Date.distantPast

    override init() {
        super.init()
        orb = GlassPanel(.top, clicks: true) { OrbView(model: model) { [weak self] in self?.onClick() } }
        bubble = GlassPanel(.top, clicks: false) {
            BubbleView(model: model, send: { [weak self] in self?.typed($0) }, cancel: { [weak self] in self?.typed("") })
        }
        orb.orderFrontRegardless()
        bubble.alphaValue = 0
        bubble.orderFrontRegardless()
    }

    private func appear() {
        withAnimation(.spring(duration: 0.4, bounce: 0.18)) { model.shown = true }
        bubble.fade(to: 1, over: 0.2)
    }

    /// Melts away where it is. The words are removed only when nothing can be seen any more.
    private func disappear() {
        withAnimation(.easeIn(duration: 0.38)) {
            model.shown = false
            model.mood = resting
        }
        bubble.fade(to: 0, over: 0.38) { [weak self] in
            self?.model.text = ""
            self?.model.step = ""
        }
    }

    func setLevel(_ value: Double) {
        guard -lastLevel.timeIntervalSinceNow > 0.05 else { return }
        lastLevel = Date()
        DispatchQueue.main.async { if abs(self.model.level - value) > 0.02 { self.model.level = value } }
    }

    func setResting(_ mood: Mood) {
        resting = mood
        if model.text.isEmpty && model.step.isEmpty { model.mood = mood }
        if mood == .muted { model.level = 0 }
    }

    /// Something is being heard or done. The words themselves are not shown.
    func listening() { if model.mood != .question { model.mood = resting } }

    func working(_ step: String = "") {
        clear?.cancel()
        withAnimation(.easeOut(duration: 0.25)) { model.mood = .working }
        // Without a step yet, let the last answer melt away instead of leaving an empty bubble.
        if step.isEmpty {
            if model.shown { disappear(); model.mood = .working }
            return
        }
        model.text = ""
        model.step = step
        appear()
    }

    func say(_ text: String, _ mood: Mood = .idle, for seconds: Double? = nil) {
        clear?.cancel()
        withAnimation(.easeOut(duration: 0.25)) { model.mood = mood == .idle ? resting : mood }
        model.step = ""
        model.text = text
        appear()
        // Time to notice it, plus time to read it.
        rest(after: seconds ?? (mood == .question ? 60 : min(25, 5 + Double(text.count) * 0.07)))
    }

    func hint(_ text: String, _ mood: Mood = .idle) { say(text, mood, for: 2.5) }

    func rest(after seconds: Double = 0) {
        clear?.cancel()
        let item = DispatchWorkItem { [weak self] in
            guard let self, !self.model.typing else { return }
            self.disappear()
        }
        clear = item
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds, execute: item)
    }

    func startTyping() {
        clear?.cancel()
        model.typing = true
        model.shown = true
        bubble.fade(to: 1, over: 0.15)
        bubble.ignoresMouseEvents = false
        bubble.takesKeys = true
        bubble.makeKeyAndOrderFront(nil)
    }

    private func typed(_ text: String) {
        model.typing = false
        model.draft = ""
        bubble.takesKeys = false
        // Ordering out gives the keyboard back to the app underneath.
        bubble.orderOut(nil)
        bubble.ignoresMouseEvents = true
        bubble.alphaValue = 0
        model.shown = false
        model.text = ""
        model.step = ""
        bubble.orderFrontRegardless()
        let clean = text.trimmingCharacters(in: .whitespaces)
        if !clean.isEmpty { onTyped(clean) }
    }
}

private struct OrbView: View {
    @ObservedObject var model: Hud.Model
    let click: () -> Void

    var body: some View {
        Orb(mood: model.mood, level: model.level, size: 34)
            .overlay(alignment: .bottomTrailing) {
                if model.jobs > 0 {
                    Text("\(model.jobs)").font(Type.body(9, .semibold)).foregroundStyle(Otag.ink)
                        .frame(width: 15, height: 15).background(Circle().fill(Otag.peach)).offset(x: 4, y: 3)
                }
            }
            .padding(.top, 8)
            .contentShape(Circle())
            .onTapGesture(perform: click)
            .help("Görevleri göster veya gizle")
    }
}

private struct BubbleView: View {
    @ObservedObject var model: Hud.Model
    let send: (String) -> Void
    let cancel: () -> Void
    @FocusState private var focused: Bool

    var body: some View {
        VStack(spacing: 8) {
            Color.clear.frame(width: 1, height: 50) // The orb hangs here.
            if model.typing {
                TextField("Ne yapayım?", text: $model.draft)
                    .textFieldStyle(.plain).font(Type.body(15)).focused($focused)
                    .onSubmit { send(model.draft) }
                    .onExitCommand(perform: cancel)
                    .frame(width: 340).padding(.horizontal, 18).padding(.vertical, 12)
                    .glassEffect(.regular, in: .capsule)
                    .onAppear { focused = true }
            } else if !model.text.isEmpty {
                Text(model.text)
                    .font(Type.body(13, .medium)).lineSpacing(2.5).foregroundStyle(.primary)
                    .lineLimit(12).multilineTextAlignment(.leading)
                    .frame(maxWidth: 360, alignment: .leading).fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 18).padding(.vertical, 12)
                    .glassEffect(model.mood == .question ? .regular.tint(Otag.orange.opacity(0.28)) : .regular, in: .rect(cornerRadius: 22))
            } else if !model.step.isEmpty {
                Text(model.step).contentTransition(.opacity).font(Type.body(11, .medium)).foregroundStyle(.secondary).lineLimit(1)
                    .frame(maxWidth: 260).padding(.horizontal, 12).padding(.vertical, 6)
                    .glassEffect(.regular, in: .capsule)
            }
        }
        .scaleEffect(model.shown ? 1 : 0.95, anchor: UnitPoint(x: 0.5, y: 0.35))
        .blur(radius: model.shown ? 0 : 5)
    }
}
