using System.Diagnostics;
using System.Text;

namespace Otag;

/// <summary>One control on the screen, addressed by its position in <see cref="Snapshot.Controls"/>.</summary>
public sealed record Control(string Role, string Label, string Value, Box Frame, bool IsFocused, object? Handle = null)
{
    public string Name => Label.Length > 0 ? Label : Value;
    public bool IsBox => Role is "edit" or "document" or "combobox";
}

/// <summary>The window in front. <paramref name="Pid"/> is the app's own, also when another program frames its window.</summary>
public sealed record Front(nint Window, int Pid, string App);

public sealed class Snapshot(Front? front, string title, List<Control> controls, double millis)
{
    public Front? Front { get; } = front;
    public string App { get; } = front?.App ?? "none";
    public string Title { get; } = title;
    public List<Control> Controls { get; } = controls;
    public double Millis { get; } = millis;

    /// <summary>Compact text form sent to the model instead of a screenshot.</summary>
    public string Text
    {
        get
        {
            var all = new StringBuilder($"App: {App}\nWindow: {Title}\n");
            for (var i = 0; i < Controls.Count; i++)
            {
                var c = Controls[i];
                all.Append('[').Append(i).Append("] ").Append(c.Role);
                if (c.Label.Length > 0) all.Append(" \"").Append(c.Label).Append('"');
                if (c.Value.Length > 0 && c.Value != c.Label) all.Append(" = \"").Append(c.Value).Append('"');
                if (c.IsFocused) all.Append(" (focused)");
                all.Append('\n');
            }
            return all.ToString();
        }
    }
}

/// <summary>A piece of a window as the system describes it. Behind it is UI Automation; in tests, a made-up tree.</summary>
public interface INode
{
    /// <summary>The kind of control in small letters: button, edit, text, pane...</summary>
    string Role { get; }
    string Name { get; }
    string Value { get; }
    string Help { get; }
    Box? Frame { get; }
    bool IsFocused { get; }
    bool IsOffscreen { get; }
    object? Handle { get; }
    IEnumerable<INode> Children { get; }
}

/// <summary>Turns the tree of a window into the list that is sent to the model.</summary>
public static class ScreenReader
{
    public const int Most = 220, MostVisited = 4000;

    private static readonly HashSet<string> Actionable =
    [
        "button", "edit", "document", "hyperlink", "checkbox", "radiobutton", "splitbutton", "combobox", "slider", "spinner", "tabitem", "menuitem",
        "listitem", "treeitem", "dataitem", "headeritem", "image",
    ];
    private static readonly HashSet<string> Readable = ["text", "header", "statusbar"];
    /// <summary>What is inside these only says their name again. Skipping it saves a call to the app for each.</summary>
    private static readonly HashSet<string> Closed = ["button", "hyperlink", "checkbox", "radiobutton", "slider", "text", "image", "edit", "scrollbar", "thumb", "separator", "progressbar"];

    /// <summary>Breadth first, so a huge list deep in the window cannot starve the toolbar.</summary>
    public static List<Control> Walk(INode root, Box? window, double seconds)
    {
        var found = new List<Control>();
        var queue = new Queue<INode>([root]);
        var start = Stopwatch.GetTimestamp();
        for (var visited = 0; queue.Count > 0 && visited < MostVisited && found.Count < Most && Since.Seconds(start) < seconds; visited++)
        {
            var node = queue.Dequeue();
            var frame = node.Frame;
            // Whole branches that are scrolled out of the window are skipped.
            if (frame is { IsEmpty: false } f && window is { } w && !f.Touches(w)) continue;
            string role = node.Role, name = Short(node.Name);
            if (!(Closed.Contains(role) && name.Length > 0))
                foreach (var child in node.Children) queue.Enqueue(child);
            if (frame is not { W: > 1, H: > 1 } place || node.IsOffscreen || !(Actionable.Contains(role) || Readable.Contains(role))) continue;
            var value = Short(node.Value);
            var label = name.Length > 0 ? name : Short(node.Help);
            if (label.Length == 0 && value.Length == 0 && role is not ("edit" or "document")) continue;
            // A web page is one document as large as the window: its text is in its parts.
            if (role == "document" && !node.IsFocused && value.Length == 0) continue;
            found.Add(new Control(role, label, value, place, node.IsFocused, node.Handle));
        }
        return Tidy(found);
    }

