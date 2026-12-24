using System.Diagnostics;
using System.Globalization;
using static Otag.Texts;

namespace Otag;

/// <summary>Every command the model can write, and what it does.</summary>
public sealed partial class Agent
{
    /// <summary>"14", "[14]". Always read the same way, whatever the language of the PC.</summary>
    public static int? Number(string text) => int.TryParse(text.Trim('[', ']', ' '), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    internal static double? Decimal(string text) => double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;

    private string? Describe(string verb, string rest, Snapshot snapshot)
    {
        switch (verb)
        {
            case "open": var app = desktop.Apps.Full(rest); return L($"{app} açılıyor", $"Opening {app}");
            case "url": return L($"{rest} açılıyor", $"Opening {rest}");
            case "click" or "double" or "right":
                var name = Number(rest) is { } i && i < snapshot.Controls.Count ? snapshot.Controls[i].Name : "";
                return name.Length == 0 ? L("Tıklıyorum", "Clicking") : $"{L("Tıklıyorum", "Clicking")}: {name.Cut(40)}";
            case "type" or "set": return L("Yazıyorum", "Typing");
            case "drag": return L("Sürüklüyorum", "Dragging");
            case "press": return L($"Tuş: {rest}", $"Key: {rest}");
            case "check": return L("Bakıyorum", "Looking");
            case "task": return L("Görev başlatıyorum", "Starting a job");
            case "window": return L("Pencereyi düzenliyorum", "Arranging the window");
            case "desktop": return L("Masaüstü değiştiriyorum", "Switching desktops");
            case "scroll" or "glide": return L("Kaydırıyorum", "Scrolling");
            case "highlight" or "underline" or "circle" or "arrow" or "drawxy": return L("Gösteriyorum", "Pointing it out");
            case "canvas" or "pen" or "shade" or "letters": return L("Çiziyorum", "Drawing");
            case "attach": return L("Çizimi ekliyorum", "Attaching the drawing");
            case "export": return L("Dosyaya kaydediyorum", "Saving to a file");
            default: return null;
        }
    }

    private static readonly HashSet<string> NeedTheSameApp = ["type", "press", "set", "clickxy", "drag", "scroll", "glide", "attach"];
    private const string NoDrawing = "there is no drawing on the screen or among the saved ones";

    /// <summary>Null when it went well, or what went wrong, in words for the model.</summary>
    private string? Perform(string verb, string rest, Snapshot snapshot)
    {
        Control? At(string text)
        {
            if (Number(text) is not { } i || i >= snapshot.Controls.Count) return null;
            var control = snapshot.Controls[i];
            if (i == pointedIndex && verb is "click" or "double" or "right" or "set") Draw(ink => ink.Mark(MarkKind.Highlight, desktop.PlaceOf(control), "", 1.2));
            return control;
        }
        Watch(verb, rest, snapshot);
        if (NeedTheSameApp.Contains(verb) && desktop.FrontWindow() is { } front && front.Pid != target) return $"{front.App} is in front now, not the app you planned for";
        var problem = Do(verb, rest, At);
        if (verb is not ("pen" or "shade" or "letters")) Thread.Sleep(30);
        return problem;
    }

    private string? Do(string verb, string rest, Func<string, Control?> at)
    {
        switch (verb)
        {
            // Hands
            case "click": return at(rest) is { } c ? desktop.Press(c) : $"no control {rest}";
            case "double": return at(rest) is { } d ? desktop.Click(desktop.PlaceOf(d).Center, MouseButton.Left, 2) : $"no control {rest}";
            case "right": return at(rest) is { } r ? desktop.Click(desktop.PlaceOf(r).Center, MouseButton.Right) : $"no control {rest}";
            case "clickxy":
                var xy = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Decimal).ToList();
                if (xy.Count != 2 || xy[0] is not { } px || xy[1] is not { } py || picture is null) return "clickxy needs a picture and X Y";
                return desktop.Click(picture.ToScreen(px, py));
            case "drag": return Drag(rest, at);
            case "set":
                var (box, words) = Split(rest);
                return at(box) is { } field ? desktop.Replace(field, words) : $"no control {box}";
            case "type":
                var lines = rest.Split("\\n");
                for (var i = 0; i < lines.Length; i++)
                {
                    if (i > 0 && desktop.Keys("enter") is { } wrong) return wrong;
                    if (lines[i].Length > 0) desktop.Type(lines[i]);
                }
                return null;
            case "press": return desktop.Keys(rest);
            case "scroll" or "glide": return Scroll(verb, rest, at);
            case "pause" or "play": return desktop.Media(verb == "play");
            case "wait": Thread.Sleep(Math.Clamp(Number(rest) ?? 300, 0, 5000)); return null;

            // Apps and windows
            case "open":
                var app = desktop.Apps.Full(rest);
                return desktop.OpenApp(app) ?? WaitForApp(f => desktop.IsApp(f, app));
            case "url":
                var address = rest.Contains("://", StringComparison.Ordinal) ? rest : "https://" + rest;
                return desktop.OpenAddress(address) ?? WaitForApp(desktop.OpensAddresses);
            case "window":
                var (how, which) = Split(rest);
                return desktop.Arrange(how, which);
            case "desktop":
                var problem = desktop.SwitchDesktop(rest);
                target = desktop.FrontWindow()?.Pid;
                return problem;

            // Pen
            case "highlight" or "underline" or "circle" or "arrow":
                var (id, label) = Split(rest);
                if (at(id) is not { } shown) return $"no control {id}";
                var spot = desktop.PlaceOf(shown);
                return Draw(ink => ink.Mark(Kind(verb)!.Value, spot, label));
            case "drawxy":
                var parts = rest.Split(' ', 6, StringSplitOptions.RemoveEmptyEntries);
                var n = parts.Skip(1).Take(4).Select(Decimal).ToList();
                if (parts.Length < 5 || Kind(parts[0].ToLowerInvariant()) is not { } shape || n.Any(v => v is null) || picture is null) return "drawxy needs a picture, then SHAPE X Y WIDTH HEIGHT LABEL";
                var corner = picture.ToScreen(n[0]!.Value, n[1]!.Value);
                var area = new Box(corner.X, corner.Y, n[2]!.Value / picture.Scale, n[3]!.Value / picture.Scale);
                return Draw(ink => ink.Mark(shape, area, parts.Length > 5 ? parts[5] : ""));
            case "canvas":
                // canvas PLACE SIZE, or canvas on N
                var words2 = rest.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var over = words2.Length > 1 && words2[0] == "on" ? (at(words2[1]) is { } under ? desktop.PlaceOf(under) : (Box?)null) : null;
                return Draw(ink => ink.Open(words2.ElementAtOrDefault(0) ?? "center", words2.ElementAtOrDefault(1) ?? "medium", over));
            case "pen" or "shade": return Pen(verb == "shade", rest);
            case "letters":
                var l = rest.Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
                if (l.Length < 5 || Decimal(l[0]) is not { } lx || Decimal(l[1]) is not { } ly || Decimal(l[2]) is not { } size || Colors.Of(l[3]) is not { } ink2) return "letters needs X Y SIZE COLOR TEXT";
                return Draw(ink => ink.Letters(l[4], lx, ly, size, ink2));
            case "clear": return Draw(ink => ink.Clear());
            case "savedrawing":
                if (!host.Draw(ink => ink.HasArt)) return "there is no drawing on the screen";
                host.SaveDrawing(rest);
                return null;
            case "attach":
                if (host.Drawing(rest) is not { } art) return NoDrawing;
                written = ""; // What goes out now is a picture, which only a look can confirm.
                return desktop.PastePicture(art.Png);
            case "export": return host.Drawing(rest) is { } drawing ? host.Export(drawing.Title, drawing.Png) : NoDrawing;

            // Otag itself
            case "home": host.ShowHome(); return null;
            case "forget": host.Forget(rest); return null;
            case "task" or "check" or "card" or "save" or "remember": return Titled(verb, rest);
            case "tell":
                var (to, text) = Split(rest);
                if (Number(to) is not { } job) return "tell needs a job number";
                host.TellJob(job, text);
                return null;
            case "stoptask":
                if (Number(rest) is not { } stopped) return "stoptask needs a job number";
                host.StopJob(stopped);
                return null;
            case "tasks": host.ShowJobs(!rest.Trim().Equals("hide", StringComparison.OrdinalIgnoreCase)); return null;
            case "closecards": host.CloseCards(); return null;
            default: return $"unknown command {verb}";
        }
    }

