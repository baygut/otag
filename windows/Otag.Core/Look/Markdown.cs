using System.Text;
using System.Text.RegularExpressions;

namespace Otag;

/// <summary>The parts of a Markdown text that models really write. Anything it does not know stays plain text.</summary>
public abstract partial record MarkdownBlock
{
    public sealed record Heading(int Level, string Text) : MarkdownBlock;
    public sealed record Paragraph(string Text) : MarkdownBlock;
    public sealed record Item(int Depth, string Mark, string Text) : MarkdownBlock;
    public sealed record Quote(string Text) : MarkdownBlock;
    public sealed record Code(string Text) : MarkdownBlock;
    public sealed record Rule : MarkdownBlock;
    public sealed record Table(IReadOnlyList<string[]> Rows) : MarkdownBlock
    {
        public bool Equals(Table? other) => other is not null && Rows.Count == other.Rows.Count && Rows.Zip(other.Rows).All(p => p.First.SequenceEqual(p.Second));
        public override int GetHashCode() => Rows.Count;
    }

    [GeneratedRegex(@"^#{1,6}\s+")] private static partial Regex HeadingMark();
    [GeneratedRegex(@"^([-*+\u2022]|[0-9]{1,3}[.)])\s+")] private static partial Regex ItemMark();
    [GeneratedRegex(@"^\[[ xX]\]\s+")] private static partial Regex TickMark();
    [GeneratedRegex(@"\*\*[^*\n]+\*\*|`[^`\n]+`|\[[^\]\n]+\]\([^)\n]+\)|(^|\n)\s*(#{1,6}\s|[-*+]\s|>\s|\|.+\||```)")] private static partial Regex AnyMark();

    /// <summary>Whether it is worth showing as more than plain text.</summary>
    public static bool IsIn(string text) => AnyMark().IsMatch(text);

    public static IReadOnlyList<MarkdownBlock> Parse(string text)
    {
        List<MarkdownBlock> blocks = [];
        List<string> open = [];
        List<string>? code = null;
        List<string[]> rows = [];
        void EndParagraph() { if (open.Count > 0) { blocks.Add(new Paragraph(string.Join('\n', open))); open.Clear(); } }
        void EndTable() { if (rows.Count > 0) { blocks.Add(new Table([.. rows])); rows.Clear(); } }
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim(' ', '\t');
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                if (code is not null) { blocks.Add(new Code(string.Join('\n', code))); code = null; }
                else { EndParagraph(); EndTable(); code = []; }
                continue;
            }
            if (code is not null) { code.Add(raw); continue; }
            if (line.StartsWith('|') && line.IndexOf('|', 1) > 0)
            {
                EndParagraph();
                var cells = line.Trim('|').Split('|').Select(c => c.Trim(' ', '\t')).ToArray();
                // The line of dashes under the header only says where the header ends.
                if (!cells.All(c => c.Length > 0 && c.All(x => x is '-' or ':' or ' '))) rows.Add(cells);
                continue;
            }
            EndTable();
            if (line.Length == 0) { EndParagraph(); continue; }
            if (line.Length >= 3 && line[0] is '-' or '*' or '_' && line.Length >= 3 && line.All(c => c == line[0])) { EndParagraph(); blocks.Add(new Rule()); continue; }
            if (HeadingMark().Match(line) is { Success: true } heading)
            {
                EndParagraph();
                blocks.Add(new Heading(heading.Value.Count(c => c == '#'), line[heading.Length..].Trim('#', ' ')));
                continue;
            }
            var depth = Math.Min(3, raw.TakeWhile(c => c is ' ' or '\t').Sum(c => c == '\t' ? 2 : 1) / 2);
            if (ItemMark().Match(line) is { Success: true } item)
            {
                EndParagraph();
                string sign = item.Value.Trim(), rest = line[item.Length..];
                if (char.IsAsciiDigit(sign[0])) blocks.Add(new Item(depth, sign[..^1] + ".", rest));
                else if (TickMark().Match(rest) is { Success: true } box) blocks.Add(new Item(depth, box.Value.Contains('x', StringComparison.OrdinalIgnoreCase) ? "\u2611" : "\u2610", rest[box.Length..]));
                else blocks.Add(new Item(depth, "\u2022", rest));
                continue;
            }
            if (line.StartsWith('>')) { EndParagraph(); blocks.Add(new Quote(line.TrimStart('>', ' '))); continue; }
            // A line that goes on under a list belongs to its last item.
            if (open.Count == 0 && raw.StartsWith(' ') && blocks.LastOrDefault() is Item last) { blocks[^1] = last with { Text = last.Text + " " + line }; continue; }
            open.Add(line);
        }
        // A block that was cut off is still code.
        if (code is not null) blocks.Add(new Code(string.Join('\n', code)));
        EndParagraph();
        EndTable();
        return blocks;
    }

    /// <summary>The start of a text, for places that only give a taste.</summary>
    public static string Taste(string text, int lines)
    {
        var all = text.Split('\n');
        var cut = string.Join('\n', all.Take(lines));
        var most = lines * 90;
        return all.Length > lines || cut.Length > most ? cut.Cut(Math.Min(most, cut.Length)).Trim() + "\u2026" : text;
    }
}

