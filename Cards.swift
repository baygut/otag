import SwiftUI

/// Things Otag puts on the screen for the user to use: text to copy, a list to tick, options to choose
/// from, a table, a timer.
struct Card: Identifiable {
    enum Kind: String { case text, list, choices, table, timer }
    let id = UUID()
    let kind: Kind
    let title: String
    let body: String
    var lines: [String] {
        body.components(separatedBy: "\n").map { $0.trimmingCharacters(in: CharacterSet(charactersIn: " -•*")) }.filter { !$0.isEmpty }
    }
}

final class Cards {
    /// The user chose an option; it counts as something they said.
    var onChoice: (String) -> Void = { _ in }
    private var open: [(id: UUID, panel: GlassPanel)] = []

    func show(_ card: Card) {
        // Five at most, so that the screen stays the user's.
        if open.count >= 5 { close(open[0].id) }
        let panel = GlassPanel(.topRight(dx: 346 + CGFloat(open.count) * 22, dy: 144 + CGFloat(open.count) * 50), clicks: true) {
            CardView(card: card, close: { [weak self] in self?.close(card.id) }, choose: { [weak self] in
                self?.close(card.id)
                self?.onChoice($0)
            })
        }
        panel.takesKeys = card.kind == .text
        panel.isMovableByWindowBackground = true
        panel.level = .floating
        open.append((card.id, panel))
        panel.alphaValue = 0
        panel.orderFrontRegardless()
        panel.fade(to: 1, over: 0.22)
    }

    func closeAll() { open.map(\.id).forEach(close) }

    private func close(_ id: UUID) {
        guard let i = open.firstIndex(where: { $0.id == id }) else { return }
        let panel = open.remove(at: i).panel
        panel.ignoresMouseEvents = true
        panel.fade(to: 0, over: 0.28) { panel.orderOut(nil) }
    }
}

private struct CardView: View {
    let card: Card
    let close: () -> Void
    let choose: (String) -> Void
    @State private var text: String
    @State private var ticked: Set<Int> = []
    @State private var end = Date()

    init(card: Card, close: @escaping () -> Void, choose: @escaping (String) -> Void) {
        self.card = card
        self.close = close
        self.choose = choose
        _text = State(initialValue: card.body)
        _end = State(initialValue: Date().addingTimeInterval(Double(card.body.filter(\.isNumber)) ?? 60))
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(card.title).font(Type.heading(16)).lineLimit(2)
                Spacer(minLength: 12)
                Button(action: close) { Image(systemName: "xmark").font(.system(size: 10, weight: .bold)) }
                    .buttonStyle(OtagButton(kind: .round))
            }
            content
            if card.kind == .text || card.kind == .table || card.kind == .list {
                HStack {
                    if card.kind == .text {
                        Text("\(text.split { $0.isWhitespace }.count) kelime").font(Type.body(11)).foregroundStyle(.secondary)
                    }
                    Spacer()
                    CopyButton(text: card.kind == .text ? text : card.body).font(Type.body(12, .medium))
                }
            }
        }
        .padding(18).frame(width: 380)
        .glassEffect(.regular, in: .rect(cornerRadius: 26))
    }

    @ViewBuilder private var content: some View {
        switch card.kind {
        case .text:
            TextEditor(text: $text).font(Type.body(14)).lineSpacing(4).scrollContentBackground(.hidden)
                .frame(height: min(320, max(90, CGFloat(card.body.count / 44 + card.body.filter { $0 == "\n" }.count + 2) * 21)))
                .padding(8).background(.black.opacity(0.22), in: .rect(cornerRadius: 14))
        case .list:
            VStack(alignment: .leading, spacing: 9) {
                ForEach(Array(card.lines.enumerated()), id: \.offset) { i, line in
                    Button { ticked.formSymmetricDifference([i]) } label: {
                        HStack(alignment: .firstTextBaseline, spacing: 9) {
                            Image(systemName: ticked.contains(i) ? "checkmark.circle.fill" : "circle").foregroundStyle(Otag.orange)
                            Text(line).font(Type.body(13)).strikethrough(ticked.contains(i)).opacity(ticked.contains(i) ? 0.55 : 1)
                                .multilineTextAlignment(.leading)
                            Spacer(minLength: 0)
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }
            }
        case .choices:
            VStack(spacing: 8) {
                ForEach(card.lines, id: \.self) { line in
                    Button { choose(line) } label: {
                        Text(line).font(Type.body(13, .medium)).frame(maxWidth: .infinity, alignment: .leading).padding(.vertical, 4)
                    }
                    .buttonStyle(OtagButton())
                }
            }
        case .table:
            let rows = card.lines.map { $0.split(separator: "|", omittingEmptySubsequences: false).map { $0.trimmingCharacters(in: .whitespaces) } }
            Grid(alignment: .topLeading, horizontalSpacing: 16, verticalSpacing: 7) {
                ForEach(Array(rows.enumerated()), id: \.offset) { i, row in
                    GridRow {
                        ForEach(Array(row.enumerated()), id: \.offset) { _, cell in
                            Text(cell).font(Type.body(12, i == 0 ? .semibold : .regular)).foregroundStyle(i == 0 ? AnyShapeStyle(Otag.accent) : AnyShapeStyle(.primary))
                                .fixedSize(horizontal: false, vertical: true)
                        }
                    }
                    if i == 0 { Divider().gridCellUnsizedAxes(.horizontal) }
                }
            }
        case .timer:
            TimelineView(.periodic(from: .now, by: 1)) { now in
                let left = max(0, Int(end.timeIntervalSince(now.date).rounded()))
                Text(left == 0 ? "Süre doldu" : String(format: "%d:%02d", left / 60, left % 60))
                    .font(Type.heading(40)).monospacedDigit().foregroundStyle(left == 0 ? Otag.orange : .primary)
                    .frame(maxWidth: .infinity)
                    .onChange(of: left == 0) { _, done in if done { NSSound(named: "Glass")?.play() } }
            }
        }
    }
}
