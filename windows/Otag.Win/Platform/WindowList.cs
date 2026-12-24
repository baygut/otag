using System.Diagnostics;
using System.IO;

namespace Otag.Win;

/// <summary>The windows on the screen and the programs behind them.</summary>
internal static class WindowList
{
    /// <summary>A program: how it calls itself, its file and, for a Store app, its id.</summary>
    public sealed record Program(int Pid, string Name, string File, string ModelId);

    private static readonly Dictionary<int, Program> programs = [];
    private static readonly HashSet<string> Shell = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow"];

    /// <summary>The app window in front. Otag's own windows, the taskbar and hidden ones do not count.</summary>
    public static nint Front()
    {
        var front = Native.GetForegroundWindow();
        return IsApp(front) ? front : All().FirstOrDefault();
    }

    /// <summary>All app windows, the front one first.</summary>
    public static List<nint> All()
    {
        List<nint> found = [];
        Native.EnumWindows((window, _) => { if (IsApp(window) && !Native.IsIconic(window)) found.Add(window); return true; }, 0);
        return found;
    }

    public static bool IsApp(nint window)
    {
        if (window == 0 || !Native.IsWindowVisible(window)) return false;
        Native.GetWindowThreadProcessId(window, out var pid);
        if (pid == Environment.ProcessId || pid == 0) return false;
        if ((Native.GetWindowLong(window, Native.ExStyle) & Native.ToolWindow) != 0) return false;
        // A window can be "visible" and still be hidden, such as a sleeping Store app or one on another desktop.
        if (Native.DwmGetWindowNumber(window, 14, out var cloaked, 4) == 0 && cloaked != 0) return false;
        return Native.Title(window).Length > 0 && !Shell.Contains(Native.Class(window));
    }

    /// <summary>The program behind a window. The windows of many Store apps belong to a common host; the app is inside.</summary>
    public static Program Of(nint window)
    {
        Native.GetWindowThreadProcessId(window, out var pid);
        var program = About(pid);
        if (!program.File.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return program;
        var inside = pid;
        Native.EnumChildWindows(window, (child, _) =>
        {
            Native.GetWindowThreadProcessId(child, out var other);
            if (other == pid || Native.Class(child) != "Windows.UI.Core.CoreWindow") return true;
            inside = other;
            return false;
        }, 0);
        // Its own file often has no good name, but its window does.
        return inside == pid ? program with { Name = Native.Title(window) } : About(inside) with { Name = Native.Title(window) };
    }

    private static Program About(int pid)
    {
        lock (programs) if (programs.TryGetValue(pid, out var known) && IsStill(known)) return known;
        var (file, id) = Native.Program(pid);
        var name = "";
        try { if (file.Length > 0) name = FileVersionInfo.GetVersionInfo(file).FileDescription?.Trim() ?? ""; } catch (IOException) { }
        if (name.Length == 0 || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(file);
        if (name.Length == 0) name = "?";
        var program = new Program(pid, name, file, id);
        lock (programs) { if (programs.Count > 400) programs.Clear(); programs[pid] = program; }
        return program;

        // Windows uses process numbers again.
        static bool IsStill(Program p) => Native.Program(p.Pid).File == p.File;
    }

    /// <summary>The window without its invisible borders.</summary>
    public static Box? Frame(nint window)
    {
        if (window == 0) return null;
        if (Native.DwmGetWindowAttribute(window, 9, out var seen, 16) == 0 && seen.Box is { IsEmpty: false } box) return box;
        return Native.GetWindowRect(window, out var rect) && !rect.Box.IsEmpty ? rect.Box : null;
    }

    public static bool BringToFront(nint window)
    {
        if (Native.IsIconic(window)) Native.ShowWindow(window, Native.Restore);
        for (var tries = 0; tries < 4; tries++)
        {
            if (Native.GetForegroundWindow() == window) return true;
            Hands.Nudge();
            Native.SetForegroundWindow(window);
            Thread.Sleep(60);
        }
        return Native.GetForegroundWindow() == window;
    }
}

/// <summary>Moving, sizing and hiding windows.</summary>
internal static class Arranger
{
    private static readonly Dictionary<nint, Box> before = [];

    public static string? Arrange(nint window, string name, string how)
    {
        switch (how)
        {
            case "minimize": Native.ShowWindow(window, Native.Minimize); return null;
            case "full" or "maximize": Remember(); Native.ShowWindow(window, Native.Maximize); return null;
            // There is no call for it; the key is the same in browsers, players and most apps.
            case "fullscreen": WindowList.BringToFront(window); return Hands.Keys("f11");
        }
        if (WindowList.Frame(window) is not { } now) return "its size cannot be read";
        if (how == "restore" && Native.IsZoomed(window)) { Native.ShowWindow(window, Native.Restore); return null; }
        var (place, problem) = WindowPlaces.Find(how, now, before.TryGetValue(window, out var old) ? old : null, [.. Native.Screens().Select(s => s.Work)]);
        if (place is not { } target) return problem;
        if (how != "restore") Remember();
        if (Native.IsZoomed(window) || Native.IsIconic(window)) { Native.ShowWindow(window, Native.Restore); Thread.Sleep(120); }
        // Twice: on a screen with another scale a window changes its size after the first move.
        for (var i = 0; i < 2; i++) { if (!Put(window, target)) return $"{name} does not let its window be changed"; Thread.Sleep(60); }
        if (WindowList.Frame(window) is not { } after) return null;
        // Some apps have a smallest size; keep the window on the screen then.
        if (how == "right" && after.Right > target.Right + 2) Put(window, after with { X = target.Right - after.W });
        var isSame = Math.Abs(after.X - now.X) + Math.Abs(after.Y - now.Y) + Math.Abs(after.W - now.W) + Math.Abs(after.H - now.H) < 2;
        return isSame && Math.Abs(target.W - now.W) > 4 ? $"{name} does not let its window be changed" : null;

        void Remember() { if (WindowList.Frame(window) is { } was && !Native.IsZoomed(window)) before[window] = was; }
    }

    /// <summary>Windows counts invisible borders to a window's size; the place is meant for what is seen.</summary>
    private static bool Put(nint window, Box to)
    {
        if (Native.GetWindowRect(window, out var whole) && WindowList.Frame(window) is { } seen)
        {
            var all = whole.Box;
            to = new(to.X - (seen.X - all.X), to.Y - (seen.Y - all.Y), to.W + (all.W - seen.W), to.H + (all.H - seen.H));
        }
        return Native.SetWindowPos(window, 0, (int)Math.Round(to.X), (int)Math.Round(to.Y), (int)Math.Round(to.W), (int)Math.Round(to.H), Native.NoZOrder | Native.NoActivation);
    }
}
