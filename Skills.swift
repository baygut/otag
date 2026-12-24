import Foundation

/// The skills in the user's Claude folder. They are linked, not copied, so a skill added or changed there
/// is there for the next job too. Only the skills come along: no settings, hooks or permissions.
enum Skills {
    private static let source = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".claude/skills")

    /// A plugin folder for `claude --plugin-dir` whose skills are a link to the real folder.
    static func plugin() -> URL? {
        let files = FileManager.default
        guard files.fileExists(atPath: source.path),
              let support = files.urls(for: .applicationSupportDirectory, in: .userDomainMask).first else { return nil }
        let folder = support.appendingPathComponent("Otag/skills")
        let link = folder.appendingPathComponent("skills")
        do {
            try files.createDirectory(at: folder.appendingPathComponent(".claude-plugin"), withIntermediateDirectories: true)
            try Data(#"{"name":"my","version":"1.0.0","description":"The user's own skills"}"#.utf8)
                .write(to: folder.appendingPathComponent(".claude-plugin/plugin.json"))
            if (try? files.destinationOfSymbolicLink(atPath: link.path)) != source.path {
                try? files.removeItem(at: link)
                try files.createSymbolicLink(at: link, withDestinationURL: source)
            }
            return folder
        } catch { print("skills are not linked: \(error.localizedDescription)"); return nil }
    }

    static func names() -> [String] {
        ((try? FileManager.default.contentsOfDirectory(atPath: source.path)) ?? []).filter {
            FileManager.default.fileExists(atPath: source.appendingPathComponent("\($0)/SKILL.md").path)
        }.sorted()
    }

    /// One line per skill, so the voice model knows what jobs can do.
    static func list() -> String {
        let names = (try? FileManager.default.contentsOfDirectory(atPath: source.path))?.sorted() ?? []
        return names.compactMap { name in
            guard let text = try? String(contentsOf: source.appendingPathComponent("\(name)/SKILL.md"), encoding: .utf8) else { return nil }
            let line = text.components(separatedBy: "\n").first { $0.hasPrefix("description:") }?.dropFirst(12) ?? ""
            return self.line(name, String(line))
        }.joined(separator: "\n")
    }

    private static func line(_ name: String, _ about: String) -> String {
        "\(name): \(about.trimmingCharacters(in: CharacterSet(charactersIn: " \"'>|")).prefix(110))"
    }

    /// With ChatGPT: the answer of Codex to `skills/list`, without the ones it brings itself, which are about Codex.
    static func fromCodex(_ answer: Codex.Object) -> [(name: String, about: String)] {
        var seen: Set<String> = []
        let skills = (answer["data"] as? [Codex.Object] ?? []).flatMap { $0["skills"] as? [Codex.Object] ?? [] }.compactMap { one -> (name: String, about: String)? in
            guard let name = one["name"] as? String, one["enabled"] as? Bool != false, one["scope"] as? String != "system", seen.insert(name).inserted else { return nil }
            return (name, one["description"] as? String ?? "")
        }
        DispatchQueue.main.async { ofCodex = skills.map(\.name) }
        return skills
    }

    /// Their names, for the window.
    private(set) static var ofCodex: [String] = []

    static func lines(_ skills: [(name: String, about: String)]) -> String { skills.map { line($0.name, $0.about) }.joined(separator: "\n") }

    static func contains(_ path: String) -> Bool {
        let file = URL(fileURLWithPath: path).resolvingSymlinksInPath().path
        return file.hasPrefix(source.resolvingSymlinksInPath().path + "/")
    }
}
