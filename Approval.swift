import SwiftUI

/// Asks for a yes right under the orb. It says in plain words what would happen, shows the thing itself (the
/// message as a message), and its buttons name what they do. A click decides, or a clear yes or no by voice
/// (see Verdict).
struct ApprovalCard: View {
    @ObservedObject var job: Job
    let decide: (Bool) -> Void

    var body: some View {
        if let approval = job.approval {
            let plan = Plan(approval)
            VStack(alignment: .leading, spacing: 0) {
                HStack(spacing: 13) {
                    Image(systemName: plan.icon).font(.system(size: 17, weight: .semibold)).foregroundStyle(plan.isRisky ? .white : Otag.ink)
                        .frame(width: 42, height: 42).background(Circle().fill(plan.color))
                    VStack(alignment: .leading, spacing: 3) {
                        Text(plan.question).font(Type.heading(17))
                        Text(approval.service == approval.service.lowercased() ? approval.service.capitalized : approval.service).font(Type.body(12.5)).foregroundStyle(.white.opacity(0.68))
                    }
                    Spacer(minLength: 0)
                }
                .padding(.bottom, 16)

                VStack(alignment: .leading, spacing: 0) {
                    ForEach(Array(plan.rows.enumerated()), id: \.offset) { i, row in
                        HStack(alignment: .firstTextBaseline, spacing: 12) {
                            Text(row.name).foregroundStyle(.white.opacity(0.6)).frame(width: 62, alignment: .leading)
                            Text(verbatim: row.value).font(Type.body(13, .medium)).lineLimit(3).textSelection(.enabled)
                            Spacer(minLength: 0)
                        }
                        .font(Type.body(13)).padding(.vertical, 9)
                        if i < plan.rows.count - 1 || plan.message != nil { Rectangle().fill(.white.opacity(0.09)).frame(height: 1) }
                    }
                    if let message = plan.message { MessageText(text: message) }
                }
                .padding(.horizontal, 15).padding(.vertical, 5)
                .background(.black.opacity(0.26), in: .rect(cornerRadius: 16))

                HStack(spacing: 10) {
                    Button { decide(false) } label: { Text(plan.no) }.buttonStyle(WideButton(color: nil))
                    Button { decide(true) } label: { Label(plan.yes, systemImage: plan.icon) }.buttonStyle(WideButton(color: plan.color, ink: plan.isRisky ? .white : Otag.ink))
                }
                .padding(.top, 14)

                Label(L("\"\(plan.sayYes)\" ya da \"\(plan.no.lowercased(with: Settings.locale))\" da diyebilirsin", "You can also say \"\(plan.sayYes)\" or \"\(plan.no.lowercased())\""), systemImage: "mic.fill")
                    .font(Type.body(11.5)).foregroundStyle(.white.opacity(0.6)).frame(maxWidth: .infinity).padding(.top, 12)
            }
            .padding(18).frame(width: 420)
            .glassEffect(.regular, in: .rect(cornerRadius: 28))
        }
    }

    /// The words, the sign and the order of the details for one action.
    private struct Plan {
        var question = L("Devam edeyim mi?", "Shall I go on?"), yes = L("Onayla", "Approve"), no = L("Vazgeç", "Cancel"), sayYes = L("Onaylıyorum", "Approve")
        var icon = "checkmark", color = Otag.orange, isRisky = false
        var rows: [(name: String, value: String)] = [], message: String?

