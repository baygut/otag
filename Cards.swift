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

struct CardView: View {
    let card: Card
    let close: () -> Void
    let choose: (String) -> Void
    @State private var text: String
    @State private var ticked: Set<Int> = []
    @State private var end = Date()
    /// Formatted text is shown as such, and as plain text while it is changed.
    @State private var isEditing = false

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
                        let count = text.split { $0.isWhitespace }.count
                        Text(L("\(count) kelime", some(count, "word"))).font(Type.body(11)).foregroundStyle(.secondary)
                    }
                    Spacer()
                    if card.kind == .text, isEditing || MarkdownBlock.isIn(text) {
                        Button(isEditing ? L("Bitti", "Done") : L("Düzenle", "Edit")) { isEditing.toggle() }.buttonStyle(OtagButton()).font(Type.body(12, .medium))
                    }
                    CopyButton(text: card.kind == .text ? text : card.body).font(Type.body(12, .medium))
                }
            }
        }
        .padding(20).frame(width: 440)
        .glassEffect(.regular, in: .rect(cornerRadius: 26))
    }

    @ViewBuilder private var content: some View {
        switch card.kind {
        case .text where !isEditing && MarkdownBlock.isIn(text):
            Fitted(most: 380) { Markdown(text: text).textSelection(.enabled) }
                .padding(14).background(.black.opacity(0.22), in: .rect(cornerRadius: 14))
        case .text:
            TextEditor(text: $text).font(Type.body(14)).lineSpacing(4).scrollContentBackground(.hidden)
                .frame(height: min(340, max(76, CGFloat(card.body.count / 52 + card.body.filter { $0 == "\n" }.count + 2) * 21)))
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
                Text(left == 0 ? L("Süre doldu", "Time is up") : String(format: "%d:%02d", left / 60, left % 60))
                    .font(Type.heading(40)).monospacedDigit().foregroundStyle(left == 0 ? Otag.orange : .primary)
                    .frame(maxWidth: .infinity)
                    .onChange(of: left == 0) { _, done in if done { NSSound(named: "Glass")?.play() } }
            }
        }
    }
}

/// As high as what is in it, and scrolling from a certain height on.
private struct Fitted<Content: View>: View {
    let most: CGFloat
    @ViewBuilder let content: Content
    @State private var height: CGFloat = 60

    var body: some View {
        ScrollView {
            content.frame(maxWidth: .infinity, alignment: .leading).onGeometryChange(for: CGFloat.self) { $0.size.height } action: { height = $0 }
        }
        .scrollBounceBehavior(.basedOnSize).frame(height: min(height, most))
    }
}
