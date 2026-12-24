import Foundation

/// Whose subscription does the thinking. Everything that differs between the two is reached through here,
/// so the rest of the app never asks which one it is.
enum Provider: String, CaseIterable {
    case claude, chatgpt

    /// A model as it is shown and chosen.
    struct Model: Codable, Equatable { let id: String; let name: String; let about: String; let efforts: [String] }

    // MARK: - The command line tool

    /// Looks again on each call, so a tool installed meanwhile is found.
    var tool: String? {
        let files = FileManager.default, home = files.homeDirectoryForCurrentUser.path
        func first(_ paths: [String]) -> String? { paths.first { files.isExecutableFile(atPath: $0) } }
        // For tests: another program in its place, or none.
        if let other = ProcessInfo.processInfo.environment[self == .claude ? "OTAG_CLAUDE" : "OTAG_CODEX"] { return first([other]) }
        switch self {
        case .claude:
            return first(["\(home)/.local/bin/claude", "/opt/homebrew/bin/claude", "/usr/local/bin/claude"]) ?? Shell.find("claude")
        case .chatgpt:
            return (first(["\(home)/.local/bin/codex", "/opt/homebrew/bin/codex", "/usr/local/bin/codex"]) ?? Shell.find("codex")).map(Provider.native)
                // The ChatGPT app brings its own.
                ?? first(["/Applications/ChatGPT.app/Contents/Resources/codex-cli/bin/codex"])
        }
    }

    /// The npm package is a small Node script around the real program. An app opened from Finder may not find
    /// Node, so start the program itself.
    private static func native(_ path: String) -> String {
        let script = URL(fileURLWithPath: path).resolvingSymlinksInPath()
        guard script.pathExtension == "js" else { return path }
        let package = script.deletingLastPathComponent().deletingLastPathComponent()
        let program = "codex-darwin-arm64/vendor/aarch64-apple-darwin/bin/codex"
        return [package.appendingPathComponent("node_modules/@openai/\(program)").path, package.deletingLastPathComponent().appendingPathComponent(program).path]
            .first { FileManager.default.isExecutableFile(atPath: $0) } ?? path
    }

    /// Claude when it is there, otherwise ChatGPT when that is.
    static var standard: Provider { Provider.claude.tool == nil && Provider.chatgpt.tool != nil ? .chatgpt : .claude }

    // MARK: - What it does

    func brain() -> Brain {
        let settings = Settings.shared
        switch self {
        case .claude: return ClaudeBrain(model: settings.model, effort: settings.effort)
        case .chatgpt: return CodexBrain(model: settings.model, effort: settings.effort)
        }
    }

    func worker() throws -> Worker {
        switch self {
        case .claude: return try ClaudeWorker()
        case .chatgpt: return try CodexWorker()
        }
    }

    /// The connected services, asked from the tool itself. Takes seconds; not for the main thread.
    func services() -> [Services.Item] {
        switch self {
        case .claude: return Services.fromClaude()
        case .chatgpt: return Services.fromCodex()
        }
    }

    // MARK: - Models

    var models: [Model] {
        switch self {
        case .claude:
            return ["haiku", "sonnet", "opus", "fable"].map { Model(id: $0, name: $0.capitalized, about: "", efforts: ["low", "medium", "high"]) }
        case .chatgpt: return CodexModels.known
        }
    }

    /// What is used until the user chooses. ChatGPT names its own default first in the list.
    var standardModel: String { self == .claude ? "sonnet" : models.first?.id ?? "" }

    /// A line about a model. ChatGPT's come from Codex, in English only.
    func about(model id: String) -> String {
        switch id {
        case "haiku": return L("En hızlısı. Kısa komutlar için iyi, çok adımlı işlerde daha çok yanılır.", "The fastest. Good for short commands, errs more on work with many steps.")
        case "sonnet": return L("Hız ve doğruluk dengeli. Önerilen.", "Balances speed and accuracy. Recommended.")
        case "opus": return L("Daha dikkatli. Claude kullanım hakkını Sonnet'ten hızlı tüketir.", "More careful. Uses up your Claude limits faster than Sonnet.")
        case "fable": return L("En yeteneklisi, ama en geç başlayan ve kullanım hakkını en hızlı tüketen.", "The most capable, but the slowest to start and the fastest to use up your limits.")
        default: return models.first { $0.id == id }?.about ?? L("Codex'e soruluyor.", "Asking Codex.")
        }
    }

    // MARK: - Words

    var name: String { self == .claude ? "Claude" : "ChatGPT" }
    /// "to Claude". Turkish endings follow the sound of the name.
    var to: String { self == .claude ? L("Claude'a", "Claude") : L("ChatGPT'ye", "ChatGPT") }

    var at: String { self == .claude ? L("Claude'da", "Claude") : L("ChatGPT'de", "ChatGPT") }

