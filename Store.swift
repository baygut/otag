import AppKit

/// What Otag remembers between runs: the conversation, finished jobs and saved things. Kept on this Mac,
/// in ~/Library/Application Support/Otag. Used on the main thread only.
final class Store: ObservableObject {
    struct Turn: Codable, Identifiable { var id = UUID(); var at = Date(); let user: String; let otag: String; var asked = false; var app: String?; var steps: [String]? }
    struct Saved: Codable, Identifiable { var id = UUID(); var at = Date(); var title: String; var text: String; var picture: String? }
    struct OldJob: Codable, Identifiable { var id = UUID(); var at = Date(); let title: String; let text: String; let ok: Bool; var seconds: Double?; var steps: [String]?; var instructions: String? }
    /// Something that stays true: what the user calls a place, a person or a habit, and what they mean by it.
    struct Fact: Codable, Identifiable { var id = UUID(); var at = Date(); var name: String; var meaning: String }
    private struct File: Codable { var turns: [Turn] = []; var saved: [Saved] = []; var jobs: [OldJob] = []; var facts: [Fact]? }

    @Published private(set) var turns: [Turn] = []
    @Published private(set) var saved: [Saved] = []
    @Published private(set) var jobs: [OldJob] = []
    @Published private(set) var facts: [Fact] = []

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
        (turns, saved, jobs, facts) = (old.turns, old.saved, old.jobs, old.facts ?? [])
        tell()
    }

    func add(user: String, otag: String, asked: Bool = false, app: String? = nil, steps: [String] = []) {
        turns.append(Turn(user: user, otag: otag, asked: asked, app: app, steps: steps))
        tell()
        if turns.count > 300 { turns.removeFirst(turns.count - 300) }
        write()
    }

    /// Puts an answer that came later in the place of "I am looking".
    func answer(_ words: String, _ text: String, steps: [String]) {
        if let i = turns.lastIndex(where: { $0.user == words }) {
            let old = turns[i]
            turns[i] = Turn(id: old.id, at: old.at, user: old.user, otag: text, app: nil, steps: steps)
        } else { turns.append(Turn(user: words, otag: text, steps: steps)) }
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

    func forgetConversation() { turns = []; jobs = []; tell(); write() }

    // MARK: - What stays true

    /// The same name said again replaces what it meant.
    func remember(_ name: String, _ meaning: String, id: UUID? = nil) {
        let name = String(name.trimmingCharacters(in: .whitespacesAndNewlines).prefix(80)), meaning = String(meaning.trimmingCharacters(in: .whitespacesAndNewlines).prefix(400))
        guard !name.isEmpty, !meaning.isEmpty else { return }
        func plain(_ s: String) -> String { s.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: Locale(identifier: "tr_TR")).filter { $0.isLetter || $0.isNumber } }
        facts.removeAll { $0.id == id || plain($0.name) == plain(name) }
        facts.insert(Fact(name: name, meaning: meaning), at: 0)
        if facts.count > 200 { facts.removeLast(facts.count - 200) }
        tell()
        write()
    }

    /// A saved drawing by its name, or else the newest one.
    func drawing(_ title: String) -> (title: String, png: Data)? {
        let all = saved.filter { $0.picture != nil }
        let one = all.first { !title.isEmpty && $0.title.range(of: title, options: [.caseInsensitive, .diacriticInsensitive]) != nil } ?? all.first
        return one.flatMap { item in (try? Data(contentsOf: folder.appendingPathComponent(item.picture!))).map { (item.title, $0) } }
    }

    func forget(_ name: String) {
        facts.removeAll { $0.name.compare(name, options: [.caseInsensitive, .diacriticInsensitive]) == .orderedSame }
        tell()
        write()
    }

    /// Questions it already asked, with the answers, so that it need not ask again.
    private var answered: [String] {
        zip(turns, turns.dropFirst()).filter { $0.asked && $1.at.timeIntervalSince($0.at) < 180 }
            .suffix(15).map { "- You asked: \($0.otag.prefix(160)) They said: \($1.user.prefix(200))" }
    }

    /// Hands the knowledge to the models, which read it when they start.
    private func tell() {
        var text = ""
        if !facts.isEmpty { text += "\n\nWhat you know about this user. Act on it and never ask for it:\n" + facts.map { "- \($0.name): \($0.meaning)" }.joined(separator: "\n") }
        let old = answered
        if !old.isEmpty { text += "\n\nThings you asked before and what they said. Do not ask the same again:\n" + old.joined(separator: "\n") }
        Known.text = text
    }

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
        guard let data = try? JSONEncoder().encode(File(turns: turns, saved: saved, jobs: jobs, facts: facts)) else { return }
        do {
            try data.write(to: file, options: .atomic)
            try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
        } catch { print("memory could not be written: \(error.localizedDescription)") }
    }
}

/// The user's facts in the form the models read. Written on the main thread, read on any.
enum Known {
    private static let lock = NSLock()
    private static var now = ""
    static var text: String {
        get { lock.withLock { now } }
        set { lock.withLock { now = newValue } }
    }
}