/// <summary>A piece of a line with one look.</summary>
public sealed record MarkdownRun(string Text, bool IsBold = false, bool IsItalic = false, bool IsCode = false, string? Link = null);

public static partial class MarkdownInline
{
    [GeneratedRegex(@"https?://[^\s<>""']+", RegexOptions.IgnoreCase)] private static partial Regex Address();

    /// <summary>Bold, italics, code, links; addresses without brackets become links too.</summary>
    public static IReadOnlyList<MarkdownRun> Parse(string text)
    {
        List<MarkdownRun> runs = [];
        Read(text, new MarkdownRun(""), runs);
        return Join(runs);
    }

    private static void Read(string text, MarkdownRun look, List<MarkdownRun> runs)
    {
        var plain = new StringBuilder();
        void Flush() { if (plain.Length > 0) { AddPlain(plain.ToString(), look, runs); plain.Clear(); } }
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && char.IsAsciiLetterOrDigit(text[i + 1]) == false && text[i + 1] is not (' ' or '\n')) { plain.Append(text[i + 1]); i += 2; continue; }
            if (c == '`' && Run(text, i, '`') is var ticks && text.IndexOf(new string('`', ticks), i + ticks, StringComparison.Ordinal) is var end and > 0)
            {
                Flush();
                runs.Add(look with { Text = text[(i + ticks)..end], IsCode = true });
                i = end + ticks;
                continue;
            }
            if (c == '[' && Link(text, i) is { } link)
            {
                Flush();
                // Only pages of the web: a model's text must not start a program or open a file.
                Read(link.Words, IsWeb(link.Address) ? look with { Link = link.Address } : look, runs);
                i = link.End;
                continue;
            }
            // An address is left alone: its lines and stars belong to it.
            if (c is 'h' or 'H' && (i == 0 || !char.IsLetterOrDigit(text[i - 1])) && Address().Match(text, i) is { Success: true } bare && bare.Index == i) { plain.Append(bare.Value); i += bare.Length; continue; }
            if (c is '*' or '_' && Emphasis(text, i) is { } marked)
            {
                Flush();
                Read(marked.Words, look with { IsBold = look.IsBold || marked.Count >= 2, IsItalic = look.IsItalic || marked.Count is 1 or 3 }, runs);
                i = marked.End;
                continue;
            }
            plain.Append(c);
            i++;
        }
        Flush();
    }

    private static int Run(string text, int at, char c) { var n = 0; while (at + n < text.Length && text[at + n] == c) n++; return n; }

    private static (string Words, string Address, int End)? Link(string text, int at)
    {
        var middle = text.IndexOf("](", at, StringComparison.Ordinal);
        if (middle < 0 || text.IndexOf('\n', at, middle - at) >= 0) return null;
        // An address may have brackets of its own.
        var depth = 1;
        for (var i = middle + 2; i < text.Length && text[i] != '\n'; i++)
        {
            if (text[i] == '(') depth++;
            if (text[i] == ')' && --depth == 0)
            {
                var address = text[(middle + 2)..i].Trim().Split(' ')[0];
                return middle > at + 1 ? (text[(at + 1)..middle], address, i + 1) : null;
            }
        }
        return null;
    }

    public static bool IsWeb(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    private static (string Words, int Count, int End)? Emphasis(string text, int at)
    {
        var sign = text[at];
        var count = Math.Min(3, Run(text, at, sign));
        var from = at + count;
        // "2 * 3" and "a_file_name" are no emphasis.
        if (from >= text.Length || char.IsWhiteSpace(text[from]) || (sign == '_' && at > 0 && char.IsLetterOrDigit(text[at - 1]))) return null;
        var marks = new string(sign, count);
        for (var end = text.IndexOf(marks, from, StringComparison.Ordinal); end > 0; end = text.IndexOf(marks, end + 1, StringComparison.Ordinal))
        {
            var after = end + count;
            if (char.IsWhiteSpace(text[end - 1])) continue;
            if (count < 3 && after < text.Length && text[after] == sign) { end = after; if (end >= text.Length) return null; continue; }
            if (sign == '_' && after < text.Length && char.IsLetterOrDigit(text[after])) continue;
            return (text[from..end], count, after);
        }
        return null;
    }

    private static void AddPlain(string text, MarkdownRun look, List<MarkdownRun> runs)
    {
        if (look.Link is not null) { runs.Add(look with { Text = text }); return; }
        var from = 0;
        foreach (Match found in Address().Matches(text))
        {
            // The full stop after an address ends the sentence.
            var address = found.Value.TrimEnd('.', ',', ';', ':', '!', '?');
            if (address.EndsWith(')') && !address.Contains('(')) address = address.TrimEnd(')');
            if (found.Index > from) runs.Add(look with { Text = text[from..found.Index] });
            runs.Add(look with { Text = address, Link = IsWeb(address) ? address : null });
            from = found.Index + address.Length;
        }
        if (from < text.Length) runs.Add(look with { Text = text[from..] });
    }

    private static List<MarkdownRun> Join(List<MarkdownRun> runs)
    {
        List<MarkdownRun> all = [];
        foreach (var run in runs)
        {
            if (all.Count > 0 && all[^1] with { Text = "" } == run with { Text = "" }) all[^1] = all[^1] with { Text = all[^1].Text + run.Text };
            else all.Add(run);
        }
        return all;
    }
}
