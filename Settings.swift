import SwiftUI

/// What the user can choose. Kept in the app's own defaults; everything takes effect at once.
final class Settings: ObservableObject {
    static let shared = Settings()

    static let sizes: ClosedRange<Double> = 40...100

    /// "tr" or "en": what Otag hears, answers in and shows.
    @Published var language: String { didSet { keep("language", language, oldValue, onLanguage) } }
    @Published var orb: Double { didSet { keep("orb.size", orb, oldValue) {} } }
    /// Whose subscription is used. Each keeps its own choice of models.
    @Published var provider: Provider {
        didSet {
            guard provider != oldValue else { return }
            isLoading = true
            load()
            isLoading = false
            trouble = nil
            keep("provider", provider.rawValue, oldValue.rawValue) { onModel(); onJobModel() }
        }
    }
    /// The model that listens and acts on the screen, and how much it thinks first.
    @Published var model = "" { didSet { keep(key("model"), model, oldValue, onModel); if let level = fit(effort, model) { effort = level } } }
    @Published var effort = "" { didSet { keep(key("effort"), effort, oldValue, onModel) } }
    /// The same for background jobs.
    @Published var jobModel = "" { didSet { keep(key("jobs.model"), jobModel, oldValue, onJobModel); if let level = fit(jobEffort, jobModel) { jobEffort = level } } }
    @Published var jobEffort = "" { didSet { keep(key("jobs.effort"), jobEffort, oldValue, onJobModel) } }
    /// What keeps the provider from working, in words for the user.
    @Published var trouble: String?
    @Published var listensAtStart: Bool { didSet { keep("listens", listensAtStart, oldValue) {} } }

    var onLanguage: () -> Void = {}
    var onModel: () -> Void = {}
    var onJobModel: () -> Void = {}

    private var isLoading = false

    /// Claude's names came first and stay as they are.
    private func key(_ name: String) -> String { provider == .claude ? name : "\(provider.rawValue).\(name)" }

    // An option on the command line wins, for tests, and is not kept.
    private static func read(_ key: String, _ name: String) -> String? { option(name) ?? UserDefaults.standard.string(forKey: key) }

    /// The models of the current provider. One that it does not offer counts as not chosen.
    private func load() {
        let models = provider.models
        func model(_ name: String, _ option: String) -> String {
            Settings.read(key(name), option).flatMap { one in models.isEmpty || models.contains { $0.id == one } ? one : nil } ?? provider.standardModel
        }
        func effort(_ name: String, _ option: String, _ model: String) -> String {
            Settings.read(key(name), option).flatMap { one in models.first { $0.id == model }?.efforts.contains(one) ?? true ? one : nil } ?? "low"
        }
        self.model = model("model", "--model")
        self.effort = effort("effort", "--effort", self.model)
        jobModel = model("jobs.model", "--job-model")
        jobEffort = effort("jobs.effort", "--job-effort", jobModel)
    }

    /// Another level when the model does not have this one.
    private func fit(_ effort: String, _ model: String) -> String? {
        guard let levels = provider.models.first(where: { $0.id == model })?.efforts, !levels.isEmpty, !levels.contains(effort) else { return nil }
        return levels.contains("low") ? "low" : levels[0]
    }

    /// The models of ChatGPT are known only once Codex has told them.
    func modelsChanged() {
        isLoading = true
        load()
        isLoading = false
    }

    private init() {
        let read = Settings.read
        let system = Locale.preferredLanguages.first?.hasPrefix("tr") == true ? "tr" : "en"
        language = read("language", "--language") == "tr" ? "tr" : read("language", "--language") == "en" ? "en" : system
        let size = read("orb.size", "--orb").flatMap(Double.init) ?? 60
        orb = min(Settings.sizes.upperBound, max(Settings.sizes.lowerBound, size))
        provider = read("provider", "--provider").flatMap(Provider.init) ?? .standard
        listensAtStart = UserDefaults.standard.object(forKey: "listens") as? Bool ?? true
        isLoading = true
        load()
        isLoading = false
    }

    private func keep<T: Equatable>(_ key: String, _ value: T, _ old: T, _ then: () -> Void) {
        guard value != old, !isLoading else { return }
        if option("--store") == nil { UserDefaults.standard.set(value, forKey: key) } // Tests keep nothing.
        then()
    }

    static var isTurkish: Bool { shared.language == "tr" }
    /// For dates and times, with a 24-hour clock in both languages.
    static var locale: Locale { Locale(identifier: isTurkish ? "tr_TR" : "en_GB") }
    static var speech: String { isTurkish ? "tr-TR" : "en-US" }
    /// For the models. The user may still speak another language, and is then answered in it.
    static var prompt: String {
        "The user's default language is \(isTurkish ? "Turkish" : "English"). Write to them in it, unless they speak or ask for another."
    }
}

/// A text of the interface in the language the user chose.
func L(_ turkish: String, _ english: String) -> String { Settings.isTurkish ? turkish : english }

/// "1 job", "2 jobs". Turkish needs no plural after a number.
func some(_ n: Int, _ thing: String) -> String { "\(n) \(thing)\(n == 1 ? "" : "s")" }
