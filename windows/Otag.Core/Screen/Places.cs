namespace Otag;

/// <summary>Where a window goes for a command such as "window left".</summary>
public static class WindowPlaces
{
    /// <param name="screens">The free parts of all screens, without taskbars.</param>
    /// <returns>The place, or what is wrong.</returns>
    public static (Box? Place, string? Problem) Find(string how, Box now, Box? before, IReadOnlyList<Box> screens)
    {
        if (screens.Count == 0) return (null, "there is no screen");
        var mine = Enumerable.Range(0, screens.Count).MaxBy(i => screens[i].And(now).Area);
        var a = screens[mine];
        switch (how)
        {
            case "full" or "maximize": return (a, null);
            case "left": return (a with { W = a.W / 2 }, null);
            case "right": return (new Box(a.Center.X, a.Y, a.W / 2, a.H), null);
            case "top": return (a with { H = a.H / 2 }, null);
            case "bottom": return (new Box(a.X, a.Center.Y, a.W, a.H / 2), null);
            case "center": return (a.Grow(-a.W * 0.18, -a.H * 0.1), null);
            case "bigger" or "smaller":
                var f = how == "bigger" ? 1.2 : 1 / 1.2;
                return (now.Grow(now.W * (f - 1) / 2, now.H * (f - 1) / 2).And(a), null);
            case "restore": return before is null ? (null, "there is no earlier size to go back to") : (before, null);
            case "nextscreen":
                if (screens.Count < 2) return (null, "there is only one screen");
                var next = screens[(mine + 1) % screens.Count];
                return (new Box(next.X + 40, next.Y + 40, Math.Min(now.W, next.W - 80), Math.Min(now.H, next.H - 80)), null);
            default: return (null, $"unknown window command {how}");
        }
    }
}

public static class MousePlaces
{
    /// <summary>
    /// Windows wants a place on all screens together as a number from 0 to 65535 and divides it back, rounding down.
    /// This gives the smallest number that comes out at the right pixel.
    /// </summary>
    public static int Normal(double pixel, int origin, int size)
    {
        var at = Math.Clamp((long)Math.Round(pixel) - origin, 0, size - 1);
        return (int)((at * 65536 + size - 1) / size);
    }
}

/// <summary>Windows' own apps have another name in each language. The model mostly knows the English one.</summary>
public static class AppAliases
{
    private static readonly (string Part, string[] Names)[] Known =
    [
        ("WindowsNotepad", ["Notepad", "Not Defteri"]), ("WindowsCalculator", ["Calculator", "Hesap Makinesi"]), ("immersivecontrolpanel", ["Settings", "Windows Ayarları"]),
        ("Microsoft.Windows.Explorer", ["File Explorer", "Explorer", "Dosya Gezgini"]), ("Windows.Photos", ["Photos", "Fotoğraflar"]), ("WindowsAlarms", ["Clock", "Saat"]),
        ("Microsoft.Paint", ["Paint"]), ("WindowsStore", ["Microsoft Store", "Store", "Mağaza"]), ("WindowsTerminal", ["Terminal"]), ("OutlookForWindows", ["Outlook", "Mail"]),
        ("ScreenSketch", ["Snipping Tool", "Ekran Alıntısı Aracı"]), ("MicrosoftStickyNotes", ["Sticky Notes", "Yapışkan Notlar"]), ("ZuneMusic", ["Media Player", "Medya Oynatıcı"]),
        ("Microsoft.Todos", ["Microsoft To Do", "To Do"]), ("MSTeams", ["Microsoft Teams", "Teams"]),
    ];

    /// <summary>All names by which each app can be opened. An app's own name wins over an alias.</summary>
    public static Dictionary<string, string> Index(IEnumerable<(string Name, string Id)> apps)
    {
        var all = new Dictionary<string, string>();
        var list = apps.Where(a => a.Name.Length > 0 && a.Id.Length > 0 && IsApp(a)).ToList();
        foreach (var (name, id) in list) all.TryAdd(name, id);
        foreach (var (part, names) in Known)
            if (list.FirstOrDefault(a => a.Id.Contains(part, StringComparison.OrdinalIgnoreCase)) is { Id: not null } app)
                foreach (var name in names) all.TryAdd(name, app.Id);
        return all;
    }

    private static readonly string[] Leftovers = ["uninstall", "kaldır", "readme", "release notes", "help", "yardım", "documentation", "website", "manual"];

    /// <summary>The Start menu also holds uninstallers, manuals and web links.</summary>
    private static bool IsApp((string Name, string Id) app) =>
        !app.Id.Contains("://", StringComparison.Ordinal) && !Leftovers.Any(l => app.Name.Contains(l, StringComparison.OrdinalIgnoreCase))
        && !((string[])[".txt", ".chm", ".html", ".htm", ".pdf", ".url"]).Any(e => app.Id.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Whether a program is the app of a name, as far as its file and description tell.</summary>
public static class AppMatch
{
    public static bool Is(string name, string id, string description, string file, string modelId)
    {
        if (modelId.Length > 0 && string.Equals(modelId, id, StringComparison.OrdinalIgnoreCase)) return true;
        var program = Path.GetFileNameWithoutExtension(file.Replace('\\', '/'));
        // The Start menu knows a classic app by the path of its program.
        if (program.Length > 0 && string.Equals(Path.GetFileNameWithoutExtension(id.Replace('\\', '/')), program, StringComparison.OrdinalIgnoreCase) && id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return true;
        string wanted = Turkish.Bare(name), says = Turkish.Bare(description), called = Turkish.Bare(program);
        if (wanted.Length < 3) return wanted == says || wanted == called;
        return says == wanted || called == wanted || (says.Length >= 4 && (says.Contains(wanted) || wanted.Contains(says))) || (called.Length >= 4 && wanted.Contains(called));
    }
}

/// <summary>Which keys lead from one virtual desktop to another. Windows has no public call for it.</summary>
public static class DesktopSteps
{
    /// <summary>The list of desktops as Windows keeps it: 16 bytes for each.</summary>
    public static (int Count, int Now) Read(byte[]? all, byte[]? current)
    {
        if (all is null || all.Length < 16 || current is not { Length: 16 }) return (0, -1);
        var count = all.Length / 16;
        for (var i = 0; i < count; i++) if (all.AsSpan(i * 16, 16).SequenceEqual(current)) return (count, i);
        return (count, -1);
    }
}
