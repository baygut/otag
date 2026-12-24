namespace Otag;

/// <summary>What was heard, and how sure the recognizer is: 0 is certain, below about -0.6 it is mostly made up.</summary>
public sealed record Heard(string Text, double Sure);

/// <summary>What the speech model is told before, and which of its texts are not to be believed.</summary>
public static class SpeechText
{
    /// <summary>
    /// Whisper copies the style of its prompt: Turkish sentences that keep English terms in English. Unclear sound
    /// can come out as a sentence from here, so never put close, delete or send in it.
    /// </summary>
    public static string Prompt(string language, IEnumerable<string> ownWords)
    {
        var text = language == "en"
            ? "Open Claude. Scroll down a bit, go up. Open it in a new tab. Open Teams, write a message to the team. Add a comment to the merge request, the pipeline failed, rebase the branch and push it. Test the speech to text module, check the deploy, GitHub, Chrome."
            : "Claude'u aç. Biraz aşağı in, yukarı çık. Yeni bir tab'da aç. Teams'i aç, ekibe mesaj yaz. Merge request'e comment ekle, pipeline fail olmuş, branch'i rebase edip push'la. Speech to text modülünü test et, deploy'u kontrol et. Mouse'uma bak, cursor'uma bak, imlecime bak. Şuna bir bak. GitHub, Chrome.";
        var words = string.Join(", ", ownWords.Select(w => w.Trim()).Where(w => w.Length > 0 && !w.StartsWith('#')).Take(60));
        return words.Length == 0 ? text : $"{text} {words}.";
    }

    /// <summary>Whisper invents these from silence; they come from its subtitle training data.</summary>
    private static readonly string[] Invented =
    [
        "altyazı m.k", "izlediğiniz için teşekkür", "abone ol", "altyazılar", "altyazı:", "thanks for watching", "thank you for watching", "please subscribe", "subtitles by",
        "bir sonraki videoda", "amara.org",
    ];

    /// <summary>The user speaks Turkish and English. A text with letters of neither was not said.</summary>
    private const string Letters = "abcçdefgğhıijklmnoöpqrsştuüvwxyzâîûABCÇDEFGĞHIİJKLMNOÖPQRSŞTUÜVWXYZÂÎÛ\u0307";

    /// <summary>Null when it is made up or empty.</summary>
    public static Heard? Clean(Heard heard, string prompt)
    {
        var text = heard.Text.Trim();
        // "[Müzik]", "(gülme)", "* music *": sounds, not words.
        if (text.Length == 0 || (text[0] is '[' or '(' or '*' && text[^1] is ']' or ')' or '*')) return null;
        var small = Turkish.Lower(text);
        if (Invented.Any(i => small.Contains(i, StringComparison.Ordinal))) return null;
        if (text.Any(c => char.IsLetter(c) && !Letters.Contains(c))) return null;
        if (!text.Any(char.IsLetterOrDigit)) return null;
        if (text.Length > 40 && prompt.StartsWith(text[..40], StringComparison.OrdinalIgnoreCase)) return null;
        if (IsLooping(small)) return null;
        return heard.Sure < -1 ? null : heard with { Text = text };
    }

    /// <summary>The same few words again and again are a well-known fault of the model.</summary>
    private static bool IsLooping(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length >= 12 && words.Distinct().Count() * 4 <= words.Length;
    }

    public const double Unsure = -0.6;
}