    private string? Draw(Action<IInk> action) { host.Draw(ink => { action(ink); return true; }); return null; }

    private static MarkKind? Kind(string word) => word switch
    {
        "highlight" => MarkKind.Highlight, "underline" => MarkKind.Underline, "circle" => MarkKind.Circle, "arrow" => MarkKind.Arrow, _ => null,
    };

    /// <summary>pen COLOR WIDTH PATH, shade COLOR PATH</summary>
    private string? Pen(bool shade, string rest)
    {
        var (name, path) = Split(rest);
        if (Colors.Of(name) is not { } color) return $"unknown colour {name}";
        var width = 9.0;
        if (!shade && path.Split(' ', 2) is { Length: 2 } p && Decimal(p[0]) is { } w) (width, path) = (w, p[1]);
        return host.Draw(ink => ink.Pen(path, color, width, shade)) ? null : "that path cannot be read";
    }

    /// <summary>drag FROM to TO; each is a control, or X,Y of the last picture. "=" keeps that side as it is.</summary>
    private string? Drag(string rest, Func<string, Control?> at)
    {
        var ends = rest.Split(" to ", StringSplitOptions.TrimEntries);
        if (ends.Length != 2) return "drag needs FROM to TO";
        Spot? Find(string text, Spot? from)
        {
            var sides = text.Split(',', StringSplitOptions.TrimEntries);
            if (sides.Length != 2) return at(text) is { } control ? desktop.PlaceOf(control).Center : null;
            if (picture is null) return null;
            double? Side(string side, double start, double? same) => side == "=" ? same : Decimal(side) is { } v ? start + v / picture.Scale : null;
            return Side(sides[0], picture.Frame.X, from?.X) is { } x && Side(sides[1], picture.Frame.Y, from?.Y) is { } y ? new Spot(x, y) : null;
        }
        if (Find(ends[0], null) is not { } a) return $"cannot find {ends[0]}; X,Y needs a picture first (see)";
        if (Find(ends[1], a) is not { } b) return $"cannot find {ends[1]}; X,Y needs a picture first (see)";
        if (a.To(b) <= 3) return "FROM and TO are the same place";
        Log.Write($"          from {(int)a.X},{(int)a.Y} to {(int)b.X},{(int)b.Y}");
        desktop.Drag(a, b);
        return null;
    }

