import Foundation

/// Which of the user's connected services jobs can reach. Read from Claude or Codex each time, so there is
/// nothing to keep in step.
final class Services: ObservableObject {
    struct Item: Identifiable, Codable { let name: String; let ready: Bool; var id: String { name } }

    @Published private(set) var items = Services.kept
    @Published private(set) var loading = false
    private(set) var skills = Services.names

    func refresh() {
        let provider = Settings.shared.provider
        if shown != provider { (shown, items) = (provider, Services.kept) }
        skills = Services.names
        guard !loading else { return }
        loading = true
        DispatchQueue.global(qos: .userInitiated).async {
            let found = provider.services()
            DispatchQueue.main.async {
                self.loading = false
                guard Settings.shared.provider == provider else { self.refresh(); return }
                guard !found.isEmpty else { return }
                self.items = found.sorted { ($0.ready ? 0 : 1, $0.name.lowercased()) < ($1.ready ? 0 : 1, $1.name.lowercased()) }
                UserDefaults.standard.set(try? JSONEncoder().encode(self.items), forKey: Services.key)
            }
        }
    }

    private var shown = Settings.shared.provider
    private static var key: String { Settings.shared.provider == .claude ? "services" : "\(Settings.shared.provider.rawValue).services" }
    private static var kept: [Item] { UserDefaults.standard.data(forKey: key).flatMap { try? JSONDecoder().decode([Item].self, from: $0) } ?? [] }

    private static var names: [String] { Settings.shared.provider == .claude ? Skills.names() : Skills.ofCodex }

    // MARK: - Asking

    static func fromClaude() -> [Item] {
        guard let tool = Provider.claude.tool else { return [] }
        let process = Process(), pipe = Pipe()
        process.executableURL = URL(fileURLWithPath: tool)
        process.arguments = ["mcp", "list"]
        process.currentDirectoryURL = FileManager.default.temporaryDirectory
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        var found: [Item] = []
        if (try? process.run()) != nil {
            let text = String(data: pipe.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8) ?? ""
            for line in text.components(separatedBy: "\n") {
                // "claude.ai Gmail: https://... - ✔ Connected". Only the name and the state are kept.
                guard let colon = line.range(of: ": "), let dash = line.range(of: " - ", options: .backwards), !line.hasPrefix("plugin:") else { continue }
                found.append(Item(name: String(line[..<colon.lowerBound]).replacingOccurrences(of: "claude.ai ", with: ""),
                                  ready: line[dash.upperBound...].contains("Connected")))
            }
        }
        return found
    }

    /// The user's own MCP servers, and the apps connected in ChatGPT.
    static func fromCodex() -> [Item] {
        let queue = DispatchQueue(label: "otag.codex.services"), over = DispatchSemaphore(value: 0)
        guard let tool = Provider.chatgpt.tool, let codex = try? Codex(tool, on: queue) else { return [] }
        defer { codex.stop() }
        var found: [Item] = []
        queue.async {
            codex.onGone = { over.signal() }
            codex.call("app/installed", ["forceRefresh": true]) { answer in
                // Codex brings a few of its own, which are no services.
                for app in answer["apps"] as? [Codex.Object] ?? [] where (app["id"] as? String)?.hasPrefix("connector_openai_") == false {
                    if let name = app["runtimeName"] as? String { found.append(Item(name: name, ready: app["callable"] as? Bool ?? false)) }
                }
                codex.call("config/read") { answer in
                    let servers = Codex.servers(answer).filter { !Codex.drivesScreen($0.key) && $0.value["enabled"] as? Bool != false }.map(\.key)
                    // Asked one by one, so that the others are not started for this.
                    func ask(_ rest: ArraySlice<String>) {
                        guard let name = rest.first else { over.signal(); return }
                        codex.call("mcpServerStatus/list", ["serverName": name, "detail": "toolsAndAuthOnly"]) { answer in
                            let state = (answer["data"] as? [Codex.Object])?.first { $0["name"] as? String == name }
                            found.append(Item(name: name, ready: state != nil && state?["authStatus"] as? String != "notLoggedIn" && !(state?["toolsError"] is String)))
                            ask(rest.dropFirst())
                        }
                    }
                    ask(servers[...])
                }
            }
        }
        _ = over.wait(timeout: .now() + 40)
        return queue.sync { found }
    }
}
