import Foundation

/// One `codex app-server` that stays open: the official Codex CLI, driven by JSON messages, one per line. It
/// uses the user's own "Sign in with ChatGPT"; Otag never sees that sign-in.
final class Codex {
    typealias Object = [String: Any]

    /// Something happened: the method and its details.
    var onEvent: (String, Object) -> Void = { _, _ in }
    /// Codex waits for an answer to this, given with `answer`.
    var onAsk: (Any, String, Object) -> Void = { _, _, _ in }
    var onGone: () -> Void = {}

    private let process = Process()
    private let input = Pipe()
    /// Everything arrives here, in order. All calls are made from here too, `stop` included.
    private let queue: DispatchQueue
    private var buffer = Data()
    private var waiting: [Int: (Object) -> Void] = [:]
    private var count = 0

    /// Parts of Codex that a voice assistant has no use for, or that would drive the screen next to it. Set
    /// as values and not with --disable, which stops at a name that this version does not know.
    private static let off = ["hooks", "plugins", "computer_use", "browser_use", "browser_use_external", "in_app_browser", "image_generation",
                              "goals", "worktrees", "tool_suggest", "memories", "multi_agent", "multi_agent_v2"].map { "features.\($0)=false" }
        + ["agents.enabled=false", "tools.experimental_request_user_input.enabled=false", "notify=[]", "developer_instructions=\"\"", "project_doc_max_bytes=0"]

    init(_ tool: String, on queue: DispatchQueue, settings: [String] = []) throws {
        self.queue = queue
        process.executableURL = URL(fileURLWithPath: tool)
        process.arguments = ["app-server"] + (Codex.off + settings).flatMap { ["-c", $0] }
        // The user's MCP servers are often started with npx or uvx, which only their own PATH finds.
        if let path = Shell.path { process.environment = ProcessInfo.processInfo.environment.merging(["PATH": path]) { $1 } }
        process.currentDirectoryURL = FileManager.default.temporaryDirectory
        let output = Pipe()
        process.standardInput = input
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        output.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            if data.isEmpty { handle.readabilityHandler = nil }
            queue.async { if data.isEmpty { self?.onGone() } else { self?.receive(data) } }
        }
        try process.run()
        call("initialize", ["clientInfo": ["name": "otag", "title": "Otag", "version": "1.0"], "capabilities": ["experimentalApi": true]])
        write(["method": "initialized"])
    }

    func stop() {
        (onEvent, onAsk, onGone) = ({ _, _ in }, { _, _, _ in }, {})
        process.terminate()
    }

    /// The result, or an object with "error" in it.
    func call(_ method: String, _ params: Object = [:], _ then: @escaping (Object) -> Void = { _ in }) {
        count += 1
        waiting[count] = then
        write(["id": count, "method": method, "params": params])
    }

    func answer(_ id: Any, _ result: Object) { write(["id": id, "result": result]) }

    private func write(_ object: Object) {
        guard var data = try? JSONSerialization.data(withJSONObject: object) else { return }
        data.append(0x0A)
        try? input.fileHandleForWriting.write(contentsOf: data)
    }

    private func receive(_ data: Data) {
        buffer.append(data)
        while let newline = buffer.firstIndex(of: 0x0A) {
            let line = buffer.subdata(in: buffer.startIndex..<newline)
            buffer.removeSubrange(buffer.startIndex...newline)
            guard let object = try? JSONSerialization.jsonObject(with: line) as? Object else { continue }
            let params = object["params"] as? Object ?? [:]
            if let method = object["method"] as? String {
                if let id = object["id"] { onAsk(id, method, params) } else { onEvent(method, params) }
            } else if let id = object["id"] as? Int, let then = waiting.removeValue(forKey: id) {
                then(object["result"] as? Object ?? ["error": object["error"] ?? "unknown"])
            }
        }
    }

    /// What a failed turn or call says, with a word in front that tells a lost connection from the rest.
    static func problem(_ error: Any?) -> String {
        guard let error = error as? Object else { return "request failed" }
        let text = error["message"] as? String ?? "request failed", kind = "\(error["codexErrorInfo"] ?? "")"
        if kind.contains("unauthorized") { return "unauthorized: \(text)" }
        if ["Connection", "Disconnected", "TooManyFailed", "Overloaded"].contains(where: kind.contains) { return "unable to connect: \(text)" }
        return text
    }

    /// The MCP servers in the user's Codex settings, from the answer to `config/read`.
    static func servers(_ answer: Object) -> [String: Object] {
        ((answer["config"] as? Object)?["mcp_servers"] as? Object ?? [:]).compactMapValues { $0 as? Object }
    }

    /// The ChatGPT app puts these into the settings. They would move the mouse of the user, who goes on working.
    static func drivesScreen(_ server: String) -> Bool { ["node_repl", "computer-use"].contains(server) }

    /// Whether `account/read` found nobody signed in.
    static func isSignedOut(_ account: Object) -> Bool {
        account["error"] == nil && account["requiresOpenaiAuth"] as? Bool == true && !(account["account"] is Object)
    }
}

/// The models of the user's ChatGPT plan, as Codex lists them. The last list is kept, so that the settings
/// have something to show before Codex has answered.
enum CodexModels {
    private static let key = "chatgpt.models"
    private static let lock = NSLock()
    private static var now: [Provider.Model] = UserDefaults.standard.data(forKey: key).flatMap { try? JSONDecoder().decode([Provider.Model].self, from: $0) } ?? []

    static var known: [Provider.Model] { lock.withLock { now } }

    static func keep(_ answer: Codex.Object) {
        // Codex's own default first.
        let all = (answer["data"] as? [Codex.Object] ?? []).filter { $0["hidden"] as? Bool != true }
            .sorted { $0["isDefault"] as? Bool == true && $1["isDefault"] as? Bool != true }
        let models = all.compactMap { one -> Provider.Model? in
            guard let id = one["model"] as? String else { return nil }
            let efforts = (one["supportedReasoningEfforts"] as? [Codex.Object] ?? []).compactMap { $0["reasoningEffort"] as? String }
            return Provider.Model(id: id, name: one["displayName"] as? String ?? id, about: one["description"] as? String ?? "", efforts: efforts)
        }
        guard !models.isEmpty, models != known else { return }
        lock.withLock { now = models }
        if option("--store") == nil { UserDefaults.standard.set(try? JSONEncoder().encode(models), forKey: key) }
        DispatchQueue.main.async { Settings.shared.modelsChanged() }
    }

    /// The choice as this plan can run it. A model that is gone, or a level that it does not have, would only
    /// give an error.
    static func fit(_ model: String, _ effort: String) -> (model: String, effort: String) {
        guard let found = known.first(where: { $0.id == model }) ?? known.first else { return (model, effort) }
        return (found.id, found.efforts.contains(effort) || found.efforts.isEmpty ? effort : found.efforts[0])
    }
}
