using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using Microsoft.Win32;

namespace Otag.Win;

/// <summary>The user's PC: reads the front window, uses mouse and keyboard, opens and arranges apps.</summary>
internal sealed class Pc(IMain main) : IDesktop
{
    private readonly AppList apps = new();
    private readonly HashSet<int> woken = [];
    private (DateTime At, nint Front) launch;

    public IAppList Apps => apps;

    public Front? FrontWindow() => About(WindowList.Front());

    private static Front? About(nint window)
    {
        if (window == 0) return null;
        var program = WindowList.Of(window);
        return new(window, program.Pid, program.Name);
    }

    // MARK: Reading

    /// <summary>An app that hangs must not hang Otag: what is not read in time is left out.</summary>
    private static T Within<T>(double seconds, T otherwise, string what, Func<T> action)
    {
        var task = Task.Run(() => { try { return action(); } catch (Exception error) when (Node.IsGone(error)) { Log.Write($"{what}: {error.Message}"); return otherwise; } });
        if (task.Wait(TimeSpan.FromSeconds(seconds))) return task.Result;
        Log.Write($"{what}: the app does not answer");
        return otherwise;
    }

    public Snapshot Capture(Front? of = null)
    {
        var start = Stopwatch.GetTimestamp();
        var front = of ?? FrontWindow();
        if (front is null) return new(null, "", [], 0);
        var frame = WindowList.Frame(front.Window);
        List<Control> Read() => Within(5, [], $"reading {front.App}", () => ScreenReader.Walk(Node.Of(front.Window)!, frame, 1.2));
        var found = Read();
        // Browsers and apps built on them make their list of controls only when somebody asks, and need a moment for it.
        if (found.Count < 8 && woken.Add(front.Pid))
        {
            var asked = Stopwatch.GetTimestamp();
            while (found.Count < 8 && Since.Seconds(asked) < 3) { Thread.Sleep(200); found = Read(); }
        }
        return new(front, Native.Title(front.Window), found, Since.Seconds(start) * 1000);
    }

    public (Control Control, string Around)? Under(Spot point, Front front) => Within<(Control, string)?>(1.5, null, "reading under the mouse", () => ScreenReader.Under(Node.At(point), WindowList.Frame(front.Window)));
    public (bool InBox, bool OnPage) Find(string words, Front front) => Within(3, (false, false), "looking for a text", () => ScreenReader.Find(words, Node.Of(front.Window)!, 1.5));
    public Box PlaceOf(Control control) => control.Frame is { W: >= 6, H: >= 6 } || control.Handle is not AutomationElement element ? control.Frame
        : Within(1, control.Frame, "finding the field around a label", () => ScreenReader.Place(control.Frame, new Node(element)));
    public Box? WindowFrame() => WindowList.Frame(WindowList.Front());
    public Shot? Picture() => WindowFrame() is { } frame ? ScreenPicture.Of(frame) : null;

    public Box? Uncovered(Box at)
    {
        var screens = Native.Screens();
        return screens.Count == 0 ? null : screens.MaxBy(s => s.All.And(at).Area)!.Work;
    }

    // MARK: Hands

