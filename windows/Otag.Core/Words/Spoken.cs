namespace Otag;

/// <summary>Sentences whose meaning is plain enough to act on without asking the model.</summary>
public static class Spoken
{
    private static readonly HashSet<string> Stops = ["dur", "durdur", "iptal", "stop", "yeter", "cancel"];
    private static readonly HashSet<string> StopFiller = [
        "ya", "tamam", "bi", "bir", "dakika", "saniye", "artık", "lütfen", "hayır", "yok", "ok", "okay", "please", "now", "it"];

    /// <summary>"Dur ya, tamam dur" is a stop; "müziği durdur" is a task.</summary>
    public static bool IsStop(string words)
    {
        var said = Turkish.Words(words);
        return said.Any(Stops.Contains) && said.All(w => Stops.Contains(w) || StopFiller.Contains(w));
    }

    public static bool IsPauseListening(string words)
    {
        var said = Turkish.Plain(words);
        if (said is "stop listening" or "pause listening") return true;
        string[] what = ["dinlemeyi", "mikrofonu"], how = ["bırak", "kapat", "durdur", "duraklat", "kes"];
        return what.Any(w => how.Any(h => said == $"{w} {h}"));
    }

    public static bool ClosesCamera(string words) => IsStop(words) || Turkish.Plain(words) is "vazgeç" or "hayır" or "kapat" or "cancel";

    private static readonly HashSet<string> Pointing = [
        "bu", "bunu", "buna", "bunun", "bunda", "bundan", "bunlar", "bunları", "burası", "burayı", "buraya", "burada",
        "şu", "şunu", "şuna", "şunun", "şunda", "şundan", "şunlar", "şunları", "şurası", "şurayı", "şuraya", "şurada",
        "this", "that", "here"];

    /// <summary>Whether they point at something on the screen. "Şuna bak" is for the camera; for the pointer they say "cursor'uma bak".</summary>
    public static bool Points(string words)
    {
        if (CameraWords.NamesPointer(words)) return true;
        return !CameraWords.IsMeant(words) && Turkish.Words(words).Any(Pointing.Contains);
    }

    /// <summary>
    /// Where in the sentence, from 0 to 1, they said the word that points. People point, then move on, and there
    /// are no live words here as on the Mac, so the moment is worked out from the place in the sentence.
    /// </summary>
    public static double? PointsAt(string words)
    {
        if (!Points(words) || words.Length == 0) return null;
        var lower = Turkish.Lower(words);
        var from = 0;
        foreach (var word in Turkish.Split(lower))
        {
            var at = lower.IndexOf(word, from, StringComparison.Ordinal);
            if (Pointing.Contains(word)) return (at + word.Length / 2.0) / lower.Length;
            from = at + word.Length;
        }
        return null;
    }
}

/// <summary>Whether something in front of the PC is meant, or what the pointer is on.</summary>
public static class CameraWords
{
    private static readonly string[] Pointers = ["mouse", "maus", "cursor", "curser", "kursör", "kursor", "imleç", "imlec", "pointer"];
    private static readonly HashSet<string> Mice = ["fare", "farenin", "fareme", "faremin", "fareye", "farem"];
    private static readonly HashSet<string> OnScreen = [
        "ekran", "ekrana", "ekranda", "ekrandaki", "sayfa", "sayfaya", "sayfada", "screen", "page", "kapat", "iş", "işler", "işleri",
        "işlere", "görev", "görevler", "görevlere"];
    private static readonly HashSet<string> Looks = [
        "bak", "baksana", "bakar", "bakabilir", "oku", "okur", "okusana", "okuyabilir", "ne", "nedir", "gör", "aç", "look", "read", "what", "see", "open"];
    private static readonly HashSet<string> Named = [
        "kamera", "kamerayı", "kameradan", "kameraya", "elimde", "elimdeki", "elimdekine", "elimdekini", "camera", "holding"];
    private static readonly HashSet<string> Plain = [
        "şuna", "buna", "bir", "bi", "bak", "baksana", "bakar", "mısın", "bakabilir", "misin", "hele", "ya", "hey", "otag", "lütfen",
        "look", "at", "this", "take", "a", "please"];

    /// <summary>"Cursor'uma bak", "mouse'un olduğu yer": the pointer is meant, on the screen.</summary>
    public static bool NamesPointer(string words) => Turkish.Words(words).Any(w => Pointers.Any(p => w.StartsWith(p, StringComparison.Ordinal)) || Mice.Contains(w));

    /// <summary>Words that can only mean something in front of the PC, so the camera opens without asking the model.</summary>
    public static bool IsMeant(string words)
    {
        var all = Turkish.Words(words);
        if (all.Any(OnScreen.Contains)) return false;
        if (all.Any(Named.Contains)) return all.Any(Looks.Contains);
        if (NamesPointer(words)) return false;
        // "Şuna bir bak", with nothing else in it.
        return all.Length is > 0 and <= 6 && all.All(Plain.Contains)
            && ((all.Contains("şuna") || all.Contains("buna")) && all.Any(Looks.Contains) || (all.Contains("look") && all.Contains("this")));
    }

    /// <summary>The start of such a sentence, while they still speak. It opens the camera early; a wrong guess only closes it again.</summary>
    public static bool MayBeMeant(string words)
    {
        if (IsMeant(words)) return true;
        var all = Turkish.Words(words);
        return all.Length is 1 or 2 && all.All(Plain.Contains) && (all.Contains("şuna") || all.Contains("buna"));
    }
}
