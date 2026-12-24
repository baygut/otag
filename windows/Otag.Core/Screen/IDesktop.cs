namespace Otag;

public enum MouseButton { Left, Right }

/// <summary>A picture of a window, and how its pixels lie on the screen.</summary>
public sealed record Shot(byte[] Jpeg, Box Frame, double Scale)
{
    public Spot ToScreen(double x, double y) => new(Frame.X + x / Scale, Frame.Y + y / Scale);
}

/// <summary>
/// The user's PC as Otag's hands and eyes know it. Used on the agent's thread. Actions give back null when they
/// went well, or what went wrong, in words for the model.
/// </summary>
public interface IDesktop
{
    Front? FrontWindow();
    Snapshot Capture(Front? of = null);
    (Control Control, string Around)? Under(Spot point, Front front);
    (bool InBox, bool OnPage) Find(string words, Front front);
    /// <summary>Where a control can be taken hold of: its own place, or the field around a label too small to be meant.</summary>
    Box PlaceOf(Control control);
    Box? WindowFrame();
    Shot? Picture();
    /// <summary>The part of the screen around this place that no taskbar covers.</summary>
    Box? Uncovered(Box at);

    string? Press(Control control);
    string? Click(Spot at, MouseButton button = MouseButton.Left, int count = 1);
    void Drag(Spot from, Spot to);
    void Type(string text);
    string? Replace(Control control, string text);
    string? Keys(string combination);
    string? PastePicture(byte[] png);
    void Scroll(bool up, int pages, Box? over);
    string? Media(bool play);
    string? OpenApp(string name);
    string? OpenAddress(string address);
    string? Arrange(string how, string app);
    string? SwitchDesktop(string which);

    /// <summary>Whether this front window belongs to the app of that name.</summary>
    bool IsApp(Front front, string name);
    /// <summary>Whether this front window is a browser, or whatever opens web addresses here.</summary>
    bool OpensAddresses(Front front);
    IAppList Apps { get; }
}

/// <summary>The installed apps by name.</summary>
public interface IAppList
{
    IReadOnlyCollection<string> Names { get; }
}

public static class AppNames
{
    /// <summary>The full name of an app the user or the model named in short, such as Chrome or Teams.</summary>
    public static string Full(this IAppList apps, string shortName) => apps.Installed(shortName) ?? shortName;

    public static string? Installed(this IAppList apps, string shortName)
    {
        var wanted = Turkish.Fold(shortName.Trim());
        if (wanted.Length == 0) return null;
        List<string> close = [];
        foreach (var name in apps.Names)
        {
            var folded = Turkish.Fold(name);
            if (folded == wanted) return name;
            if (folded.Split(' ', '(', ')', '-').Contains(wanted)) close.Add(name);
        }
        if (close.Count == 0) return null;
        // "Word" is one app here, but "Teams" may be there as "Microsoft Teams" and "Microsoft Teams (work or school)".
        var shortest = close.OrderBy(n => n.Length).ThenBy(n => n, StringComparer.Ordinal).First();
        return close.All(n => Turkish.Fold(n).StartsWith(Turkish.Fold(shortest), StringComparison.Ordinal)) ? shortest : null;
    }
}
