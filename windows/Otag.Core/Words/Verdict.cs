namespace Otag;

/// <summary>
/// Whether a sentence is a yes or a no to an approval on the screen. A yes must be a full one: a lone "evet" is
/// too easily overheard, or made up from silence. A no may be short.
/// </summary>
public static class Verdict
{
    private static readonly HashSet<string> No = [
        "hayır", "gönderme", "yapma", "silme", "paylaşma", "birleştirme", "ödeme", "onaylama", "onaylamıyorum", "onaylamadım", "reddet",
        "reddettim", "reddediyorum", "reddedildi", "vazgeç", "vazgeçtim", "iptal", "istemiyorum", "olmaz", "no", "dont", "decline",
        "declined", "reject", "rejected", "cancel"];
    private static readonly HashSet<string> Yes = ["onayla", "onayladım", "onaylıyorum", "onaylandı", "onay", "onayımı", "onayı", "approve", "approved"];
    private static readonly HashSet<string> Go = [
        "gönder", "gönderebilirsin", "göndersin", "yap", "yapabilirsin", "yapsın", "sil", "silebilirsin", "paylaş", "paylaşabilirsin",
        "birleştir", "öde", "send", "delete", "share", "merge", "ahead", "do"];
    private static readonly HashSet<string> Agree = ["evet", "tamam", "olur", "tabii", "yes", "ok", "okay", "yeah", "go"];
    private static readonly HashSet<string> Filler = [
        "bunu", "onu", "mesajı", "lütfen", "hadi", "ver", "verdim", "veriyorum", "et", "ettim", "ediyorum", "abi", "ya", "şimdi", "it",
        "that", "please", "the", "message", "i", "kalsın", "bi"];
    private static readonly HashSet<string> OnlyAgree = ["evet", "tamam", "olur", "tabii", "yes", "ok", "okay", "yeah"];

    public static bool? Of(string words)
    {
        words = words.Replace("'", "").Replace("\u2019", "");
        // "I approve" has another small letter in English than in Turkish.
        return Judge(Turkish.Words(words)) ?? Judge(Turkish.Split(words.ToLowerInvariant()));
    }

    private static bool? Judge(string[] all)
    {
        if (all.Length is < 1 or > 6) return null;
        if (!all.All(w => No.Contains(w) || Yes.Contains(w) || Go.Contains(w) || Agree.Contains(w) || Filler.Contains(w))) return null;
        if (all.Any(No.Contains)) return false;
        return all.Any(Yes.Contains) || (all.Any(Agree.Contains) && all.Any(Go.Contains)) ? true : null;
    }

    /// <summary>Nothing but agreement: "evet", "tamam olur". Not enough for a yes, but it does not speak against one.</summary>
    public static bool Agrees(string words)
    {
        var all = Turkish.Words(words);
        return all.Length > 0 && all.All(OnlyAgree.Contains);
    }

    /// <summary>With a second version of the same sentence, one no is enough. A yes needs a full yes and nothing against it.</summary>
    public static bool? Of(string words, string? other, bool unsure)
    {
        string[] heard = other is null ? [words] : [words, other];
        if (heard.Any(w => Of(w) == false)) return false;
        return !unsure && heard.Any(w => Of(w) == true) && heard.All(w => Of(w) == true || Agrees(w)) ? true : null;
    }
}
