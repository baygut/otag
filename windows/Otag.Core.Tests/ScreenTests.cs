namespace Otag.Tests;

public class ScreenTests
{
    private sealed class Node : INode
    {
        private readonly string role, name;
        private readonly Box frame;
        private readonly Node[] children;

        public Node(string role, string name, Box frame, params Node[] children)
        {
            (this.role, this.name, this.frame, this.children) = (role, name, frame, children);
            foreach (var child in children) child.Parent = this;
        }

        public INode? Parent { get; private set; }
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
    public void ACalendarFitsIntoTheList()
    {
        // Thirty-five days, each with its name four times over and three events, by row and once more by column.
        var days = Enumerable.Range(0, 35).Select(d =>
        {
            var cell = new Box(d % 7 * 140, d / 7 * 150, 140, 150);
            var name = $"{d + 1} Aralık Salı, 3 etkinlik";
            var events = Enumerable.Range(0, 3).Select(e => new Node("button", $"10:0{e}, Toplantı {d}.{e}", new(cell.X, cell.Y + 30 + e * 30, 130, 24), new Node("text", $"Toplantı {d}.{e}", new(cell.X, cell.Y + 30 + e * 30, 90, 20))));
            return new Node("dataitem", name, cell, [new Node("header", name, new(cell.X, cell.Y, 140, 20), new Node("text", name, new(cell.X, cell.Y, 100, 18))), new Node("text", "Aralık Salı", new(cell.X, cell.Y, 60, 18)), .. events]);
        }).ToArray();
        var byColumn = days.Select(d => new Node("dataitem", d.Name, d.Frame!.Value)).ToArray();
        var root = new Node("window", "", Window, new Node("document", "Aralık Salı Takvimi", Window, new Node("table", "", Window, days), new Node("table", "", Window, byColumn), new Node("text", "Takvimi", Small)) { Value = "https://calendar.example.com" });
        var all = ScreenReader.Walk(root, Window, 5);
        Assert.Equal(35, all.Count(c => c.Role == "dataitem"));
        Assert.Equal(105, all.Count(c => c.Role == "button"));
        // The page itself, and a text of its own that happens to stand in its title.
        Assert.Equal(["document", "text"], all.Where(c => c.Role is not ("dataitem" or "button")).Select(c => c.Role));
    }

    [Fact]
    public void WordsOfTheirOwnStay()
    {
        var root = new Node("window", "", Window, new Node("listitem", "Ali Veli", new(0, 0, 300, 60), new Node("text", "Ali", new(0, 0, 20, 10)), new Node("text", "Veli", new(20, 0, 20, 10)), new Node("text", "Yarın görüşelim", Small), new Node("button", "Ali Veli", new(200, 0, 40, 20)), new Node("edit", "Ali Veli", new(0, 30, 90, 20))));
        // Three letters are too few to say that it is the same; a button and a box with the name of the row do something else.
        Assert.Equal(["listitem Ali Veli", "text Ali", "text Yarın görüşelim", "button Ali Veli", "edit Ali Veli"], ScreenReader.Walk(root, Window, 5).Select(c => $"{c.Role} {c.Label}"));
    }

    [Fact]
    public void ATinyLabelStandsForTheFieldAroundIt()
    {
        // Labels of two pixels on the lines between the days of a week.
        var labels = Enumerable.Range(0, 7).Select(d => new Node("text", $"gün {d}", new(100 + d * 140, 200, 2, 2))).ToArray();
        var row = new Node("group", "", new(100, 200, 980, 150), labels);
        Assert.Equal(new Box(240, 200, 140, 150), ScreenReader.Place(labels[1].Frame!.Value, labels[1]));
        Assert.Equal(new Box(940, 200, 140, 150), ScreenReader.Place(labels[6].Frame!.Value, labels[6])); // To the end of the row.
        Assert.Equal(row.Frame, ScreenReader.Place(row.Frame!.Value, row));

        // The label is alone in a cell of one pixel, and only the row above has a size.
        var label = new Node("text", "Salı", new(380, 500, 1, 1));
        var cells = new[] { new Node("dataitem", "", new(240, 500, 1, 120)), new Node("dataitem", "", new(380, 500, 1, 120), label), new Node("dataitem", "", new(520, 500, 1, 120)) };
        _ = new Node("group", "", new(100, 500, 980, 120), cells);
        Assert.Equal(new Box(380, 500, 140, 120), ScreenReader.Place(label.Frame!.Value, label));

        // Nothing around it has a size, or nothing is known about it.
        Assert.Equal(new Box(5, 5, 1, 1), ScreenReader.Place(new(5, 5, 1, 1), new Node("text", "x", new(5, 5, 1, 1))));
        Assert.Equal(new Box(5, 5, 1, 1), ScreenReader.Place(new(5, 5, 1, 1), null));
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