    /// <summary>scroll down 2 in 14, glide down slow in 14: the part of the window that holds control 14.</summary>
    private string? Scroll(string verb, string rest, Func<string, Control?> at)
    {
        var halves = rest.ToLowerInvariant().Split(" in ", 2);
        var parts = halves[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var place = desktop.WindowFrame();
        if (halves.Length > 1)
        {
            if (at(halves[1]) is not { } control) return $"no control {halves[1]}";
            // A control can reach past the window or lie behind the taskbar, where the wheel misses it.
            var seen = desktop.PlaceOf(control);
            if (place is { } window) seen = seen.And(window);
            if (desktop.Uncovered(control.Frame) is { } free) seen = seen.And(free);
            if (seen.W <= 2 || seen.H <= 2) return $"control {halves[1]} is hidden; use one higher up";
            place = seen;
        }
        var up = parts.FirstOrDefault() == "up";
        if (verb == "glide")
        {
            if (place is not { } page) return "there is no window to scroll";
            host.Glide(new(up, parts.Contains("slow") ? GlideWords.Slow : parts.Contains("fast") ? GlideWords.Fast : GlideWords.Normal), page);
            return null;
        }
        desktop.Scroll(up, parts.Skip(1).Select(Number).FirstOrDefault(v => v is not null) ?? 1, place);
        return null;
    }

    /// <summary>task TITLE :: INSTRUCTIONS, card KIND TITLE :: BODY, remember NAME :: MEANING</summary>
    private string? Titled(string verb, string rest)
    {
        var mark = rest.IndexOf("::", StringComparison.Ordinal);
        if (mark < 0) return $"{verb} needs :: between title and text";
        string head = rest[..mark].Trim(), body = rest[(mark + 2)..].Trim().Replace("\\n", "\n");
        switch (verb)
        {
            case "task": host.BeginJob(head, body, false); return null;
            case "check": host.BeginJob(head, body, true); return null;
            case "save": host.Save(head, body); return null;
            case "remember": host.Remember(head, body); return null;
        }
        var (kind, title) = Split(head.Length == 0 ? "text" : head);
        if (Card.KindOf(kind) is not { } known) return $"unknown card {kind}";
        host.ShowCard(new Card(known, title, body));
        return null;
    }

    /// <summary>Starting an app returns before it is in front; typing too early goes to the old one.</summary>
    private string? WaitForApp(Func<Front, bool> matches)
    {
        var start = Stopwatch.GetTimestamp();
        while (Since.Seconds(start) < 8 && !stopRequested)
        {
            if (desktop.FrontWindow() is { } front && matches(front) && desktop.Capture(front).Controls.Count > 0)
            {
                target = front.Pid;
                Thread.Sleep(60);
                return null;
            }
            Thread.Sleep(80);
        }
        return "the app did not come to the front";
    }
}