    public string? Press(Control control)
    {
        if (control.Handle is AutomationElement element)
        {
            try
            {
                if (control.IsBox && control.Role != "combobox")
                {
                    element.SetFocus();
                    for (var i = 0; i < 6; i++) { if (element.Current.HasKeyboardFocus) return null; Thread.Sleep(25); }
                }
                // Rows, cells, pictures and texts do what they do only for the mouse.
                else if (control.Role is "button" or "hyperlink" or "menuitem" or "splitbutton" && element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) { Act(((InvokePattern)invoke).Invoke); return null; }
                else if (control.Role == "checkbox" && element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)) { Act(((TogglePattern)toggle).Toggle); return null; }
                else if (control.Role is "radiobutton" or "tabitem" && element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select)) { Act(((SelectionItemPattern)select).Select); return null; }
            }
            catch (ElementNotEnabledException) { return $"{control.Name} is disabled"; }
            catch (ElementNotAvailableException) { return $"{control.Name} is gone; look again"; }
            catch (Exception error) when (Node.IsGone(error)) { Log.Write($"  pressing by name failed, using the mouse: {error.Message}"); }
        }
        return Hands.Click(PlaceOf(control).Center, MouseButton.Left, 1);
    }

    /// <summary>Some buttons answer only when the dialog they open is closed again.</summary>
    private static void Act(Action action)
    {
        var task = Task.Run(action);
        try { if (!task.Wait(1500)) task.ContinueWith(t => Log.Write($"  late: {t.Exception?.InnerException?.Message}"), TaskContinuationOptions.OnlyOnFaulted); }
        catch (AggregateException error) { throw error.InnerException!; }
    }

    public string? Click(Spot at, MouseButton button = MouseButton.Left, int count = 1) => Hands.Click(at, button, count);
    public void Drag(Spot from, Spot to) => Hands.Drag(from, to);
    public void Type(string text) => Hands.Type(text);
    public string? Keys(string combination) => Hands.Keys(combination);
    public void Scroll(bool up, int pages, Box? over) => Hands.Scroll(up, pages, over);
    public string? Media(bool play) => Win.Media.Set(play);

    public string? Replace(Control control, string text)
    {
        if (Press(control) is { } problem) return problem;
        Thread.Sleep(50);
        Hands.Keys("ctrl+a");
        Thread.Sleep(30);
        if (text.Length == 0) return Hands.Keys("delete");
        Hands.Type(text);
        return null;
    }

    /// <summary>Puts a picture into the box that has the focus, the way every chat takes one. What the user had copied comes back afterwards.</summary>
    public string? PastePicture(byte[] png)
    {
        var (kept, isCopied) = main.Ask(() => (Clip.Keep(), Clip.CopyPicture(png)));
        if (!isCopied) return "the clipboard is in use by another app";
        var ours = Native.GetClipboardSequenceNumber();
        Thread.Sleep(100);
        var problem = Hands.Keys("ctrl+v");
        // Web apps fetch it a moment later.
        Thread.Sleep(1800);
        if (Native.GetClipboardSequenceNumber() == ours) main.Ask(() => { Clip.Restore(kept); return true; });
        return problem;
    }

    // MARK: Apps

    /// <summary>Goes to the app when it has a window; otherwise starts it.</summary>
    public string? OpenApp(string name)
    {
        if (apps.IdOf(name) is not { } id) return $"no app called {name} is installed";
        launch = (DateTime.Now, WindowList.Front());
        if (WindowList.All().FirstOrDefault(w => Matches(WindowList.Of(w), name, id)) is var window and not 0 || (window = Hidden(name, id)) != 0)
            return WindowList.BringToFront(window) ? null : $"{name} is open, but Windows did not let it come to the front";
        var place = $@"shell:AppsFolder\{id}";
        try { using var process = Process.Start(new ProcessStartInfo(place) { UseShellExecute = true }); return null; }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException) { Log.Write($"  starting {name} directly failed: {error.Message}"); }
        try { using var process = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{place}\"") { UseShellExecute = true }); return null; }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException) { return $"could not open {name}: {error.Message}"; }
    }

    /// <summary>A minimized window of the app.</summary>
    private static nint Hidden(string name, string id)
    {
        nint found = 0;
        Native.EnumWindows((w, _) => { if (Native.IsIconic(w) && WindowList.IsApp(w) && Matches(WindowList.Of(w), name, id)) found = w; return found == 0; }, 0);
        return found;
    }

    private static bool Matches(WindowList.Program program, string name, string id) => AppMatch.Is(name, id, program.Name, program.File, program.ModelId);

    public bool IsApp(Front front, string name)
    {
        if (apps.IdOf(name) is { } id && Matches(WindowList.Of(front.Window), name, id)) return true;
        // Some apps call themselves something else entirely. A window that was not there before the start is theirs.
        if (front.Window == launch.Front) return false;
        try { using var process = Process.GetProcessById(front.Pid); return process.StartTime >= launch.At.AddSeconds(-1); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    public string? OpenAddress(string address)
    {
        // A page or a mail can talk a model into much; it must not start programs or open files this way.
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "mailto" or "ms-settings")) return "only web addresses can be opened";
        try { using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); return null; }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException) { return $"could not open it: {error.Message}"; }
    }

    private static readonly HashSet<string> Browsers = ["chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "zen", "iexplore", "chromium", "waterfox", "comet"];

    public bool OpensAddresses(Front front)
    {
        var program = WindowList.Of(front.Window);
        var file = Path.GetFileNameWithoutExtension(program.File);
        return Browsers.Contains(file.ToLowerInvariant()) || program.Name == "Settings" || file.Equals("SystemSettings", StringComparison.OrdinalIgnoreCase)
            || (DefaultBrowser is { Length: > 0 } own && program.File.Equals(own, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string DefaultBrowser = Guard.Get("finding the browser", "", () =>
    {
        using var choice = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
        if (choice?.GetValue("ProgId") is not string kind) return "";
        using var command = Registry.ClassesRoot.OpenSubKey($@"{kind}\shell\open\command");
        var text = command?.GetValue(null) as string ?? "";
        return text.StartsWith('"') ? text[1..text.IndexOf('"', 1)] : text.Split(' ')[0];
    });

    public string? Arrange(string how, string app)
    {
        nint window;
        if (app.Length == 0) window = WindowList.Front();
        else
        {
            var name = apps.Full(app);
            var id = apps.IdOf(name) ?? "";
            window = WindowList.All().FirstOrDefault(w => Matches(WindowList.Of(w), name, id));
            if (window == 0) window = Hidden(name, id);
            if (window == 0) return $"{app} is not running";
        }
        return window == 0 ? "there is no window here" : Arranger.Arrange(window, WindowList.Of(window).Name, how);
    }

    // MARK: Desktops

    /// <summary>Windows only has keys for the next and the last desktop, so the number of steps comes from its own list.</summary>
    public string? SwitchDesktop(string which)
    {
        if (which.Trim().Equals("new", StringComparison.OrdinalIgnoreCase)) { var wrong = Hands.Keys("win+ctrl+d"); Thread.Sleep(700); return wrong; }
        if (Agent.Number(which) is not { } wanted) return "desktop needs a number or new";
        var (count, now) = Desktops();
        if (count == 0 || now < 0) return "Windows does not say which desktops there are; use press win+ctrl+right or win+ctrl+left";
        if (wanted < 1 || wanted > count) return $"there are {count} desktops";
        for (var steps = wanted - 1 - now; steps != 0; steps -= Math.Sign(steps)) { Hands.Keys(steps > 0 ? "win+ctrl+right" : "win+ctrl+left"); Thread.Sleep(350); }
        Thread.Sleep(400);
        return Desktops().Now == wanted - 1 ? null : "the desktop did not change";
    }

    private static (int Count, int Now) Desktops()
    {
        const string place = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
        using var key = Registry.CurrentUser.OpenSubKey(place);
        var all = key?.GetValue("VirtualDesktopIDs") as byte[];
        // Before the user has ever switched, the list may be missing: there is one desktop then.
        if (all is null) return (1, 0);
        var current = key?.GetValue("CurrentVirtualDesktop") as byte[];
        if (current is null)
        {
            using var session = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\{Process.GetCurrentProcess().SessionId}\VirtualDesktops");
            current = session?.GetValue("CurrentVirtualDesktop") as byte[];
        }
        return DesktopSteps.Read(all, current);
    }
}