    var missing: String {
        switch self {
        case .claude: return L("Claude Code bulunamadı. code.claude.com adresinden kur ve giriş yap, ya da Ayarlar'da ChatGPT'yi seç.",
                               "Claude Code was not found. Install it from code.claude.com and sign in, or choose ChatGPT in Settings.")
        case .chatgpt: return L("Codex bulunamadı. ChatGPT aboneliğin onunla çalışır: learn.chatgpt.com/docs/codex/cli adresinden kur ve giriş yap, ya da Ayarlar'da Claude'u seç.",
                                "Codex was not found. Your ChatGPT subscription works through it: install it from learn.chatgpt.com/docs/codex/cli and sign in, or choose Claude in Settings.")
        }
    }

    var signedOut: String {
        switch self {
        case .claude: return L("Claude'a giriş yapılmamış. Terminal'de claude yaz ve giriş yap.", "You are not signed in to Claude. Run claude in Terminal and sign in.")
        case .chatgpt: return L("ChatGPT'ye giriş yapılmamış. Terminal'de codex login yaz ve ChatGPT hesabınla giriş yap.",
                                "You are not signed in to ChatGPT. Run codex login in Terminal and sign in with your ChatGPT account.")
        }
    }

    /// An error of the tool in words that say what to do. Others are passed on as they are.
    func explain(_ error: String) -> String {
        let e = error.lowercased()
        return ["not logged in", "/login", "unauthorized", "401"].contains { e.contains($0) } ? signedOut : error
    }

    /// Under the choice in the settings: what it needs, and what it cannot do.
    var about: String {
        switch self {
        case .claude: return L("Claude Code girişinle çalışır. Claude'a bağladığın servisler ve skill'ler arka plandaki görevlerde de çalışır.",
                               "Runs on your Claude Code sign-in. The services and skills of your Claude also work in background jobs.")
        case .chatgpt: return L("Codex girişinle çalışır, kullanım hakkı ChatGPT planından düşer. Claude'daki bağlantıların burada yoktur; görevler Codex'teki MCP sunucularını ve skill'leri, bir de ChatGPT'ye bağladığın uygulamaları kullanır. İnternete çıkan her komut için onayın istenir.",
                                "Runs on your Codex sign-in and counts toward your ChatGPT plan. Your Claude connectors are not there: jobs use the MCP servers and skills of Codex and the apps connected in ChatGPT. Every command that needs the internet asks you first.")
        }
    }

    var servicesNote: String {
        switch self {
        case .claude: return L("Claude hesabına bağladığın her servis burada da görünür. Eşitlemen gereken bir şey yok.", "Every service you connect to your Claude account shows up here too. There is nothing to sync.")
        case .chatgpt: return L("Codex'te kurduğun MCP sunucuları ve ChatGPT hesabına bağladığın uygulamalar. Claude'daki bağlantılar ve Codex eklentileri burada çalışmaz.",
                                "The MCP servers set up in Codex and the apps connected to your ChatGPT account. Claude connectors and Codex plugins do not work here.")
        }
    }

    var servicesPage: URL { URL(string: self == .claude ? "https://claude.ai/settings/connectors" : "https://chatgpt.com")! }

    func skillsNote(_ n: Int) -> String {
        switch self {
        case .claude: return L("Claude klasöründeki \(n) skill. Birini adıyla söylemen yeterli.", "\(some(n, "skill")) from your Claude folder. Just say one by name.")
        case .chatgpt: return L("Codex'in gördüğü \(n) skill. Birini adıyla söylemen yeterli.", "\(some(n, "skill")) that Codex can see. Just say one by name.")
        }
    }
}

/// What the user's own shell knows. An app opened from Finder gets a bare PATH, without the folders of
/// Homebrew or of a Node version manager.
enum Shell {
    /// PATH as the user's Terminal has it. Read once, and only when it is needed.
    static let path: String? = {
        let process = Process(), pipe = Pipe()
        process.executableURL = URL(fileURLWithPath: ProcessInfo.processInfo.environment["SHELL"] ?? "/bin/zsh")
        process.arguments = ["-lic", "echo; echo otag-path:$PATH"]
        process.standardInput = FileHandle.nullDevice
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        guard (try? process.run()) != nil else { return nil }
        // A start-up file that waits for something must not hold up the app.
        DispatchQueue.global().asyncAfter(deadline: .now() + 6) { if process.isRunning { process.terminate() } }
        let text = String(data: pipe.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8) ?? ""
        return text.components(separatedBy: "\n").last { $0.hasPrefix("otag-path:") }.map { String($0.dropFirst(10)) }
    }()

    static func find(_ name: String) -> String? {
        let places = (path ?? ProcessInfo.processInfo.environment["PATH"] ?? "").split(separator: ":")
        return places.map { "\($0)/\(name)" }.first { FileManager.default.isExecutableFile(atPath: $0) }
    }
}
