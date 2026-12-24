import Foundation

/// A `codex app-server` for one job. It has the MCP servers and skills of the user's Codex and the apps
/// connected in ChatGPT. Commands run in Codex's sandbox: they may read, write in Otag's own folder, and
/// have no internet. Whatever wants more, and every tool of a service, is asked here first.
final class CodexWorker: Worker {
    /// Everything but `onEvent` happens here. Finding Codex can take a second, and must not hold up the app.
    private let queue = DispatchQueue(label: "otag.codex.worker", qos: .userInitiated)
    private var server: Codex?
    private var thread: String?
    private var failure: String?
    private var pending: [String] = []
    /// Servers that are still starting. A job that begins without them would say that they are not there.
    private var starting: Set<String> = []
    private var hurry = false
    /// What Codex waits for. The card shows one thing at a time, so the next is told after the first is decided.
    private var questions: [(request: String, id: Any, method: String, event: Event)] = []
    private var changes: [String: Any] = [:]
    private var answer = ""

    private static let tools = """
    - Be quick and take the shortest path.
    - Use one of the user's skills when the job matches it or names it.
    - Commands run in a sandbox without internet access, where they need no approval. Ask to run one outside of it \
    only when the job cannot be done without: the user has to approve each of them. For the web use web search.
    - Never ask for an approval in words, and never stop because one is needed. Just call the tool that the job calls \
    for: Otag itself then shows the user what it would do, with a button for yes and no, and the call waits for it.
    """

    override init() throws {
        try super.init()
        queue.async { self.boot() }
    }

    override func say(_ text: String) { queue.async { self.pending.append(text); self.go() } }

    override func decide(_ request: String, _ yes: Bool, _ input: Any) {
        queue.async {
            guard let i = self.questions.firstIndex(where: { $0.request == request }) else { return }
            let question = self.questions.remove(at: i)
            // Only this once. Codex could also remember a yes, but that would be in the user's own settings.
            self.server?.answer(question.id, [question.method.hasPrefix("mcpServer") ? "action" : "decision": yes ? "accept" : "decline"])
            if let next = self.questions.first { self.tell(next.event) }
        }
    }

    override func stop() {
        onEvent = { _ in }
        queue.async { self.server?.stop() }
    }

    private func tell(_ event: Event) { DispatchQueue.main.async { self.onEvent(event) } }

    private func boot() {
        guard let tool = Provider.chatgpt.tool,
              let server = try? Codex(tool, on: queue, settings: ["web_search=\"live\"", "sandbox_workspace_write.exclude_slash_tmp=true", "sandbox_workspace_write.exclude_tmpdir_env_var=true", "apps._default.default_tools_approval_mode=\"prompt\""]) else { fail(Provider.chatgpt.missing); return }
        self.server = server
        server.onEvent = { [weak self] in self?.handle($0, $1) }
        server.onAsk = { [weak self] in self?.ask($0, $1, $2) }
        server.onGone = { [weak self] in self?.server = nil; self?.fail(nil) }
        server.call("account/read") { [weak self] in if Codex.isSignedOut($0) { self?.fail(Provider.chatgpt.signedOut) } }
        server.call("model/list") { [weak self, weak server] in
            CodexModels.keep($0)
            server?.call("config/read") { [weak self] in self?.open($0) }
        }
    }

    private func open(_ config: Codex.Object) {
        let choice = CodexModels.fit(Settings.shared.jobModel, Settings.shared.jobEffort)
        // Each server asks before each tool, also where the user once told Codex never to ask again.
        let servers = Codex.servers(config).mapValues { CodexWorker.asking($0) }.merging(Codex.servers(config).filter { Codex.drivesScreen($0.key) }.mapValues { _ in ["enabled": false] }) { $1 }
        let apps = ((config["config"] as? Codex.Object)?["apps"] as? Codex.Object ?? [:]).compactMapValues { $0 as? Codex.Object }.mapValues { CodexWorker.asking($0) }
        // Said to be trusted for this thread. Codex would otherwise write that into the user's settings by itself.
        let folder = CodexWorker.folder()
        server?.call("thread/start", [
            "model": choice.model, "modelProvider": "openai", "ephemeral": true, "cwd": folder, "approvalPolicy": "on-request", "approvalsReviewer": "user", "sandbox": "workspace-write",
            "baseInstructions": Worker.system(CodexWorker.tools),
            "config": ["model_reasoning_effort": choice.effort, "mcp_servers": servers, "apps": apps.merging(["_default": ["default_tools_approval_mode": "prompt"]]) { $1 },
                       "projects": [folder: ["trust_level": "trusted"]]],
        ]) { [weak self] in
            guard let self else { return }
            guard let id = ($0["thread"] as? Codex.Object)?["id"] as? String else { self.fail(Codex.problem($0["error"])); return }
            self.thread = id
            // The servers report right after this. A slow one is not waited for longer than Claude's are.
            self.queue.asyncAfter(deadline: .now() + 0.5) { [weak self] in self?.hurry = true; self?.go() }
            self.queue.asyncAfter(deadline: .now() + 11) { [weak self] in self?.starting = []; self?.go() }
        }
    }

    private static func asking(_ settings: Codex.Object) -> Codex.Object {
        ["default_tools_approval_mode": "prompt", "tools": (settings["tools"] as? Codex.Object ?? [:]).mapValues { _ in ["approval_mode": "prompt"] }]
    }

