namespace Otag.Tests;

public class AgentTests
{
    private readonly FakeDesktop desktop = new();
    private readonly FakeInk ink = new();
    private readonly Host host;

    public AgentTests() { Texts.Language = "tr"; host = new Host(ink); }

    private sealed class Host(FakeInk ink) : IAgentHost
    {
        public List<string> Done { get; } = [];
        public Queue<CameraLook> Looks { get; } = new();
        public void Step(string words) => Done.Add($"step {words}");
        public string JobsNow => "";
        public void BeginJob(string title, string instructions, bool lookup) => Done.Add($"{(lookup ? "check" : "job")} {title}|{instructions}");
        public void TellJob(int id, string text) => Done.Add($"tell {id} {text}");
        public void StopJob(int id) => Done.Add($"stopjob {id}");
        public void ShowJobs(bool on) => Done.Add($"jobs {on}");
        public void ShowCard(Card card) => Done.Add($"card {card.Kind} {card.Title}|{card.Body}");
        public void CloseCards() => Done.Add("closecards");
        public void Save(string title, string text) => Done.Add($"save {title}|{text}");
        public void SaveDrawing(string title) => Done.Add($"savedrawing {title}");
        public void Remember(string name, string meaning) => Done.Add($"remember {name}|{meaning}");
        public void Forget(string name) => Done.Add($"forget {name}");
        public void ShowHome() => Done.Add("home");
        public void Glide(GlideWords.Request request, Box place) => Done.Add($"glide {request.Up} {request.Speed} {place.W}x{place.H}");
        public (string Title, byte[] Png)? Drawing(string title) => title == "yok" ? null : ("Ağaç", [7]);
        public string? Export(string title, byte[] png) { Done.Add($"export {title}"); return null; }
        public CameraLook Look(string hint) { Done.Add($"look {hint}"); return Looks.Count > 0 ? Looks.Dequeue() : CameraLook.Of([1]); }
        public void CloseCamera() => Done.Add("closecamera");
        public T Draw<T>(Func<IInk, T> action) => action(ink);
    }

    private (Outcome, ScriptBrain) Run(string task, params string[] replies)
    {
        var brain = new ScriptBrain(replies);
        return (new Agent(brain, desktop, host).Run(task, true), brain);
    }

    [Fact]
    public void RunsEachCommandAndAnswers()
    {
        var (outcome, brain) = Run("gönder düğmesine bas ve bir şeyler yaz", "click 0\nset 1 merhaba dünya\ntype a\\nb\npress ctrl+t\nwait 1\ndone Tamam\\n- bir");
        Assert.Equal(new(Outcome.Kinds.Answer, "Tamam\n- bir"), outcome);
        Assert.Equal(["press Gönder", "set Mesaj=merhaba dünya", "type a", "keys enter", "type b", "keys ctrl+t"], desktop.Done);
        Assert.Contains("[1] edit \"Mesaj\" (focused)", brain.Sent[0].Text);
        Assert.StartsWith("Heard: gönder düğmesine bas", brain.Sent[0].Text);
        Assert.Contains("step Tıklıyorum: Gönder", host.Done);
    }

    [Fact]
    public void AFailedCommandStopsTheRestAndIsTold()
    {
        var (_, brain) = Run("üçüncüye bas", "click 9\nclick 0", "done Olmadı");
        Assert.Empty(desktop.Done);
        Assert.Contains("Your last command failed: no control 9. Later ones were skipped.", brain.Sent[1].Text);
        Assert.Contains("Screen now:", brain.Sent[1].Text);
    }

    [Fact]
    public void KeysNeverGoToAnotherAppThanPlanned()
    {
        var brain = new ScriptBrain("type gizli", "done Tamam");
        brain.Answer = text => { if (brain.Sent.Count == 1) desktop.Now = new(5, 99, "Notepad"); return null; };
        new Agent(brain, desktop, host).Run("yaz", true);
        Assert.DoesNotContain(desktop.Done, d => d.StartsWith("type"));
        Assert.Contains("Notepad is in front now", brain.Sent[1].Text);
    }

    [Fact]
    public void PicturesGiveScreenPlaces()
    {
        var (_, brain) = Run("resme bak", "see", "clickxy 100 50\ndrag 0 to 200,=\ndrawxy circle 10 20 30 40 Burası\ndone Tamam");
        Assert.Equal([1, 2, 3], brain.Sent[1].Jpeg);
        Assert.Equal(["click 200,100 Left 1", "drag 120,110 400,110"], desktop.Done);
        Assert.Contains("Circle 20,40,60,80 Burası", ink.Done);
    }

