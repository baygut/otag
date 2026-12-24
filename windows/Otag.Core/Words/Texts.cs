using System.Globalization;

namespace Otag;

/// <summary>A text of the interface in the language the user chose.</summary>
public static class Texts
{
    /// <summary>"tr" or "en". Set from the settings.</summary>
    public static string Language { get; set; } = "en";
    public static bool IsTurkish => Language == "tr";
    /// <summary>For dates and times, with a 24-hour clock in both languages.</summary>
    public static CultureInfo Culture => IsTurkish ? Turkish.Culture : British;
    private static readonly CultureInfo British = CultureInfo.GetCultureInfo("en-GB");

    public static string L(string turkish, string english) => IsTurkish ? turkish : english;

    /// <summary>"1 job", "2 jobs". Turkish needs no plural after a number.</summary>
    public static string Some(int n, string thing) => n == 1 ? $"1 {thing}" : $"{n} {thing}s";

    public static string Clock(DateTime at) => at.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Day(DateTime at, DateTime now)
    {
        if (at.Date == now.Date) return L("Bugün", "Today");
        if (at.Date == now.Date.AddDays(-1)) return L("Dün", "Yesterday");
        return at.ToString(IsTurkish ? "d MMMM dddd" : "dddd d MMMM", Culture);
    }

    public static string Duration(double seconds)
    {
        var s = Math.Max(1, (int)seconds);
        return s < 60 ? $"{s} {L("sn", "s")}" : $"{s / 60} {L("dk", "min")} {s % 60} {L("sn", "s")}";
    }

    /// <summary>The start of a text, for lists and logs.</summary>
    public static string Cut(this string text, int most) => text.Length <= most ? text : text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)];
}

/// <summary>
/// What people say, in small letters and split into words. The rules of Turkish are named here on purpose:
/// everything else in the app must use the invariant culture, or "CLICK" becomes "clıck" on a Turkish PC.
/// </summary>
public static class Turkish
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("tr-TR");

    public static string Lower(string words) => words.ToLower(Culture);

    /// <summary>The words without marks and numbers.</summary>
    public static string[] Words(string words) => Split(Lower(words));

    public static string[] Split(string words)
    {
        var all = new List<string>();
        var start = -1;
        for (var i = 0; i <= words.Length; i++)
        {
            var isLetter = i < words.Length && (char.IsLetter(words[i]) || char.GetUnicodeCategory(words[i]) == UnicodeCategory.NonSpacingMark);
            if (isLetter && start < 0) start = i;
            if (!isLetter && start >= 0) { all.Add(words[start..i]); start = -1; }
        }
        return [.. all];
    }

    /// <summary>The words as one line in small letters, without the marks around them.</summary>
    public static string Plain(string words) => Lower(words).Trim(' ', '.', ',', '!', '?');

    /// <summary>For comparing names: small letters, every i the same, no accents, letters and numbers only.</summary>
    public static string Bare(string text)
    {
        var all = new System.Text.StringBuilder();
        foreach (var c in text.Replace('\u0130', 'i').ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD))
        {
            if (c == 'ı') all.Append('i');
            else if (char.IsLetterOrDigit(c)) all.Append(c);
        }
        return all.ToString();
    }

    /// <summary>Turkish lowercasing maps I to ı, so names are compared with every i written the same way.</summary>
    public static string Fold(string text) => text.Replace('\u0130', 'i').ToLowerInvariant().Replace('ı', 'i').Replace("i\u0307", "i");
}
