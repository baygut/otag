namespace Otag.Tests;

public class ScreenTests
{
    private sealed class Node(string role, string name, Box frame, params Node[] children) : INode
    {
        public string Role => role;
        public string Name => name;
        public string Value { get; init; } = "";
        public string Help { get; init; } = "";
        public Box? Frame => frame;
        public bool IsFocused { get; init; }
        public bool IsOffscreen { get; init; }
        public object? Handle => this;
        public int Asked { get; private set; }
        public IEnumerable<INode> Children { get { Asked++; return children; } }
    }

    private static readonly Box Window = new(0, 0, 1000, 800);
    private static readonly Box Small = new(10, 10, 50, 20);

    [Fact]
    public void ReadsTheToolbarBeforeALongList()
    {
        var rows = Enumerable.Range(0, 500).Select(i => new Node("listitem", $"Satır {i}", Small)).ToArray();
        var root = new Node("window", "Uygulama", Window, new Node("pane", "", Window, new Node("list", "", Window, rows)), new Node("button", "Kaydet", Small));
        var all = ScreenReader.Walk(root, Window, 5);
        Assert.Equal(ScreenReader.Most, all.Count);
        Assert.Equal("Kaydet", all[0].Label);
    }

    [Fact]
    public void SkipsWhatCannotBeSeenOrSaysNothing()
    {
        var hidden = new Node("pane", "", new(0, 5000, 100, 100), new Node("button", "Aşağıda", Small));
        var root = new Node("window", "", Window, hidden, new Node("button", "", Small), new Node("edit", "", Small), new Node("button", "Gizli", Small) { IsOffscreen = true },
            new Node("button", "Aç", Small, new Node("text", "Aç", Small)), new Node("image", "", Small) { Help = "Logo" });
        Assert.Equal(["edit:", "button:Aç", "image:Logo"], ScreenReader.Walk(root, Window, 5).Select(c => $"{c.Role}:{c.Label}"));
        Assert.Equal(0, hidden.Asked);
    }

    [Fact]
    public void ARowAndItsTextAreSaidOnce()
    {
        var root = new Node("window", "", Window, new Node("listitem", "Ali", new(0, 0, 200, 40), new Node("text", "Ali", Small), new Node("text", "2 mesaj", Small)), new Node("text", "Ali", new(500, 500, 40, 20)));
        Assert.Equal(["listitem Ali", "text Ali", "text 2 mesaj"], ScreenReader.Walk(root, Window, 5).Select(c => $"{c.Role} {c.Label}"));
    }

    [Fact]
    public void TextFormIsTheOneTheModelKnows()
    {
        var shot = new Snapshot(new(1, 2, "Teams"), "Sohbet", [new("edit", "Mesaj", "selam", Small, true), new("button", "Gönder", "", Small, false)], 3);
        Assert.Equal("App: Teams\nWindow: Sohbet\n[0] edit \"Mesaj\" = \"selam\" (focused)\n[1] button \"Gönder\"\n", shot.Text);
    }

    [Fact]
    public void FindsWhetherAMessageLeftItsBox()
    {
        var page = new Node("document", "Teams", Window, new Node("text", "Toplantı 10'da, görüşürüz!", Small), new Node("edit", "Mesaj", Small) { Value = "" }) { Value = "https://teams.example.com" };
        Assert.Equal((false, true), ScreenReader.Find("toplantı 10'da görüşürüz", new Node("window", "", Window, page), 5));
        var waiting = new Node("window", "", Window, new Node("edit", "Mesaj", Small, new Node("text", "toplantı 10'da", Small)) { Value = "" });
        Assert.Equal((true, false), ScreenReader.Find("Toplantı 10'da", new Node("window", "", Window, new Node("edit", "", Small) { Value = "Toplantı 10'da" }), 5));
        Assert.Equal((false, false), ScreenReader.Find("başka", waiting, 5));
        Assert.Equal((false, false), ScreenReader.Find("...", waiting, 5));
    }

    [Fact]
    public void SaysWhatIsUnderThePointer()
    {
        var word = new Node("text", "fatura", Small);
        var row = new Node("group", "", new(0, 0, 300, 60), word, new Node("text", "dün, Ali gönderdi", Small));
        var found = ScreenReader.Under([word, row, new Node("pane", "her şey", Window)], Window)!.Value;
        Assert.Equal("fatura", found.Control.Label);
        Assert.Equal("fatura dün, Ali gönderdi", found.Around);
        Assert.Null(ScreenReader.Under([new Node("pane", "arka plan", Window)], Window));
    }

    [Fact]
    public void ShortNamesFindApps()
    {
        var apps = new FakeApps("Google Chrome", "Microsoft Teams", "Microsoft Teams (work or school)", "Microsoft Edge", "Word", "Visual Studio Code", "Visual Studio", "Excel", "İşler");
        Assert.Equal("Google Chrome", apps.Full("chrome"));
        Assert.Equal("Microsoft Teams", apps.Full("Teams"));
        Assert.Equal("Word", apps.Full("WORD"));
        Assert.Equal("Visual Studio", apps.Full("visual studio"));
        Assert.Equal("microsoft", apps.Full("microsoft"));
        Assert.Equal("Figma", apps.Full("Figma"));
        Assert.Equal("İşler", apps.Full("işler"));
    }
}
