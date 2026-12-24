namespace Otag;

/// <summary>A key with the keys held down while it is pressed, as Windows' own key numbers.</summary>
/// <param name="Sign">Set for a sign such as "/": which key it is on depends on the keyboard's language.</param>
public sealed record KeyStroke(IReadOnlyList<ushort> Held, ushort Key, char Sign = '\0')
{
    public const ushort Ctrl = 0x11, Shift = 0x10, Alt = 0x12, Win = 0x5B;

    private static readonly Dictionary<string, ushort> Named = new()
    {
        ["return"] = 0x0D, ["enter"] = 0x0D, ["tab"] = 0x09, ["space"] = 0x20, ["backspace"] = 0x08, ["delete"] = 0x2E, ["del"] = 0x2E, ["insert"] = 0x2D, ["ins"] = 0x2D,
        ["escape"] = 0x1B, ["esc"] = 0x1B, ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pgup"] = 0x21, ["pagedown"] = 0x22, ["pgdn"] = 0x22,
        ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28, ["printscreen"] = 0x2C, ["prtsc"] = 0x2C, ["menu"] = 0x5D, ["apps"] = 0x5D, ["capslock"] = 0x14,
        ["volumeup"] = 0xAF, ["volumedown"] = 0xAE, ["volumemute"] = 0xAD, ["mute"] = 0xAD, ["playpause"] = 0xB3, ["nexttrack"] = 0xB0, ["prevtrack"] = 0xB1,
    };

    /// <summary>Keys on the grey blocks, which need a mark of their own.</summary>
    private static readonly HashSet<ushort> Grey = [0x2E, 0x2D, 0x24, 0x23, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28, 0x2C, 0x5B, 0x5D, 0xAF, 0xAE, 0xAD, 0xB3, 0xB0, 0xB1];
    public static bool IsGrey(ushort key) => Grey.Contains(key);

    /// <summary>"ctrl+shift+t", "enter", "alt+f4". Null when it is no key.</summary>
    public static KeyStroke? Parse(string combination)
    {
        var text = combination.Trim().ToLowerInvariant();
        if (text.Length == 0) return null;
        List<string> parts = [.. text.EndsWith('+') ? text[..^1].TrimEnd('+').Split('+', StringSplitOptions.RemoveEmptyEntries) : text.Split('+')];
        if (text.EndsWith('+')) parts.Add("+");
        List<ushort> held = [];
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i].Trim();
            ushort? modifier = part switch
            {
                // A model that has seen many Macs may still write cmd.
                "ctrl" or "control" or "cmd" or "command" => Ctrl,
                "shift" => Shift, "alt" or "option" or "opt" => Alt, "win" or "windows" or "super" or "meta" => Win, _ => null,
            };
            var isLast = i == parts.Count - 1;
            if (modifier is { } m)
            {
                // "win" alone opens the Start menu.
                if (isLast) return new(held, m);
                if (!held.Contains(m)) held.Add(m);
                continue;
            }
            if (!isLast) return null;
            if (Named.TryGetValue(part.Replace(" ", "").Replace("_", ""), out var key)) return new(held, key);
            if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0])) return new(held, char.ToUpperInvariant(part[0]));
            if (part.Length is 2 or 3 && part[0] == 'f' && int.TryParse(part.AsSpan(1), out var f) && f is >= 1 and <= 24) return new(held, (ushort)(0x6F + f));
            if (part.Length == 1) return new(held, 0, part[0]);
        }
        return null;
    }
}
