namespace Otag.Tests;

public class MotionTests
{
    [Fact]
    public void TheOrbIsPulledToACornerAndComesToRest()
    {
        var carry = new Carry("Top");
        carry.Fit(1600, 900, 60);
        Assert.Equal(new Spot(800, 40), carry.Home);
        Assert.False(carry.Step(0.016));
        carry.Lift(new(805, 45));
        double longest = 0;
        for (var i = 0; i < 60; i++) { carry.Move(new(805 - i * 12, 45 + i * 13)); carry.Step(0.016); longest = Math.Max(longest, carry.Stretch); }
        Assert.True(longest > 0.05, $"it does not stretch: {longest}");
        carry.Move(new(60, 830));
        Assert.Equal(Carry.Place.BottomLeft, carry.Near);
        carry.Drop();
        Assert.Equal("BottomLeft", carry.Kept);
        Assert.Equal(carry.SpotOf(Carry.Place.BottomLeft), carry.Home);
        var frames = 0;
        while (carry.Step(0.016)) Assert.True(++frames < 400, "it never comes to rest");
        Assert.Equal(carry.Home, carry.At);
        Assert.Equal(0, carry.Stretch);
    }

    [Fact]
    public void AFreePlaceIsKeptAsAPartOfTheScreen()
    {
        var carry = new Carry("Top");
        carry.Fit(1600, 900, 60);
        carry.Lift(carry.At);
        carry.Move(new(500, 450));
        carry.Drop();
        Assert.Equal("0.3125,0.5000", carry.Kept);
        var other = new Carry(carry.Kept);
        other.Fit(800, 600, 60);
        Assert.Equal(new Spot(250, 300), other.Home);
        // Never outside, whatever is kept.
        var wild = new Carry("7,-3");
        wild.Fit(800, 600, 60);
        Assert.Equal(new Spot(764, 36), wild.Home);
        Assert.Equal(Carry.Place.Top.ToString(), new Carry("rubbish").Kept == "rubbish" ? "Top" : "");
    }

    [Fact]
    public void LightsFollowTheMood()
    {
        var orb = new OrbMotion();
        double now = 0;
        void Run(Mood mood, double seconds, double loud = 0) { for (var end = now + seconds; now < end; now += 0.016) orb.Step(now, mood, loud, [loud, loud, loud, loud, loud]); }
        Run(Mood.Idle, 2);
        Assert.Equal(1, orb.Lights.Count(l => l.Shine > 0.5));
        Run(Mood.Idle, 1, 0.8);
        Assert.Equal(5, orb.Lights.Count(l => l.Shine > 0.5));
        Run(Mood.Muted, 5);
        Assert.True(orb.IsAsleep);
        Assert.InRange(orb.Color, 0.17, 0.2);
        Run(Mood.Problem, 2);
        var edge = orb.Stops(1)[2];
        Assert.True(edge.R > edge.G * 2, "a problem is red");
        Assert.Equal(0, orb.Stops(1)[4].A);
    }

    [Fact]
    public void PageFlowsAndStops()
    {
        var main = new ManualMain();
        var pc = new FakeDesktop { Mouse = new(500, 400) };
        var reasons = new List<Glider.Reason>();
        var glider = new Glider(main, pc) { OnEnd = reasons.Add };
        void Run(double seconds) { for (var i = 0; i < seconds * 60; i++) { main.Pass(1 / 60.0); glider.Tick(1 / 60.0); } }
        glider.Start(new(false), new(0, 0, 1000, 800));
        Run(2);
        // About 280 points a second, a little less while it starts, 1.2 units to a point.
        Assert.InRange(pc.Wheeled, -672, -480);
        var before = pc.Wheeled;
        glider.Apply(GlideWords.Word.Faster);
        glider.Apply(GlideWords.Word.Faster); // The same word, reported again.
        Run(2);
        Assert.InRange(pc.Wheeled - before, -1210, -1000);
        glider.Apply(GlideWords.Word.Up);
        Run(2);
        Assert.True(pc.Wheels[^1] > 0);
        Assert.True(glider.IsOn);
        glider.Apply(GlideWords.Word.Stop);
        Run(1.5);
        Assert.False(glider.IsOn);
        Assert.True(glider.JustEnded);
        Assert.Equal([Glider.Reason.Asked], reasons);
        Assert.DoesNotContain(pc.Done, d => d.StartsWith("mouse"));
    }

