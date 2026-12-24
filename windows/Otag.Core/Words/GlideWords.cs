namespace Otag;

/// <summary>What is said to scrolling that flows. See <see cref="GlideMotion"/> for how it moves.</summary>
public static class GlideWords
{
    public enum Word { Stop, Faster, Slower, Up, Down }
    public readonly record struct Request(bool Up, double Speed = Normal);
    public const double Slow = 120, Normal = 280, Fast = 700;

    private static readonly HashSet<string>
        DownWords = ["aşaği", "aşağiya", "down"], UpWords = ["yukari", "yukariya", "up"],
        Verbs = ["kaydir", "kaydirsana", "kaydirir", "kay", "in", "çik", "scroll", "scrolling"],
        SlowWords = ["yavaş", "yavaşça", "slowly"], FastWords = ["hizli", "hizlica", "fast", "quickly"],
        Filler = ["sayfayi", "sayfa", "doğru", "misin", "lütfen", "şimdi", "sürekli", "tekrar", "keep", "the", "page", "please", "devam", "et"],
        StopWords = ["dur", "durdur", "dursana", "durabilirsin", "tamam", "tamamdir", "yeter", "stop", "ok", "okay", "enough"],
        FasterWords = ["hizli", "hizlan", "hizlandir", "faster", "fast"], SlowerWords = ["yavaş", "yavaşla", "yavaşlat", "slower", "slow"],
        TooMuch = ["çok", "fazla", "too"], Tails = ["kaydir", "çik", "in", "git"],
        RestWords = ["kaydir", "çik", "in", "git", "doğru", "lütfen", "artik", "ya"];

    private static string[] Tokens(string words) => [.. Turkish.Words(words).Select(w => w.Replace('ı', 'i'))];

    /// <summary>
    /// "aşağı kaydır", "sayfayı yavaşça yukarı kaydır", "scroll down". Anything more, such as an amount or a part
    /// of the window, is for the model.
    /// </summary>
    public static Request? RequestIn(string words)
    {
        var all = Tokens(words);
        bool down = all.Any(DownWords.Contains), up = all.Any(UpWords.Contains);
        if (all.Length is < 2 or > 7 || !all.Any(Verbs.Contains) || down == up) return null;
        if (!all.All(w => DownWords.Contains(w) || UpWords.Contains(w) || Verbs.Contains(w) || SlowWords.Contains(w) || FastWords.Contains(w) || Filler.Contains(w))) return null;
        return new Request(up, all.Any(SlowWords.Contains) ? Slow : all.Any(FastWords.Contains) ? Fast : Normal);
    }

    /// <summary>What the last words mean while it flows.</summary>
    public static Word? EndingIn(string words)
    {
        var all = Tokens(words);
        if (all.Length == 0) return null;
        string last = all[^1], before = all.Length > 1 ? all[^2] : "";
        var tooMuch = TooMuch.Contains(before);
        if (StopWords.Contains(last)) return Word.Stop;
        if (FasterWords.Contains(last)) return tooMuch ? Word.Slower : Word.Faster;
        if (SlowerWords.Contains(last) || (last == "down" && before == "slow")) return tooMuch ? Word.Faster : Word.Slower;
        var direction = Tails.Contains(last) ? before : last;
        return direction is "yukari" or "up" ? Word.Up : direction is "aşaği" or "down" ? Word.Down : null;
    }

    /// <summary>The tail of a command that was already carried out: "kaydır" after "yukarı".</summary>
    public static bool IsRest(string words) => Tokens(words).All(RestWords.Contains);
}
