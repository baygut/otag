import Foundation

/// Whether a sentence is a yes or a no to an approval on the screen. A yes must be a full one: a lone "evet"
/// is too easily overheard, or made up from silence. A no may be short.
enum Verdict {
    static func of(_ words: String) -> Bool? {
        let all = words.lowercased(with: Locale(identifier: "tr_TR")).replacingOccurrences(of: "'", with: "").replacingOccurrences(of: "’", with: "")
            .split { !$0.isLetter }.map(String.init)
        guard (1...6).contains(all.count) else { return nil }
        let no: Set = ["hayır", "gönderme", "yapma", "silme", "paylaşma", "birleştirme", "ödeme", "onaylama", "onaylamıyorum", "onaylamadım", "reddet", "reddettim", "reddediyorum", "reddedildi", "vazgeç", "vazgeçtim", "iptal", "istemiyorum", "olmaz",
                       "no", "dont", "decline", "declined", "reject", "rejected", "cancel"]
        let yes: Set = ["onayla", "onayladım", "onaylıyorum", "onaylandı", "onay", "onayımı", "onayı", "approve", "approved"]
        let go: Set = ["gönder", "gönderebilirsin", "göndersin", "yap", "yapabilirsin", "yapsın", "sil", "silebilirsin", "paylaş", "paylaşabilirsin", "birleştir", "öde", "send", "delete", "share", "merge", "ahead", "do"]
        let agree: Set = ["evet", "tamam", "olur", "tabii", "yes", "ok", "okay", "yeah", "go"]
        let filler: Set = ["bunu", "onu", "mesajı", "lütfen", "hadi", "ver", "verdim", "veriyorum", "et", "ettim", "ediyorum", "abi", "ya", "şimdi", "it", "that", "please", "the", "message", "i", "kalsın", "bi"]
        guard all.allSatisfy({ no.contains($0) || yes.contains($0) || go.contains($0) || agree.contains($0) || filler.contains($0) }) else { return nil }
        if all.contains(where: no.contains) { return false }
        if all.contains(where: yes.contains) || (all.contains(where: agree.contains) && all.contains(where: go.contains)) { return true }
        return nil
    }

    /// Nothing but agreement: "evet", "tamam olur". Not enough for a yes, but it does not speak against one.
    static func agrees(_ words: String) -> Bool {
        let all = words.lowercased(with: Locale(identifier: "tr_TR")).split { !$0.isLetter }.map(String.init)
        return !all.isEmpty && all.allSatisfy { ["evet", "tamam", "olur", "tabii", "yes", "ok", "okay", "yeah"].contains($0) }
    }

    /// Two recognizers heard the same sentence. One no is enough. A yes needs one full yes and nothing against it.
    static func of(_ words: String, other: String?, unsure: Bool) -> Bool? {
        let heard = [words] + (other.map { [$0] } ?? [])
        if heard.contains(where: { of($0) == false }) { return false }
        return !unsure && heard.contains { of($0) == true } && heard.allSatisfy { of($0) == true || agrees($0) } ? true : nil
    }
}
