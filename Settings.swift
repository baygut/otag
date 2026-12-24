import SwiftUI

/// What the user can choose. Kept in the app's own defaults; everything takes effect at once.
final class Settings: ObservableObject {
    static let shared = Settings()

    enum Model: String, CaseIterable { case haiku, sonnet, opus, fable }
    enum Effort: String, CaseIterable { case low, medium, high }
    static let sizes: ClosedRange<Double> = 40...100

    /// "tr" or "en": what Otag hears, answers in and shows.
    @Published var language: String { didSet { keep("language", language, oldValue, onLanguage) } }
    @Published var orb: Double { didSet { keep("orb.size", orb, oldValue) {} } }
    /// The model that listens and acts on the screen, and how much it thinks first.
    @Published var model: Model { didSet { keep("model", model.rawValue, oldValue.rawValue, onModel) } }
    @Published var effort: Effort { didSet { keep("effort", effort.rawValue, oldValue.rawValue, onModel) } }
    /// The same for background jobs.
    @Published var jobModel: Model { didSet { keep("jobs.model", jobModel.rawValue, oldValue.rawValue, onJobModel) } }
    @Published var jobEffort: Effort { didSet { keep("jobs.effort", jobEffort.rawValue, oldValue.rawValue, onJobModel) } }
    @Published var listensAtStart: Bool { didSet { keep("listens", listensAtStart, oldValue) {} } }

    var onLanguage: () -> Void = {}
    var onModel: () -> Void = {}
    var onJobModel: () -> Void = {}

    private init() {
        // An option on the command line wins, for tests, and is not kept.
        func read(_ key: String, _ name: String) -> String? { option(name) ?? UserDefaults.standard.string(forKey: key) }
        let system = Locale.preferredLanguages.first?.hasPrefix("tr") == true ? "tr" : "en"
        language = read("language", "--language") == "tr" ? "tr" : read("language", "--language") == "en" ? "en" : system
        let size = read("orb.size", "--orb").flatMap(Double.init) ?? 60
        orb = min(Settings.sizes.upperBound, max(Settings.sizes.lowerBound, size))
        model = read("model", "--model").flatMap(Model.init) ?? .sonnet
        effort = read("effort", "--effort").flatMap(Effort.init) ?? .low
        jobModel = read("jobs.model", "--job-model").flatMap(Model.init) ?? .sonnet
        jobEffort = read("jobs.effort", "--job-effort").flatMap(Effort.init) ?? .low
        listensAtStart = UserDefaults.standard.object(forKey: "listens") as? Bool ?? true
    }

    private func keep<T: Equatable>(_ key: String, _ value: T, _ old: T, _ then: () -> Void) {
        guard value != old else { return }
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