    [Fact]
    public void AMouseElsewhereIsBorrowedAndGivenBack()
    {
        var main = new ManualMain();
        var pc = new FakeDesktop { Mouse = new(1500, 20) };
        var glider = new Glider(main, pc);
        glider.Start(new(true, GlideWords.Fast), new(0, 0, 1000, 800));
        Assert.Equal(new Spot(500, 496), pc.Mouse);
        glider.Tick(0.016);
        Assert.True(glider.IsOn);
        glider.Stop(Glider.Reason.User);
        Assert.Equal(new Spot(1500, 20), pc.Mouse);
        // The user takes the mouse away: it stops and leaves the mouse alone.
        glider.Start(new(true), new(0, 0, 1000, 800));
        pc.Mouse = new(1200, 700);
        glider.Tick(0.016);
        Assert.False(glider.IsOn);
        Assert.Equal(new Spot(1200, 700), pc.Mouse);
    }

    [Fact]
    public void KnowsTheEndOfThePage()
    {
        var main = new ManualMain();
        var reasons = new List<Glider.Reason>();
        var pc = new FakeDesktop();
        var glider = new Glider(main, pc) { OnEnd = reasons.Add };
        Dictionary<string, Spot> At(double y) => new() { ["a"] = new(1, y), ["b"] = new(1, 50), ["c"] = new(1, y + 90) };
        glider.Start(new(false), new(0, 0, 1000, 800));
        foreach (var y in (double[])[500, 300, 100, 100]) glider.Compare(At(y));
        Assert.True(glider.IsOn);
        main.Pass(6);
        glider.Compare(At(100));
        Assert.Equal([Glider.Reason.End], reasons);

        // Nothing moves from the start: an older app. Whole notches are tried first.
        glider.Start(new(false), new(0, 0, 1000, 800));
        for (var i = 0; i < 3; i++) glider.Compare(At(100));
        Assert.True(glider.IsOn);
        pc.Wheels.Clear();
        for (var i = 0; i < 120; i++) glider.Tick(1 / 60.0);
        Assert.All(pc.Wheels, w => Assert.Equal(0, w % 120));
        Assert.NotEmpty(pc.Wheels);
        for (var i = 0; i < 2; i++) glider.Compare(At(100));
        main.Pass(6);
        glider.Compare(At(100));
        glider.Compare(At(100));
        Assert.False(glider.IsOn);
    }

    [Fact]
    public void HudShowsAndRests()
    {
        var main = new ManualMain();
        var hud = new HudState(main);
        hud.SetResting(Mood.Idle);
        hud.Working("Tıklıyorum");
        Assert.Equal((Mood.Working, "Tıklıyorum"), (hud.Mood, hud.Step));
        hud.Say("Bitti");
        Assert.Equal((Mood.Idle, "Bitti", ""), (hud.Mood, hud.Text, hud.Step));
        main.Pass(4);
        Assert.Equal("Bitti", hud.Text);
        main.Pass(3);
        Assert.Equal("", hud.Text);
        for (var i = 0; i < 5; i++) hud.Show(new Card(Card.Kinds.Text, $"{i}", "x"));
        Assert.Equal(["4", "3", "2"], hud.Cards.Select(c => c.Title));
        hud.Close(hud.Cards[1].Id);
        Assert.Equal(["4", "2"], hud.Cards.Select(c => c.Title));
    }

    [Fact]
    public void DrawingsWaitForThePenAndFillTheirSheet()
    {
        var turn = new PenTurn();
        Assert.Equal((10, 1), turn.Take(10, 1));
        Assert.Equal(10.85, turn.Take(10, 1).Start, 3);
        for (var i = 0; i < 5; i++) turn.Take(10, 1);
        Assert.Equal(0.45, turn.Take(10, 1).Length, 3);

        var screen = new Box(0, 0, 1920, 1040);
        var sheet = Sheet.Place("topright", "small", screen, null);
        Assert.Equal(360, sheet.Frame.W);
        Assert.Equal(1896, sheet.Frame.Right);
        Assert.Equal(20, sheet.Frame.Y);
        Assert.Equal(new Box(460, 100, 80, 80), Sheet.Place("on", "3", screen, new(400, 120, 200, 40)).Frame);
        var (hatch, width) = Hand.Hatch(new(100, 100, 200, 100));
        Assert.InRange(width, 1.3, 3.4);
        Assert.InRange(Hand.Bounds([hatch]).H, 100, 110);
        foreach (var kind in Enum.GetValues<MarkKind>())
        {
            var (lines, _) = Hand.Mark(kind, new(300, 300, 120, 30), screen);
            Assert.All(lines, l => Assert.True(l.Length > 10));
            var wavy = new Hand(new Random(1)).Waver(lines, 2, 1);
            Assert.All(wavy[0].Points.Zip(lines[0].Points), p => Assert.InRange(p.First.To(p.Second), 0, 6));
        }
    }
}
