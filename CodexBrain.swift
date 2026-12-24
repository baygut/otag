import Foundation

/// The quick model on a ChatGPT subscription: one thread of a `codex app-server` that has nothing to work
/// with but text and pictures. No commands, files, connectors or skills, and as little of the user's own
/// Codex settings as Codex allows.
final class CodexBrain: Brain {
    override var provider: Provider { .chatgpt }

    /// Codex takes a reply apart into messages, and goes on by itself after one that is not marked as final.
    private static let extra = """


    Every line starts with a command word, also when you only answer or describe something: write done Paris. \
    and never Paris. alone. Every reply is one single final message: use the final channel only, never commentary, and stop when it \
    is written. You have no tools here; the commands above are plain text. The next message brings the new \
    screen. If an AGENTS.md text is shown to you, it is about programming and not for you.
    """

    private static let alone = [
        "web_search=\"disabled\"", "include_permissions_instructions=false", "include_apps_instructions=false", "include_collaboration_mode_instructions=false",
        "include_environment_context=false", "skills.include_instructions=false", "skills.bundled.enabled=false",
    ] + ["apps", "shell_tool", "unified_exec", "view_image", "skill_search", "sleep_tool", "workspace_dependencies", "shell_snapshot"].map { "features.\($0)=false" }

    /// Everything below happens here.
    private let queue = DispatchQueue(label: "otag.codex.brain", qos: .userInitiated)
    private var server: Codex?
    private var thread: String?
    private var turn: String?
    /// The reply is complete for us, though Codex may still be closing its turn.
    private var over = true
    /// Waits for the thread, or for the last turn to close.
    private var pending: [Codex.Object]?

    override func start() throws {
        queue.async {
            self.pending = nil
            self.boot()
        }
    }

    /// Waits for what has already arrived, so that nothing of an old reply comes after this.
    override func stop() { queue.sync { server?.stop() } }

    override func deliver(_ text: String, _ jpeg: Data?) {
        queue.async {
            self.pending = (jpeg.map { [["type": "image", "url": "data:image/jpeg;base64," + $0.base64EncodedString()]] } ?? []) + [["type": "text", "text": text]]
            // Also after a failure, as the user may have installed Codex or signed in meanwhile.
            if self.server == nil { self.boot() } else { self.go() }
        }
    }

    override func interrupt() { queue.async { self.interruptNow() } }

    private func interruptNow() {
        guard let thread, let turn else { return }
        server?.call("turn/interrupt", ["threadId": thread, "turnId": turn])
    }

    private func boot() {
        server?.stop()
        (server, thread, turn, over) = (nil, nil, nil, true)
        guard let tool = Provider.chatgpt.tool, let server = try? Codex(tool, on: queue, settings: CodexBrain.alone) else { fail(Provider.chatgpt.missing); return }
        self.server = server
        server.onEvent = { [weak self] in self?.handle($0, $1) }
        // It has nothing to ask for. An open question would only hold up the reply.
        server.onAsk = { [weak server] id, _, _ in server?.answer(id, ["decision": "decline", "action": "decline", "permissions": [:], "answers": [:]]) }
        server.onGone = { [weak self] in self?.fail("codex exited") }
        // Known only after a look on the network, so nothing waits for it.
        server.call("account/read") { [weak self] in if Codex.isSignedOut($0) { self?.fail(Provider.chatgpt.signedOut) } }
        server.call("model/list") { [weak self, weak server] in
            CodexModels.keep($0)
            server?.call("skills/list") { [weak self, weak server] in
                let skills = Skills.fromCodex($0)
                // The user's MCP servers would start with the thread. Each has to be named to be left out.
                server?.call("config/read") { [weak self, weak server] in
                    guard let self, let server else { return }
                    let own = Codex.servers($0).mapValues { _ in ["enabled": false] }
                    let choice = CodexModels.fit(self.model, self.effort)
                    server.call("thread/start", [
                        "model": choice.model, "modelProvider": "openai", "ephemeral": true, "environments": [], "cwd": FileManager.default.temporaryDirectory.path,
                        "approvalPolicy": "never", "sandbox": "read-only", "baseInstructions": Brain.instructions(skills: Skills.lines(skills)) + CodexBrain.extra,
                        "config": ["model_reasoning_effort": choice.effort, "model_reasoning_summary": "none", "mcp_servers": own],
                    ]) { [weak self] in
                        guard let id = ($0["thread"] as? Codex.Object)?["id"] as? String else { self?.fail(Codex.problem($0["error"])); return }
                        self?.thread = id
                        self?.go()
                    }
                }
            }
        }
    }

    private func go() {
        // A message sent into a turn that is still open would be added to it instead of answered.
        guard let thread, turn == nil, let input = pending else { return }
        pending = nil
        over = false
        turn = ""
        lastSign = Date()
        server?.call("turn/start", ["threadId": thread, "input": input]) { [weak self] in
            if let error = $0["error"] { self?.turn = nil; self?.finish(Codex.problem(error)) }
        }
    }

    private func fail(_ error: String) {
        let waits = pending != nil || !over
        server?.stop()
        (server, thread, turn, pending, over) = (nil, nil, nil, nil, true)
        partial = ""
        if waits { emit(.end(error: error)) }
    }

    private func finish(_ error: String? = nil) {
        guard !over else { return }
        over = true
        patience = 0
        if error == nil { endLine() } else { partial = "" }
        emit(.end(error: error))
    }

    private func mark(_ what: String) { timing += String(format: "\(timing == "reply" ? "" : ",") \(what) %.2fs", Screen.elapsed(sent) / 1000) }

    private func handle(_ method: String, _ params: Codex.Object) {
        lastSign = Date()
        let item = params["item"] as? Codex.Object ?? [:], kind = item["type"] as? String
        switch method {
        case "turn/started":
            turn = (params["turn"] as? Codex.Object)?["id"] as? String ?? turn
        case "item/started":
            if kind == "reasoning" { patience = 180 }
            if kind == "reasoning" || kind == "agentMessage" { mark(kind == "reasoning" ? "thinking" : "text") }
        case "item/agentMessage/delta":
            if !over { write(params["delta"] as? String ?? "") }
        case "item/completed":
            if kind == "reasoning" { patience = 0 }
            guard kind == "agentMessage", !over else { return }
            // Each message ends its own line, or the next one would be glued to it.
            endLine()
            let lines = (item["text"] as? String ?? "").components(separatedBy: "\n"), commands = lines.contains { Agent.isCommand($0) }
            if item["phase"] as? String != "commentary" {
                // Now and then it answers in plain words. Those are the answer.
                if !commands { emit(.line("done " + lines.map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }.joined(separator: "\\n"))) }
                finish()
            } else if commands {
                // Codex would now ask the model to go on without the new screen, and it would make up the rest.
                finish()
                interruptNow()
            }
        case "turn/completed":
            let ended = params["turn"] as? Codex.Object ?? [:]
            turn = nil
            finish(ended["status"] as? String == "failed" ? Codex.problem(ended["error"]) : nil)
            go()
        default: break
        }
    }
}