    /// Where a job may write without asking. The user's "always allow" rules for commands count in Codex
    /// itself, where they see each step. Here a job begins with words heard by a microphone, so the same
    /// commands ask: of two rules, Codex follows the stricter one, and it reads those in this folder too.
    private static func folder() -> String {
        let files = FileManager.default, home = files.homeDirectoryForCurrentUser
        let base = option("--store").map { URL(fileURLWithPath: $0) } ?? home.appendingPathComponent("Library/Application Support/Otag")
        let folder = base.appendingPathComponent("chatgpt"), rules = folder.appendingPathComponent(".codex/rules")
        let own = (ProcessInfo.processInfo.environment["CODEX_HOME"].map { URL(fileURLWithPath: $0) } ?? home.appendingPathComponent(".codex")).appendingPathComponent("rules")
        var text = "def asks(pattern, decision = \"allow\", **rule):\n    prefix_rule(pattern = pattern, decision = \"prompt\" if decision == \"allow\" else decision, **rule)\n\n"
        for file in (try? files.contentsOfDirectory(at: own, includingPropertiesForKeys: nil)) ?? [] where file.pathExtension == "rules" {
            text += ((try? String(contentsOf: file, encoding: .utf8)) ?? "").replacingOccurrences(of: #"\bprefix_rule\s*\("#, with: "asks(", options: .regularExpression) + "\n"
        }
        try? files.createDirectory(at: rules, withIntermediateDirectories: true)
        try? text.write(to: rules.appendingPathComponent("otag.rules"), atomically: true, encoding: .utf8)
        return folder.path
    }

    private func go() {
        if let failure, !pending.isEmpty { pending = []; tell(.result(failure, failed: true)); return }
        guard let thread, hurry, starting.isEmpty else { return }
        for text in pending {
            server?.call("turn/start", ["threadId": thread, "input": [["type": "text", "text": text]]]) { [weak self] in
                if let error = $0["error"] { self?.tell(.result(Codex.problem(error), failed: true)) }
            }
        }
        pending = []
    }

    /// Without words the process has just ended, and a running job is over.
    private func fail(_ error: String?) {
        let wasWaiting = !pending.isEmpty
        failure = error ?? failure ?? "codex exited"
        go()
        if !wasWaiting { tell(error.map { .result($0, failed: true) } ?? .gone) }
    }

    private func handle(_ method: String, _ params: Codex.Object) {
        let item = params["item"] as? Codex.Object ?? [:], id = item["id"] as? String ?? ""
        switch method {
        case "mcpServer/startupStatus/updated":
            guard let name = params["name"] as? String else { return }
            if params["status"] as? String == "starting" { starting.insert(name) } else { starting.remove(name); go() }
        case "item/started":
            switch item["type"] as? String {
            case "commandExecution": tell(.step("Bash"))
            case "webSearch": tell(.step("WebSearch"))
            case "fileChange": changes[id] = item["changes"]; tell(.step("Edit"))
            case "mcpToolCall":
                let app = (item["appContext"] as? Codex.Object)?["appName"] as? String
                tell(.step(CodexWorker.name(app ?? item["server"] as? String, item["tool"] as? String)))
            default: break
            }
        case "item/completed":
            if item["type"] as? String == "agentMessage" { answer = item["text"] as? String ?? answer }
            changes[id] = nil
        case "turn/completed":
            let turn = params["turn"] as? Codex.Object ?? [:], failed = turn["status"] as? String == "failed"
            tell(.result(failed ? Codex.problem(turn["error"]) : answer, failed: failed))
            answer = ""
        default: break
        }
    }

    /// As Claude names tools, which the approval card and the rule for what only reads go by.
    private static func name(_ service: String?, _ tool: String?) -> String {
        // The tools of an app come with its name: "gmail.send_email".
        "mcp__\(service ?? "MCP")__\(tool?.components(separatedBy: ".").last ?? "")"
    }

    private func ask(_ id: Any, _ method: String, _ params: Codex.Object) {
        let request = "\(id)", event: Event
        switch method {
        case "item/commandExecution/requestApproval":
            var input: Codex.Object = ["command": params["command"] as? String ?? ""]
            input["reason"] = params["reason"] as? String
            event = .ask(request, tool: "Bash", input: input, risky: true)
        case "item/fileChange/requestApproval":
            let files = (changes[params["itemId"] as? String ?? ""] as? [Codex.Object] ?? []).compactMap { $0["path"] as? String }
            var input: Codex.Object = ["files": files.joined(separator: "\n")]
            input["reason"] = params["reason"] as? String
            event = .ask(request, tool: "Edit", input: input, risky: true)
        case "mcpServer/elicitation/request":
            let about = params["_meta"] as? Codex.Object ?? [:]
            // A server may also ask for a form to be filled in. There is no card for that.
            guard about["codex_approval_kind"] as? String == "mcp_tool_call" else { server?.answer(id, ["action": "decline"]); return }
            let tool = CodexWorker.name(about["connector_name"] as? String ?? params["serverName"] as? String, about["tool_name"] as? String)
            let warns = (about["tool_annotations"] as? Codex.Object)?["destructiveHint"] as? Bool == true
            event = .ask(request, tool: tool, input: about["tool_params"] ?? [:], risky: warns)
        default:
            // Nothing else can be answered here, and Codex must not wait for it.
            server?.answer(id, ["decision": "denied", "permissions": [:], "answers": [:], "contentItems": [], "success": false])
            return
        }
        questions.append((request, id, method, event))
        if questions.count == 1 { tell(event) }
    }
}
