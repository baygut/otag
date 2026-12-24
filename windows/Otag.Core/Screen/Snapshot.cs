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
    INode? Parent { get; }
}

/// <summary>Turns the tree of a window into the list that is sent to the model.</summary>
public static class ScreenReader
{
    public const int Most = 300, MostVisited = 4000;

    private static readonly HashSet<string> Actionable =
    [
        "button", "edit", "document", "hyperlink", "checkbox", "radiobutton", "splitbutton", "combobox", "slider", "spinner", "tabitem", "menuitem",
        "listitem", "treeitem", "dataitem", "headeritem", "image",
    ];
    private static readonly HashSet<string> Readable = ["text", "header", "statusbar"];
    /// <summary>What is inside these only says their name again. Skipping it saves a call to the app for each.</summary>
    private static readonly HashSet<string> Closed = ["button", "hyperlink", "checkbox", "radiobutton", "slider", "text", "image", "edit", "scrollbar", "thumb", "separator", "progressbar"];

    /// <summary>
    /// Breadth first, so a huge list deep in the window cannot starve the toolbar. Each thing is listed once: web pages
    /// say it again inside a button or a heading, and some apps give the same control by two ways. A calendar did that
    /// for so many days that its events no longer fitted into the list.
    /// </summary>
    public static List<Control> Walk(INode root, Box? window, double seconds)
    {
        var found = new List<Control>();
        var known = new HashSet<(string, string, string, Box)>();
        // Each with the name and the role of what it is in.
        var queue = new Queue<(INode Node, string Within, string WithinRole)>([(root, "", "")]);
        var start = Stopwatch.GetTimestamp();
        for (var visited = 0; queue.Count > 0 && visited < MostVisited && found.Count < Most && Since.Seconds(start) < seconds; visited++)
        {
            var (node, within, withinRole) = queue.Dequeue();
            var frame = node.Frame;
            // Whole branches that are scrolled out of the window are skipped.
            if (frame is { IsEmpty: false } f && window is { } w && !f.Touches(w)) continue;
            string role = node.Role, name = Short(node.Name), value = Short(node.Value);
            var label = name.Length > 0 ? name : Short(node.Help);
            var own = label.Length > 0 ? label : value;
            var isBox = role is "edit" or "document";
            var takes = frame is { W: > 1, H: > 1 } && !node.IsOffscreen && (Actionable.Contains(role) || Readable.Contains(role)) && (own.Length > 0 || isBox)
                // A web page is one document as large as the window: its text is in its parts.
                && !(role == "document" && !node.IsFocused && value.Length == 0);
            // The same thing once more, inside of itself.
            if (takes && within.Length > 0 && !isBox)
            {
                var isRead = Readable.Contains(role);
                if ((own == within && (isRead || role == withinRole)) || (isRead && own.Length > 3 && within.Contains(own, StringComparison.Ordinal))) takes = false;
            }
            if (!(Closed.Contains(role) && name.Length > 0))
                // The title of a page is no reason to leave out its words.
                foreach (var child in node.Children) queue.Enqueue(takes && role != "document" ? (child, own, role) : (child, within, withinRole));
            if (takes && known.Add((role, label, value, frame!.Value))) found.Add(new Control(role, label, value, frame.Value, node.IsFocused, node.Handle));
        }
        return found;
    }

    /// <summary>Smaller than this cannot be meant by a hand.</summary>
    private const double Tiny = 6;

    /// <summary>
    /// Where something can be taken hold of or dropped on. Pages keep texts for screen readers in boxes of one or two
    /// pixels, on the line between two fields; what they name is the field around them.
    /// </summary>
    public static Box Place(Box frame, INode? node)
    {
        var own = frame;
        for (var i = 0; i < 5; i++)
        {
            if (own.W >= Tiny && own.H >= Tiny) return own;
            if (node?.Parent is not { Frame: { } around } parent) break;
            if (around.W >= Tiny && around.H >= Tiny)
            {
                // From here to where the next one in the row begins.
                var next = parent.Children.Select(c => c.Frame).OfType<Box>().Select(c => c.X).Where(x => x > own.X + Tiny).DefaultIfEmpty(around.Right).Min();
                var left = Math.Max(around.X, own.X);
                return new(left, around.Y, Math.Max(Tiny, Math.Min(next, around.Right) - left), around.H);
            }
            (node, own) = (parent, around);
        }
        return frame;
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
