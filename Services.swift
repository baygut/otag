import Foundation

/// Which of the user's connected services jobs can reach. Read from Claude each time, so there is nothing
/// to keep in step.
final class Services: ObservableObject {
    struct Item: Identifiable, Codable { let name: String; let ready: Bool; var id: String { name } }

    @Published private(set) var items: [Item] = (UserDefaults.standard.data(forKey: "services")).flatMap { try? JSONDecoder().decode([Item].self, from: $0) } ?? []
    @Published private(set) var loading = false
    private(set) var skills = Skills.names()

    func refresh() {
        guard !loading else { return }
        loading = true
        skills = Skills.names()
        DispatchQueue.global(qos: .userInitiated).async {
            let process = Process(), pipe = Pipe()
            process.executableURL = URL(fileURLWithPath: ProcessInfo.processInfo.environment["OTAG_CLAUDE"]
                ?? FileManager.default.homeDirectoryForCurrentUser.path + "/.local/bin/claude")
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
            DispatchQueue.main.async {
                self.loading = false
                guard !found.isEmpty else { return }
                self.items = found.sorted { ($0.ready ? 0 : 1, $0.name.lowercased()) < ($1.ready ? 0 : 1, $1.name.lowercased()) }
                UserDefaults.standard.set(try? JSONEncoder().encode(self.items), forKey: "services")
            }
        }
    }
}