    /// <summary>A row and the text in it often say the same thing. One of them is enough.</summary>
    private static List<Control> Tidy(List<Control> all)
    {
        var rows = all.Where(c => c.Role is "listitem" or "treeitem" or "dataitem" or "tabitem" or "menuitem" && c.Label.Length > 0)
            .GroupBy(c => c.Label).ToDictionary(g => g.Key, g => g.ToList());
        return [.. all.Where(c => c.Role != "text" || !rows.TryGetValue(c.Label, out var same) || !same.Any(r => r.Frame.Contains(c.Frame.Center)))];
    }

    public static string Short(string text)
    {
        var flat = text.Replace("\r", "").Replace('\n', ' ').Trim();
        return flat.Length > 100 ? flat.Cut(100) + "..." : flat;
    }

    private static readonly HashSet<string> Boxes = ["edit", "combobox", "document"];

    /// <summary>
    /// Whether these words stand in a box to type in, and whether they stand anywhere else in the window. Tells a
    /// message that was sent from one that still waits in its box.
    /// </summary>
    public static (bool InBox, bool OnPage) Find(string words, INode root, double seconds)
    {
        var key = Turkish.Bare(words).Cut(28);
        if (key.Length == 0) return (false, false);
        var queue = new Queue<INode>([root]);
        var start = Stopwatch.GetTimestamp();
        bool box = false, page = false;
        for (var visited = 0; queue.Count > 0 && visited < 9000 && Since.Seconds(start) < seconds && !(box && page); visited++)
        {
            var node = queue.Dequeue();
            var own = Turkish.Bare(node.Name + " " + node.Value);
            // A browser's page is a document too, with its address as the value, but nothing is typed into it as a whole.
            var isBox = Boxes.Contains(node.Role) && !(node.Role == "document" && (node.Value.Length == 0 || node.Value.Contains("://")));
            if (isBox)
            {
                if (own.Contains(key) || Turkish.Bare(TextIn(node)).Contains(key)) box = true;
                continue; // What is inside the box is not on the page.
            }
            if (own.Contains(key)) page = true;
            foreach (var child in node.Children) queue.Enqueue(child);
        }
        return (box, page);
    }

    /// <summary>A control's own name, or else the text inside it.</summary>
    public static string TextIn(INode root)
    {
        static string Own(INode n) => (n.Name.Length > 0 ? n.Name : n.Value).Replace("\r", "").Replace('\n', ' ').Trim();
        if (Own(root) is { Length: > 0 } name) return name;
        var stack = new Stack<INode>(root.Children.Reverse());
        var parts = new List<string>();
        var length = 0;
        for (var visited = 0; stack.Count > 0 && visited < 80 && length < 300; visited++)
        {
            var node = stack.Pop();
            if (Own(node) is { Length: > 0 } words) { parts.Add(words); length += words.Length; continue; }
            foreach (var child in node.Children.Reverse()) stack.Push(child);
        }
        return string.Join(' ', parts);
    }

    /// <summary>
    /// What is under a point: the smallest thing there that says something, and the text around it, such as the
    /// message a word belongs to.
    /// </summary>
    public static (Control Control, string Around)? Under(IEnumerable<INode> fromInnermost, Box? window)
    {
        Control? found = null;
        foreach (var node in fromInnermost.Take(9))
        {
            if (node.Role is "window" or "document" || node.Frame is not { } frame) break;
            // A box as big as half the window is the background, not what they point at.
            if (window is { } w && frame.Area > w.Area * 0.5) break;
            var words = TextIn(node);
            if (words.Length == 0) continue;
            if (found is null) found = new Control(node.Role, words.Cut(200), "", frame, false, node.Handle);
            else if (words.Length > found.Label.Length + 3) return (found, words.Cut(300));
        }
        return found is null ? null : (found, "");
    }
}
