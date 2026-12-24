namespace Otag;

/// <summary>Things Otag puts on the screen for the user to use: text to copy, a list to tick, options, a table, a timer.</summary>
public sealed record Card(Card.Kinds Kind, string Title, string Body)
{
    public enum Kinds { Text, List, Choices, Table, Timer }

    public Guid Id { get; } = Guid.NewGuid();

    public IReadOnlyList<string> Lines { get; } = [.. Body.Split('\n').Select(l => l.Trim(' ', '-', '\u2022', '*', '\r')).Where(l => l.Length > 0)];

    /// <summary>For a table: the cells of each line.</summary>
    public IReadOnlyList<string[]> Rows => [.. Lines.Select(l => l.Split('|').Select(c => c.Trim()).ToArray())];

    /// <summary>For a timer.</summary>
    public int Seconds => int.TryParse(new string([.. Body.Where(char.IsAsciiDigit)]), out var s) ? Math.Clamp(s, 1, 24 * 3600) : 60;

    public static Kinds? KindOf(string word) => word.ToLowerInvariant() switch
    {
        "text" => Kinds.Text, "list" => Kinds.List, "choices" => Kinds.Choices, "table" => Kinds.Table, "timer" => Kinds.Timer, _ => null,
    };
}