    [Fact]
    public void HandsAndPensGoToTheFieldBehindATinyLabel()
    {
        desktop.Controls = [new("button", "10:00, Toplantı", "", new(100, 300, 120, 24), false), new("text", "24 Aralık", "", new(380, 200, 2, 2), false)];
        desktop.Places = c => c.Frame.W < 6 ? new(380, 200, 140, 150) : c.Frame;
        Run("toplantıyı ayın 24'üne taşı", "drag 0 to 1\ndouble 1\nright 1\ncircle 1 Burası\ndone");
        Assert.Equal(["drag 160,312 450,275", "click 450,275 Left 2", "click 450,275 Right 1"], desktop.Done);
        Assert.Contains("Circle 380,200,140,150 Burası", ink.Done);
    }

    [Theory]
    [InlineData("clickxy 5 5", "clickxy needs a picture")]
    [InlineData("drag 0 to 10,10", "X,Y needs a picture first")]
    [InlineData("drag 0 to 0", "same place")]
    [InlineData("card poster x :: y", "unknown card poster")]
    [InlineData("task no marks", "task needs ::")]
    [InlineData("tell x y", "tell needs a job number")]
    [InlineData("pen purplish 5 M 0 0 L 5 5", "unknown colour purplish")]
    [InlineData("pen red 5 hello", "that path cannot be read")]
    [InlineData("savedrawing", "there is no drawing on the screen")]
    [InlineData("export yok", "there is no drawing")]
    [InlineData("click", "no control")]
    [InlineData("set", "no control")]
    [InlineData("click -1", "no control")]
    [InlineData("highlight", "no control")]
    public void BadCommandsAreExplained(string command, string problem) => Assert.Contains(problem, Run("dene", command, "done").Item2.Sent[1].Text);

    [Fact]
    public void DrawsAndUsesOtagItself()
    {
        Run("çiz", "canvas topright small\npen red 12.5 M 0 0 L 100 100\nshade #00FF00 M 0 0 L 9 9 L 0 9 Z\nletters 10 500 60 blue Mutlu yıllar\nsavedrawing Ağaç\nattach\nexport\nclear\n"
            + "task Özet :: Mailleri oku\\nve özetle\ncheck Kargo :: Nerede\ntell 2 evet\nstoptask 2\ntasks hide\ncard list Alışveriş :: süt\\nekmek\nclosecards\nsave Not :: metin\nremember ekip :: Teams\nforget ekip\nhome\ndone");
        Assert.Equal(["open topright small", "pen E5383B 12.5 M 0 0 L 100 100", "shade 00FF00 9 M 0 0 L 9 9 L 0 9 Z", "letters Mutlu yıllar 10 500 60 4A90D9", "clear"], ink.Done);
        Assert.Equal(["savedrawing Ağaç", "export Ağaç", "job Özet|Mailleri oku\nve özetle", "check Kargo|Nerede", "tell 2 evet", "stopjob 2", "jobs False", "card List Alışveriş|süt\nekmek",
            "closecards", "save Not|metin", "remember ekip|Teams", "forget ekip", "home"], host.Done.Where(d => !d.StartsWith("step")));
        Assert.Contains("paste", desktop.Done);
    }

    [Fact]
    public void ScrollsThePartThatHoldsAControl()
    {
        Run("listeyi indir", "scroll down 2 in 2\nscroll up\nglide down slow in 2\nwindow left Chrome\ndesktop 2\nurl example.com\nopen teams\ndone");
        Assert.Equal(["scroll down 2 80x300", "scroll up 1 1000x800", "window left Chrome", "desktop 2", "url https://example.com", "open Microsoft Teams"], desktop.Done);
        Assert.Contains("glide False 120 80x300", host.Done);
    }

    [Fact]
    public void SimpleCommandsNeedNoModel()
    {
        var (outcome, brain) = Run("Chrome'u aç", "done x");
        Assert.Equal(Outcome.Kinds.Answer, outcome.Kind);
        Assert.Empty(brain.Sent);
        Assert.Equal(["open Google Chrome"], desktop.Done);
        Assert.Null(Instant.Match("Chrome'u öne getir ve sekme aç", desktop));
        Assert.Null(Instant.Match("Figma'yı aç", desktop));
        Assert.Equal("ctrl+w", Instant.Match("Sekmeyi kapat.", desktop)!.Argument);
        Assert.Equal("Google Chrome", Instant.Match("open CHROME", desktop)!.Argument);
        Assert.Equal("Notepad", Instant.Match("Notepad açar mısın?", desktop)!.Argument);
        Assert.Equal("videoyu durdur", Instant.MediaCommandEnding("ve şimdi haberler videoyu durdur"));
    }

    [Fact]
    public void SaysSentOnlyWhenItIsSeen()
    {
        desktop.Finds = _ => (false, true);
        Assert.Equal("Gönderdim", Run("gönder", "type selam\\n\ndone Gönderdim").Item1.Text);
        // Nothing was done that sends.
        Assert.Contains("nothing you did in this task sends anything", Run("gönder", "done Gönderdim", "done Göndermedim").Item2.Sent[1].Text);
        // It stays in the box: after two doubts the honest answer comes.
        desktop.Finds = _ => (true, false);
        var (outcome, brain) = Run("gönder", "type selam\\n\ndone Gönderdim", "press ctrl+enter\ndone Gönderdim", "press enter\ndone Gönderdim");
        Assert.Contains("is still in the box, so it was NOT sent", brain.Sent[1].Text);
        Assert.Equal("Gönderemedim, mesaj hâlâ kutuda duruyor.", outcome.Text);
    }

