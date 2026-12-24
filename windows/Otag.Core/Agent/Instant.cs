namespace Otag;

/// <summary>Commands simple enough to run with no model call.</summary>
public sealed record Instant(string Name, Instant.Kinds Kind, string Argument)
{
    public enum Kinds { Keys, Media, Open }

    public string? Run(IDesktop desktop) => Kind switch
    {
        Kinds.Keys => desktop.Keys(Argument),
        Kinds.Media => desktop.Media(Argument == "play"),
        _ => desktop.OpenApp(Argument),
    };

    public static Instant? Match(string task, IAppList apps)
    {
        var t = Turkish.Lower(task).Trim(' ', '.', '!', '?');
        switch (t)
        {
            case "yeni sekme" or "yeni sekme aç" or "new tab": return Keys("ctrl+t");
            case "sekmeyi kapat" or "close tab": return Keys("ctrl+w");
            case "geri git" or "go back": return Keys("alt+left");
            case "geri al" or "undo": return Keys("ctrl+z");
        }
        if (Media.TryGetValue(t, out var play)) return new(play ? "play" : "pause", Kinds.Media, play ? "play" : "pause");
        // "Chrome'u aç", "Chrome aç", "open Chrome": only when that app is installed.
        foreach (var ending in (string[])[" açar mısın", " açsana", " açabilir misin"])
            if (t.EndsWith(ending, StringComparison.Ordinal)) t = t[..^ending.Length] + " aç";
        string? name = null;
        if (t.EndsWith(" aç", StringComparison.Ordinal))
        {
            // Only a case ending may follow the apostrophe; "Chrome'u öne getir ve ... aç" is for the model.
            var parts = t[..^3].Split('\'', '\u2019');
            if (parts.Length == 1 || (parts.Length == 2 && parts[1].Length <= 3)) name = parts[0];
        }
        else if (t.StartsWith("open ", StringComparison.Ordinal)) name = t[5..];
        return name is not null && apps.Installed(name) is { } app ? new($"open {app}", Kinds.Open, app) : null;
    }

    private static Instant Keys(string keys) => new(keys, Kinds.Keys, keys);

    /// <summary>Media commands, and whether they mean play.</summary>
    private static readonly Dictionary<string, bool> Media = MakeMedia();

    private static Dictionary<string, bool> MakeMedia()
    {
        var all = new Dictionary<string, bool> { ["pause video"] = false, ["stop video"] = false, ["pause music"] = false, ["stop music"] = false };
        foreach (var what in (string[])["videoyu", "müziği", "şarkıyı"])
        {
            foreach (var verb in (string[])["durdur", "duraklat", "kes"]) all[$"{what} {verb}"] = false;
            foreach (var verb in (string[])["devam", "oynat", "sürdür"]) all[$"{what} {verb}"] = true;
        }
        return all;
    }

    /// <summary>A media command at the end of longer speech, for example after words from the video itself.</summary>
    public static string? MediaCommandEnding(string words)
    {
        var last = string.Join(' ', Turkish.Words(words).TakeLast(2));
        return Media.ContainsKey(last) ? last : null;
    }
}
