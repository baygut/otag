import AppKit

/// What Otag remembers between runs: the conversation, finished jobs and saved things. Kept on this Mac,
/// in ~/Library/Application Support/Otag. Used on the main thread only.
final class Store: ObservableObject {
    struct Turn: Codable, Identifiable { var id = UUID(); var at = Date(); let user: String; let otag: String; var asked = false; var app: String?; var steps: [String]? }
    struct Saved: Codable, Identifiable { var id = UUID(); var at = Date(); var title: String; var text: String; var picture: String? }
    struct OldJob: Codable, Identifiable { var id = UUID(); var at = Date(); let title: String; let text: String; let ok: Bool; var seconds: Double?; var steps: [String]?; var instructions: String? }
    private struct File: Codable { var turns: [Turn] = []; var saved: [Saved] = []; var jobs: [OldJob] = [] }

    @Published private(set) var turns: [Turn] = []
    @Published private(set) var saved: [Saved] = []
    @Published private(set) var jobs: [OldJob] = []

    let folder: URL
    private var file: URL { folder.appendingPathComponent("memory.json") }
    private var writing: DispatchWorkItem?

    init() {
        let support = option("--store").map { URL(fileURLWithPath: $0) }
            ?? FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Otag")
        folder = support
        try? FileManager.default.createDirectory(at: support.appendingPathComponent("Pictures"), withIntermediateDirectories: true)
        guard let data = try? Data(contentsOf: file) else { return }
        guard let old = try? JSONDecoder().decode(File.self, from: data) else {
            // Never write over a memory that could not be read.
            try? FileManager.default.moveItem(at: file, to: support.appendingPathComponent("memory-unreadable-\(Int(Date().timeIntervalSince1970)).json"))
            return
        }
        (turns, saved, jobs) = (old.turns, old.saved, old.jobs)
    }

    func add(user: String, otag: String, asked: Bool = false, app: String? = nil, steps: [String] = []) {
        turns.append(Turn(user: user, otag: otag, asked: asked, app: app, steps: steps))
        if turns.count > 300 { turns.removeFirst(turns.count - 300) }
        write()
    }

    func add(_ job: Job, ok: Bool) {
        jobs.insert(OldJob(title: job.title, text: job.text, ok: ok, seconds: job.ended.map { $0.timeIntervalSince(job.started) }, steps: job.trail,
                           instructions: job.instructions), at: 0)
        if jobs.count > 60 { jobs.removeLast(jobs.count - 60) }
        write()
    }

    func save(_ title: String, _ text: String, picture: Data? = nil) {
        var item = Saved(title: title, text: text)
        if let picture {
            let name = "Pictures/\(item.id.uuidString).png"
            if (try? picture.write(to: folder.appendingPathComponent(name))) != nil { item.picture = name }
        }
        saved.insert(item, at: 0)
        write()
    }

    func remove(_ item: Saved) {
        if let picture = item.picture { try? FileManager.default.removeItem(at: folder.appendingPathComponent(picture)) }
        saved.removeAll { $0.id == item.id }
        write()
    }

    func forgetConversation() { turns = []; jobs = []; write() }

    func picture(_ item: Saved) -> NSImage? { item.picture.flatMap { NSImage(contentsOf: folder.appendingPathComponent($0)) } }

    /// The end of the conversation, so that a new start goes on from there.
    var recent: String {
        turns.suffix(12).map { "User: \($0.user.prefix(300))\nYou: \($0.otag.prefix(300))" }.joined(separator: "\n")
    }

    var savedTitles: String { saved.prefix(25).map { "- \($0.title): \($0.text.prefix(120))" }.joined(separator: "\n") }

    private func write() {
        writing?.cancel()
        let item = DispatchWorkItem { [weak self] in self?.writeNow() }
        writing = item
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5, execute: item)
    }

    func writeNow() {
        writing?.cancel()
        guard let data = try? JSONEncoder().encode(File(turns: turns, saved: saved, jobs: jobs)) else { return }
        do {
            try data.write(to: file, options: .atomic)
            try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
        } catch { print("memory could not be written: \(error.localizedDescription)") }
    }
}