    [Fact]
    public void LooksThroughTheCameraUntilItCanAnswer()
    {
        var (outcome, brain) = Run("şuna bir bak", "camera Biraz yaklaştır", "done Bu bir fatura");
        Assert.Equal("Bu bir fatura", outcome.Text);
        Assert.Equal(["look ", "look Biraz yaklaştır", "closecamera", "closecamera"], host.Done);
        Assert.NotNull(brain.Sent[0].Jpeg);
        Assert.DoesNotContain("[0] button", brain.Sent[0].Text);
    }

    [Fact]
    public void TheFifthLookIsTheLast()
    {
        var (_, brain) = Run("şuna bak", "camera a", "camera b", "camera c", "camera d", "done Göremedim");
        Assert.Contains("It was the last look", brain.Sent[4].Text);
        Assert.DoesNotContain("It was the last look", brain.Sent[3].Text);
    }

    [Fact]
    public void AClosedCameraEndsTheTask()
    {
        host.Looks.Enqueue(CameraLook.Cancelled);
        Assert.Equal(Outcome.Kinds.Stopped, Run("şuna bak").Item1.Kind);
        host.Looks.Enqueue(CameraLook.Failed("Kamera yok"));
        Assert.Equal(new(Outcome.Kinds.Problem, "Kamera yok"), Run("şuna bak").Item1);
    }

    [Fact]
    public void NamesWhatThePointerIsOn()
    {
        var brain = new ScriptBrain("click 3\ndone");
        desktop.Below = (new("text", "fatura.pdf", "", new(500, 390, 60, 14), false), "fatura.pdf dün Ali");
        var agent = new Agent(brain, desktop, host) { Pointer = new(510, 395) };
        agent.Run("bunu aç", true);
        Assert.Contains("Pointer: on [3], part of \"fatura.pdf dün Ali\"", brain.Sent[0].Text);
        Assert.Contains("[3] text \"fatura.pdf\"", brain.Sent[0].Text);
        Assert.Contains("Highlight 500,390,60,14", ink.Done);
    }

    [Fact]
    public void NewWordsReachTheRunningTask()
    {
        var brain = new ScriptBrain("click 0\nclick 0", "done Tamam");
        Agent agent = null!;
        brain.Answer = _ => { if (brain.Sent.Count == 1) agent.Tell("yok, vazgeçtim"); return null; };
        agent = new Agent(brain, desktop, host);
        agent.Run("bas", true);
        Assert.Empty(desktop.Done);
        Assert.Contains("the user said: yok, vazgeçtim", brain.Sent[1].Text);
    }

    [Fact]
    public void QuestionsCutOffWordsAndIgnoredOnesAreRemembered()
    {
        var brain = new ScriptBrain("ask Kime?", "more", "ignore", "done");
        var agent = new Agent(brain, desktop, host);
        Assert.Equal(new(Outcome.Kinds.Question, "Kime?"), agent.Run("mesaj yaz", true));
        Assert.Equal(Outcome.Kinds.More, agent.Run("Ali'ye şunu", true).Kind);
        Assert.Contains("the answer to your question: Kime?", brain.Sent[1].Text);
        agent.Run("söyle geç kalıyorum", true);
        Assert.StartsWith("Heard: Ali'ye şunu söyle geç kalıyorum", brain.Sent[2].Text);
        agent.Run("sana dedim", true);
        Assert.Contains("you ignored: \"Ali'ye şunu söyle geç kalıyorum\"", brain.Sent[3].Text);
    }

    [Fact]
    public void ALostConnectionIsTriedAgainOnlyBeforeAnythingWasDone()
    {
        var (outcome, brain) = Run("bas", "ERROR ECONNRESET", "done Tamam");
        Assert.Equal("Tamam", outcome.Text);
        Assert.Equal(brain.Sent[0], brain.Sent[1]);
        Assert.Equal(Outcome.Kinds.Problem, Run("bas", "ERROR invalid model").Item1.Kind);
    }

    [Fact]
    public void ExplanationsAreNotCommands()
    {
        Run("bas", "I will press it now.\nCLICK 0\ndone");
        Assert.Equal(["press Gönder"], desktop.Done);
    }

    [Fact]
    public void ACommandThatThrowsDoesNotEndTheTask()
    {
        desktop.Controls = null!; // Every later read fails too, so the task ends with a problem and not with a crash.
        var conversationSafe = Guard.Get("test", new Outcome(Outcome.Kinds.Problem), () => Run("bas", "click 0").Item1);
        Assert.Equal(Outcome.Kinds.Problem, conversationSafe.Kind);
    }
}
