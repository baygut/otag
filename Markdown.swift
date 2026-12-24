import SwiftUI

/// The parts of a Markdown text that models really write. Anything it does not know stays plain text.
enum MarkdownBlock: Equatable {
    case heading(Int, String), paragraph(String), item(depth: Int, mark: String, String), quote(String), code(String), table([[String]]), rule

    static func parse(_ text: String) -> [MarkdownBlock] {
        var blocks: [MarkdownBlock] = [], open: [String] = [], code: [String]?, rows: [[String]] = []
        func endParagraph() { if !open.isEmpty { blocks.append(.paragraph(open.joined(separator: "\n"))); open = [] } }
        func endTable() { if !rows.isEmpty { blocks.append(.table(rows)); rows = [] } }
        for raw in text.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n") {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.hasPrefix("```") {
                if let lines = code { blocks.append(.code(lines.joined(separator: "\n"))); code = nil } else { endParagraph(); endTable(); code = [] }
                continue
            }
            if code != nil { code!.append(raw); continue }
            if line.hasPrefix("|"), line.dropFirst().contains("|") {
                endParagraph()
                let cells = line.trimmingCharacters(in: CharacterSet(charactersIn: "|")).components(separatedBy: "|").map { $0.trimmingCharacters(in: .whitespaces) }
                // The line of dashes under the header only says where the header ends.
                if !cells.allSatisfy({ !$0.isEmpty && $0.allSatisfy { "-: ".contains($0) } }) { rows.append(cells) }
                continue
            }
            endTable()
            if line.isEmpty { endParagraph(); continue }
            if line.count >= 3, Set(line).count == 1, "-*_".contains(line.first!) { endParagraph(); blocks.append(.rule); continue }
            if let mark = line.range(of: #"^#{1,6}\s+"#, options: .regularExpression) {
                endParagraph()
                blocks.append(.heading(line[mark].filter { $0 == "#" }.count, String(line[mark.upperBound...]).trimmingCharacters(in: CharacterSet(charactersIn: "# "))))
                continue
            }
            let depth = min(3, raw.prefix { $0 == " " || $0 == "\t" }.reduce(0) { $0 + ($1 == "\t" ? 2 : 1) } / 2)
            if let mark = line.range(of: #"^([-*+•]|\d{1,3}[.)])\s+"#, options: .regularExpression) {
                endParagraph()
                let sign = line[mark].trimmingCharacters(in: .whitespaces), rest = String(line[mark.upperBound...])
                if sign.first!.isNumber { blocks.append(.item(depth: depth, mark: sign.dropLast() + ".", rest)) } else if let box = rest.range(of: #"^\[[ xX]\]\s+"#, options: .regularExpression) {
                    blocks.append(.item(depth: depth, mark: rest[box].lowercased().contains("x") ? "☑" : "☐", String(rest[box.upperBound...])))
                } else { blocks.append(.item(depth: depth, mark: "•", rest)) }
                continue
            }
            if line.hasPrefix(">") { endParagraph(); blocks.append(.quote(line.drop { $0 == ">" || $0 == " " }.description)); continue }
            // A line that goes on under a list belongs to its last item.
            if open.isEmpty, raw.first == " ", case .item(let d, let m, let t)? = blocks.last { blocks[blocks.count - 1] = .item(depth: d, mark: m, t + " " + line); continue }
            open.append(line)
        }
        // A block that was cut off is still code.
        if let lines = code { blocks.append(.code(lines.joined(separator: "\n"))) }
        endParagraph()
        endTable()
        return blocks
    }

    /// Whether it is worth showing as more than plain text.
    static func isIn(_ text: String) -> Bool {
        text.range(of: #"\*\*[^*\n]+\*\*|`[^`\n]+`|\[[^\]\n]+\]\([^)\n]+\)|(^|\n)\s*(#{1,6}\s|[-*+]\s|>\s|\|.+\||```)"#, options: .regularExpression) != nil
    }