        init(_ approval: Job.Approval) {
            let action = approval.action.lowercased(), words = Set(action.split { !$0.isLetter }.map(String.init))
            func does(_ any: String...) -> Bool { any.contains { word in words.contains(word) || action.hasPrefix(word) } }
            if does("delete", "trash", "remove") {
                (question, yes, no, sayYes) = (L("Silinsin mi?", "Delete this?"), L("Sil", "Delete"), L("Silme", "Don't delete"), L("Evet sil", "Yes, delete"))
                (icon, color, isRisky) = ("trash.fill", Color(hex: 0xD6453D), true)
            } else if does("send", "reply", "forward") {
                (question, yes, no, sayYes) = (L("Mesaj gönderilsin mi?", "Send this message?"), L("Gönder", "Send"), L("Gönderme", "Don't send"), L("Evet gönder", "Yes, send"))
                icon = "paperplane.fill"
            } else if does("share", "invite", "publish") {
                (question, yes, no, sayYes) = (L("Paylaşılsın mı?", "Share this?"), L("Paylaş", "Share"), L("Paylaşma", "Don't share"), L("Evet paylaş", "Yes, share"))
                icon = "square.and.arrow.up.fill"
            } else if does("pay", "buy", "purchase", "transfer", "refund") {
                (question, icon, isRisky, color) = (L("Ödeme yapılsın mı?", "Make this payment?"), "creditcard.fill", true, Color(hex: 0xD6453D))
            } else if does("merge") {
                (question, yes, no) = (L("Birleştirilsin mi?", "Merge this?"), L("Birleştir", "Merge"), L("Birleştirme", "Don't merge"))
                icon = "arrow.triangle.merge"
            }
            let texts = ["text", "body", "message", "content", "command"], people = ["to", "recipient", "recipients", "user", "chat", "channel", "cc", "bcc", "email"]
            let names = ["to": L("Kime", "To"), "recipient": L("Kime", "To"), "recipients": L("Kime", "To"), "user": L("Kime", "To"), "email": L("Kime", "To"), "cc": "Cc", "bcc": "Bcc", "chat": L("Sohbet", "Chat"),
                         "channel": L("Kanal", "Channel"), "subject": L("Konu", "Subject"), "title": L("Başlık", "Title"), "id": L("Kimlik", "ID"), "amount": L("Tutar", "Amount"), "file_name": L("Dosya", "File"), "filename": L("Dosya", "File"), "name": L("Ad", "Name")]
            // Who first, then about what, then everything else: nothing that would be sent is left out.
            func rank(_ key: String) -> Int { people.firstIndex(of: key) ?? (["subject", "title"].contains(key) ? 20 : 30) }
            let shown = approval.details.filter { !$0.1.isEmpty && $0.1 != "null" && $0.1 != "[]" }
            message = shown.first { texts.contains($0.0.lowercased()) }?.1
            let used = shown.first { texts.contains($0.0.lowercased()) }?.0
            rows = shown.filter { $0.0 != used }.sorted { rank($0.0.lowercased()) < rank($1.0.lowercased()) }.map { key, value in
                (names[key.lowercased()] ?? key.replacingOccurrences(of: "_", with: " ").capitalized, value.trimmingCharacters(in: CharacterSet(charactersIn: "[]\"")).replacingOccurrences(of: "\",\"", with: ", "))
            }
        }
    }
}

/// The message as it would be read, scrolling when it is long.
private struct MessageText: View {
    let text: String
    @State private var height: CGFloat = 40

    var body: some View {
        ScrollView {
            Text(verbatim: text).font(Type.body(14.5)).lineSpacing(4).textSelection(.enabled)
                .frame(maxWidth: .infinity, alignment: .leading).padding(.vertical, 11)
                .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { height = $0 }
        }
        .scrollBounceBehavior(.basedOnSize)
        .frame(height: min(height, 190))
    }
}

struct WideButton: ButtonStyle {
    let color: Color?
    var ink = Color.white

    func makeBody(configuration: Configuration) -> some View { Look(configuration: configuration, color: color, ink: ink) }

    private struct Look: View {
        let configuration: Configuration
        let color: Color?
        let ink: Color
        @State private var over = false

        var body: some View {
            configuration.label.font(Type.body(14.5, .semibold)).foregroundStyle(ink)
                .frame(maxWidth: .infinity).frame(height: 42)
                .background(Capsule().fill(color ?? .white.opacity(over ? 0.22 : 0.13)))
                .brightness(color != nil && over ? 0.06 : 0)
                .scaleEffect(configuration.isPressed ? 0.97 : 1).contentShape(Capsule())
                .onHover { over = $0 }.animation(.easeOut(duration: 0.12), value: over)
        }
    }
}
