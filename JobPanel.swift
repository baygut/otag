import SwiftUI

/// The jobs at the right edge of the screen: what each one is doing, what it found, and what it needs.
struct JobPanel: View {
    @ObservedObject var jobs: Jobs
    @ObservedObject private var settings = Settings.shared
    let close: () -> Void
    let open: (Job) -> Void

    var body: some View {
        GlassEffectContainer(spacing: 10) {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    Text(L("Görevler", "Jobs")).font(Type.heading(15))
                    Spacer()
                    Button(action: close) { Image(systemName: "xmark").font(.system(size: 10, weight: .bold)) }
                        .buttonStyle(OtagButton(kind: .round)).help(L("Gizle", "Hide"))
                }
                .padding(.leading, 16).padding(.trailing, 8).padding(.vertical, 8)
                .glassEffect(.regular, in: .capsule)
                if jobs.all.isEmpty {
                    Text(L("Henüz görev yok. \"Arka planda şunu yap\" de, sen işine devam et.", "No jobs yet. Say \"do this in the background\" and go on with your work."))
                        .font(Type.body(12)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                        .padding(16).frame(maxWidth: .infinity, alignment: .leading)
                        .glassEffect(.regular, in: .rect(cornerRadius: 22))
                }
                ForEach(jobs.all.prefix(5)) { job in
                    JobRow(job: job, jobs: jobs, open: { open(job) })
                        .transition(.move(edge: .trailing).combined(with: .opacity))
                }
            }
        }
        .id(settings.language)
        .frame(width: 310)
        .animation(.spring(duration: 0.4), value: jobs.all.count)
    }
}

private struct JobRow: View {
    @ObservedObject var job: Job
    let jobs: Jobs
    let open: () -> Void
    @State private var reply = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 9) {
            HStack(alignment: .top, spacing: 10) {
                icon.frame(width: 18, height: 18)
                VStack(alignment: .leading, spacing: 3) {
                    Text(job.title).font(Type.body(13, .semibold)).lineLimit(2)
                    TimelineView(.periodic(from: job.started, by: 1)) { now in
                        Text("\(status) · \(time((job.ended ?? now.date).timeIntervalSince(job.started)))")
                            .font(Type.body(11)).foregroundStyle(.secondary).lineLimit(1).monospacedDigit()
                    }
                }
                Spacer(minLength: 4)
                Button { job.isOpen && job.state != .question ? jobs.stop(job) : jobs.remove(job) } label: {
                    Image(systemName: job.isOpen && job.state != .question ? "stop.fill" : "xmark").font(.system(size: 9, weight: .bold))
                }
                .buttonStyle(OtagButton(kind: .round))
                .help(job.isOpen ? L("Durdur", "Stop") : L("Kaldır", "Remove"))
            }
            if let approval = job.approval { ApprovalView(approval: approval) { jobs.decide(job, $0) } }
            if !job.text.isEmpty {
                Text(LocalizedStringKey(job.text.replacingOccurrences(of: "\n- ", with: "\n• ").replacingOccurrences(of: #"^- "#, with: "• ", options: .regularExpression))).font(Type.body(12)).lineSpacing(2).lineLimit(job.state == .question ? 8 : 5)
                    .fixedSize(horizontal: false, vertical: true).foregroundStyle(.primary.opacity(0.9))
                HStack(spacing: 8) {
                    CopyButton(text: job.text)
                    if job.state == .done { Button(L("Aç", "Open"), action: open).buttonStyle(OtagButton()) }
                }
                .font(Type.body(11, .medium))
            }
        }
        .padding(14).frame(maxWidth: .infinity, alignment: .leading)
        .glassEffect(needsUser ? .regular.tint(Otag.orange.opacity(0.22)) : .regular, in: .rect(cornerRadius: 22))
    }

    private var needsUser: Bool { job.state == .approval || job.state == .question }

    @ViewBuilder private var icon: some View {
        switch job.state {
        case .starting, .working: ProgressView().controlSize(.small).tint(Otag.orange)
        case .approval: Image(systemName: "hand.raised.fill").foregroundStyle(Otag.orange)
        case .question: Image(systemName: "questionmark.circle.fill").foregroundStyle(Otag.orange)
        case .done: Image(systemName: "checkmark.circle.fill").foregroundStyle(Otag.green)
        case .failed: Image(systemName: "exclamationmark.circle.fill").foregroundStyle(Otag.red)
        case .stopped: Image(systemName: "stop.circle.fill").foregroundStyle(Otag.muted)
        }
    }

    private var status: String {
        switch job.state {
        case .starting, .working: return job.step
        case .approval: return L("Onayını bekliyor", "Needs your approval")
        case .question: return L("Cevabını bekliyor", "Waiting for your answer")
        case .done: return L("Bitti", "Done")
        case .failed: return L("Olmadı", "Failed")
        case .stopped: return L("Durduruldu", "Stopped")
        }
    }

    private func time(_ s: TimeInterval) -> String { s < 60 ? "\(Int(s)) \(L("sn", "s"))" : "\(Int(s) / 60) \(L("dk", "min")) \(Int(s) % 60) \(L("sn", "s"))" }
}

/// Says exactly what would be done. Only a click decides: the open microphone could mishear a yes.
struct ApprovalView: View {
    let approval: Job.Approval
    let decide: (Bool) -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("\(approval.service): \(approval.action)").font(Type.body(12, .semibold))
            ScrollView {
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(approval.details, id: \.0) { key, value in
                        VStack(alignment: .leading, spacing: 1) {
                            Text(key).font(Type.body(10, .medium)).foregroundStyle(.secondary)
                            Text(verbatim: value).font(Type.body(12)).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                        }
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(height: min(190, CGFloat(approval.details.reduce(0) { $0 + 34 + ($1.1.count / 38) * 15 })))
            HStack(spacing: 8) {
                Button(L("Vazgeç", "Cancel")) { decide(false) }.buttonStyle(OtagButton())
                Button(L("Onayla", "Approve")) { decide(true) }.buttonStyle(OtagButton(kind: .main))
            }
            .font(Type.body(12, .semibold))
        }
    }
}

struct CopyButton: View {
    let text: String
    @State private var copied = false

    var body: some View {
        Button {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(text, forType: .string)
            copied = true
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { copied = false }
        } label: { Label(copied ? L("Kopyalandı", "Copied") : L("Kopyala", "Copy"), systemImage: copied ? "checkmark" : "doc.on.doc") }
            .buttonStyle(OtagButton())
    }
}