    /// Bold, italics, code, links; addresses without brackets become links too.
    static func inline(_ text: String) -> AttributedString {
        var out = (try? AttributedString(markdown: text, options: .init(interpretedSyntax: .inlineOnlyPreservingWhitespace))) ?? AttributedString(text)
        let plain = String(out.characters)
        if let finder = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue) {
            for found in finder.matches(in: plain, range: NSRange(plain.startIndex..., in: plain)) {
                guard let url = found.url, ["http", "https"].contains(url.scheme), let range = Range(found.range, in: plain), let start = AttributedString.Index(range.lowerBound, within: out), let end = AttributedString.Index(range.upperBound, within: out),
                      out[start..<end].link == nil else { continue }
                out[start..<end].link = url
            }
        }
        return out
    }
}

/// Shows a model's answer the way it was meant.
struct Markdown: View {
    let text: String
    var size: CGFloat = 14
    var weight = Font.Weight.regular
    /// At most this many lines, for places that only give a taste.
    var lines: Int?

    var body: some View {
        VStack(alignment: .leading, spacing: size * 0.5) {
            ForEach(Array(MarkdownBlock.parse(short).enumerated()), id: \.offset) { i, block in
                view(block).padding(.top, i > 0 && isHeading(block) ? size * 0.35 : 0)
            }
        }
        .tint(Otag.accent)
    }

    private var short: String {
        guard let lines else { return text }
        let all = text.components(separatedBy: "\n"), cut = all.prefix(lines).joined(separator: "\n"), most = lines * 90
        return all.count > lines || cut.count > most ? String(cut.prefix(most)).trimmingCharacters(in: .whitespacesAndNewlines) + "…" : text
    }

    private func isHeading(_ block: MarkdownBlock) -> Bool { if case .heading = block { true } else { false } }

    private func words(_ s: String, _ size: CGFloat, _ weight: Font.Weight) -> some View {
        var styled = MarkdownBlock.inline(s)
        for run in styled.runs {
            let kind = run.inlinePresentationIntent ?? []
            if kind.contains(.code) {
                styled[run.range].font = .system(size: size * 0.93, design: .monospaced)
                styled[run.range].backgroundColor = .white.opacity(0.12)
            } else if kind.contains(.stronglyEmphasized) { styled[run.range].font = Type.body(size, .semibold) } else if kind.contains(.emphasized) { styled[run.range].font = .system(size: size, weight: weight).italic() }
            if run.link != nil { styled[run.range].foregroundColor = Otag.accent; styled[run.range].underlineStyle = .single }
        }
        return Text(styled).font(Type.body(size, weight)).lineSpacing(size * 0.24).multilineTextAlignment(.leading).fixedSize(horizontal: false, vertical: true)
    }

    @ViewBuilder private func view(_ block: MarkdownBlock) -> some View {
        switch block {
        case .heading(let level, let s): words(s, size * (level == 1 ? 1.28 : level == 2 ? 1.15 : 1.04), .semibold)
        case .paragraph(let s): words(s, size, weight)
        case .item(let depth, let mark, let s):
            HStack(alignment: .firstTextBaseline, spacing: size * 0.5) {
                Text(mark).font(Type.body(size, .medium)).monospacedDigit().foregroundStyle(Otag.accent).frame(minWidth: size * 0.75, alignment: .trailing)
                words(s, size, weight)
            }
            .padding(.leading, CGFloat(depth) * size * 1.2)
        case .quote(let s):
            words(s, size, weight).opacity(0.8).padding(.leading, size * 0.8).overlay(alignment: .leading) { Capsule().fill(Otag.orange.opacity(0.7)).frame(width: 2.5) }
        case .code(let s):
            ScrollView(.horizontal, showsIndicators: false) { Text(verbatim: s).font(.system(size: size * 0.9, design: .monospaced)).lineSpacing(3).fixedSize().padding(size * 0.75) }
                .background(.black.opacity(0.28), in: .rect(cornerRadius: 10))
        case .table(let rows):
            Grid(alignment: .topLeading, horizontalSpacing: size * 1.1, verticalSpacing: size * 0.45) {
                ForEach(Array(rows.enumerated()), id: \.offset) { i, row in
                    GridRow { ForEach(Array(row.enumerated()), id: \.offset) { _, cell in words(cell, size * 0.93, i == 0 ? .semibold : weight) } }
                    if i == 0 { Rectangle().fill(.white.opacity(0.18)).frame(height: 1).gridCellUnsizedAxes(.horizontal) }
                }
            }
        case .rule: Rectangle().fill(.white.opacity(0.18)).frame(height: 1)
        }
    }
}
