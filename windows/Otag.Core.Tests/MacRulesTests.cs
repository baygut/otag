using System.Text.Json;

namespace Otag.Tests;

/// <summary>
/// Compares the rules with those of the Mac app. Fixtures/mac-rules.json was written by the Swift functions
/// themselves, compiled and run on a list of sentences, texts and paths.
/// </summary>
public class MacRulesTests
{
    private static readonly JsonElement Mac = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mac-rules.json"))).RootElement;

    public static TheoryData<string> Sentences => [.. Mac.GetProperty("words").EnumerateArray().Select(w => w.GetProperty("text").GetString()!)];

    [Theory, MemberData(nameof(Sentences))]
    public void SentencesMeanTheSame(string text)
    {
        var mac = Mac.GetProperty("words").EnumerateArray().First(w => w.GetProperty("text").GetString() == text);
        bool? verdict = mac.GetProperty("verdict").ValueKind == JsonValueKind.Null ? null : mac.GetProperty("verdict").GetBoolean();
        // The Mac rule lowercases the English I to a Turkish ı and so misses this one. Here it counts.
        if (text == "I approve") verdict = true;
        Assert.Equal(verdict, Verdict.Of(text));
        Assert.Equal(mac.GetProperty("agrees").GetBoolean(), Verdict.Agrees(text));
        Assert.Equal(mac.GetProperty("stop").GetBoolean(), Spoken.IsStop(text));
        Assert.Equal(mac.GetProperty("camera").GetBoolean(), CameraWords.IsMeant(text));
        Assert.Equal(mac.GetProperty("pointer").GetBoolean(), CameraWords.NamesPointer(text));
        Assert.Equal(mac.GetProperty("points").GetBoolean(), Spoken.Points(text));
        Assert.Equal(mac.GetProperty("glide").GetString(), GlideWords.RequestIn(text) is { } r ? $"{(r.Up ? "up" : "down")} {(int)r.Speed}" : null);
        Assert.Equal(mac.GetProperty("word").GetString(), GlideWords.EndingIn(text)?.ToString().ToLowerInvariant());
        Assert.Equal(mac.GetProperty("sent").GetBoolean(), Agent.ClaimsSent(text));
    }

    public static TheoryData<int> Texts => [.. Enumerable.Range(0, Mac.GetProperty("markdown").GetArrayLength())];

    [Theory, MemberData(nameof(Texts))]
    public void MarkdownIsReadTheSame(int i)
    {
        var mac = Mac.GetProperty("markdown")[i];
        var text = mac.GetProperty("text").GetString()!;
        Assert.Equal(mac.GetProperty("isIn").GetBoolean(), MarkdownBlock.IsIn(text));
        var blocks = MarkdownBlock.Parse(text);
        Assert.Equal(mac.GetProperty("blocks").EnumerateArray().Select(b => b.EnumerateArray().Select(Plain)), blocks.Select(Parts));
        var paragraphs = blocks.OfType<MarkdownBlock.Paragraph>().Select(p => MarkdownInline.Parse(p.Text)).ToList();
        var expected = mac.GetProperty("runs").EnumerateArray().ToList();
        Assert.Equal(expected.Count, paragraphs.Count);
        for (var p = 0; p < expected.Count; p++)
            Assert.Equal(Joined(expected[p].EnumerateArray().Select(r => new MarkdownRun(r[0].GetString()!, r[1].GetBoolean(), r[2].GetBoolean(), r[3].GetBoolean(),
                // A link that is no web page is never made here; its words are plain then.
                r[4].GetString() is { Length: > 0 } link && link.StartsWith("http") ? link : null))), Joined(paragraphs[p]));
    }

    private static List<MarkdownRun> Joined(IEnumerable<MarkdownRun> runs) => runs.Aggregate(new List<MarkdownRun>(), (all, run) =>
    {
        if (all.Count > 0 && all[^1] with { Text = "" } == run with { Text = "" }) all[^1] = run with { Text = all[^1].Text + run.Text }; else all.Add(run);
        return all;
    });

    private static string Plain(JsonElement e) => e.ValueKind == JsonValueKind.Array ? string.Join('/', e.EnumerateArray().Select(r => string.Join(',', r.EnumerateArray().Select(c => c.GetString())))) : e.ToString();

    private static IEnumerable<string> Parts(MarkdownBlock block) => block switch
    {
        MarkdownBlock.Heading(var l, var t) => ["heading", $"{l}", t],
        MarkdownBlock.Paragraph(var t) => ["paragraph", t],
        MarkdownBlock.Item(var d, var m, var t) => ["item", $"{d}", m, t],
        MarkdownBlock.Quote(var t) => ["quote", t],
        MarkdownBlock.Code(var t) => ["code", t],
        MarkdownBlock.Table(var rows) => ["table", string.Join('/', rows.Select(r => string.Join(',', r)))],
        _ => ["rule"],
    };

    public static TheoryData<int> Paths => [.. Enumerable.Range(0, Mac.GetProperty("paths").GetArrayLength())];

    [Theory, MemberData(nameof(Paths))]
    public void PathsHaveTheSameShape(int i)
    {
        var mac = Mac.GetProperty("paths")[i];
        var path = mac.GetProperty("path").GetString()!;
        var lines = SvgPath.Parse(path, 1);
        // A lone starting point draws nothing on either side.
        if (!mac.GetProperty("ok").GetBoolean() || path == "M 0 0") { Assert.Null(lines); return; }
        Assert.NotNull(lines);
        var box = Hand.Bounds(lines);
        var expected = mac.GetProperty("box").EnumerateArray().Select(v => v.GetDouble()).ToArray();
        foreach (var (a, b) in expected.Zip([box.X, box.Y, box.W, box.H])) Assert.InRange(b, a - 0.6, a + 0.6);
        var end = mac.GetProperty("end").EnumerateArray().Select(v => v.GetDouble()).ToArray();
        Assert.InRange(lines[^1].Points[^1].To(new(end[0], end[1])), 0, 0.01);
    }
}
