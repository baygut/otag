namespace Otag.Tests;

/// <summary>Whole sentences through the whole app, with a made-up PC and a model that answers from a list.</summary>
public sealed class ConversationTests : IDisposable
{
    private readonly ThreadMain main = new();
    private readonly FakeDesktop desktop = new();
    private readonly FakeInk ink = new();
    private readonly FakeWindows windows = new();
    private readonly FakeCamera camera = new();
    private readonly List<FakeWorker> workers = [];
    private readonly Store store;
    private Conversation talk = null!;
    private ScriptBrain brain = null!;

    public ConversationTests() { store = new Store(Here.Folder(), main); }
    public void Dispose() => main.Dispose();

    private void Begin(params string[] replies)
    {
        brain = new ScriptBrain(["done ready", .. replies]);
        var settings = new Settings(Here.Folder()) { Language = "tr" };
        var jobs = new Jobs(main, () => { var w = new FakeWorker(); workers.Add(w); return w; });
        talk = main.Ask(() => new Conversation(main, desktop, ink, windows, desktop, camera, brain, jobs, store, settings));
        var ready = false;
        main.Post(() => talk.Begin(problem => ready = problem is null));
        Here.Until(() => ready, "the start");
        main.Ask(() => { talk.Hud.SetResting(Mood.Idle); return 0; });
    }

    private void Hear(string words, bool unsure = false, double delay = 0.8) => main.Ask(() => { talk.Hear(new(words, unsure, delay, DateTime.Now.AddSeconds(-1), 1)); return 0; });
    private T Now<T>(Func<Conversation, T> what) => main.Ask(() => what(talk));
    private void Until(Func<Conversation, bool> what, string name) => Here.Until(() => Now(what), name);

    [Fact]
    public void ATaskIsDoneAnsweredAndRemembered()
    {
        Begin("click 0\ndone Bastım");
        Hear("gönder düğmesine bas");
        Until(c => c.Hud.Text == "Bastım", "the answer");
        Assert.Equal(["press Gönder"], desktop.Done);
        var turn = Now(c => c.Store.Turns[^1]);
        Assert.Equal(("gönder düğmesine bas", "Bastım", "Chrome"), (turn.User, turn.Otag, turn.App));
        Assert.Equal(["Tıklıyorum: Gönder"], turn.Steps);
    }

    [Fact]
    public void StopMeansTheTaskOrElseTheMusic()
    {
        Begin("wait 3000\nclick 0\ndone");
        Hear("dur");
        Here.Until(() => desktop.Done.Contains("pause"), "the pause");
        Hear("bir şey yap");
        Until(c => c.Hud.Mood == Mood.Working, "the work");
        Hear("Dur ya, tamam dur.");
        Until(c => c.Busy == 0, "the end");
        Assert.DoesNotContain("press Gönder", desktop.Done);
        Assert.Equal("Durdum", Now(c => c.Hud.Text));
    }

    [Fact]
    public void ScrollingFlowsUntilDur()
    {
        Begin();
        Hear("aşağı kaydır");
        Assert.True(Now(c => c.Glider.IsOn));
        Hear("daha hızlı");
        Hear("dur");
        for (var i = 0; i < 200 && Now(c => c.Glider.IsOn); i++) Now(c => { c.Glider.Tick(0.016); return 0; });
        Assert.False(Now(c => c.Glider.IsOn));
        // A second "dur" just after belongs to the scrolling, not to the music.
        Hear("dur");
        Thread.Sleep(50);
        Assert.DoesNotContain("pause", desktop.Done);
        Assert.Single(brain.Sent);
    }

    [Fact]
    public void TheOrbDoesNotThinkForEver()
    {
        Begin();
        Hear("aşağı kaydır");
        Now(c => { c.Hud.Working(); return 0; }); // As at every pause.
        Hear("daha hızlı");
        Until(c => c.Hud.Mood == Mood.Idle, "rest");
        Assert.True(Now(c => c.Glider.IsOn));
    }

    [Fact]
    public void AnApprovalNeedsAFullYes()
    {
        Begin("task Mail :: Ali'ye yaz\ndone Başladım");
        Hear("Ali'ye mail at");
        Until(c => c.Jobs.All is [{ State: Job.States.Working }], "the job");
        var worker = workers[0];
        Assert.Contains("Job: Ali'ye yaz", worker.Said[0]);
        worker.OnNews(new WorkerNews.Asks(FakeWorker.Asks("send message", ("to", "ali@example.com"), ("body", "Selam"))));
        Until(c => c.Hud.Approvals.Count == 1, "the question");
        Hear("onaylıyorum", delay: 0.1);
        Assert.Empty(worker.Decided); // It was said before the card could be read.
        Thread.Sleep(1700);
        Hear("evet");
        Assert.Empty(worker.Decided);
        Assert.Contains("onaylıyorum", Now(c => c.Hud.Text));
        Hear("evet gönder", unsure: true, delay: 0.1);
        Assert.Empty(worker.Decided);
        Hear("evet gönder", delay: 0.1);
        Assert.Equal([true], worker.Decided);
        worker.OnNews(new WorkerNews.Finished("**Gönderildi**", false));
        Until(c => c.Store.Jobs.Count == 1, "the end");
        Assert.Empty(Now(c => c.Hud.Approvals.ToList()));
    }

    [Fact]
    public void ANoIsEnoughAndTwoApprovalsNeedTheButton()
    {
        Begin("task A :: a\ntask B :: b\ndone");
        Hear("iki iş yap");
        Until(c => c.Jobs.All.Count == 2, "two jobs");
        workers[0].OnNews(new WorkerNews.Asks(FakeWorker.Asks("delete file")));
        workers[1].OnNews(new WorkerNews.Asks(FakeWorker.Asks("send message")));
        Until(c => c.Hud.Approvals.Count == 2, "two questions");
        Thread.Sleep(1300);
        Hear("silme", delay: 0.1);
        Assert.Empty(workers[0].Decided);
        Now(c => { c.Jobs.Decide(c.Hud.Approvals[0], false); return 0; });
        Assert.Equal([false], workers[0].Decided);
        Until(c => c.Hud.Approvals.Count == 1, "one question");
        Thread.Sleep(1700);
        Hear("gönderme", delay: 0.1);
        Assert.Equal([false], workers[1].Decided);
    }

    [Fact]
    public void ALookedUpAnswerIsSaidAndNotListed()
    {
        Begin("check Kargo :: Kargonun yeri\ndone Bakıyorum");
        Hear("kargom nerede");
        Until(c => c.Jobs.All.Count == 1 && c.Hud.Text == "Bakıyorum", "looking");
        Assert.Equal(Mood.Working, Now(c => { c.Hud.Rest(); return 0; }) == 0 ? WaitMood() : Mood.Idle);
        workers[0].OnNews(new WorkerNews.Finished("Yarın gelecek", false));
        Until(c => c.Hud.Text == "Yarın gelecek", "the answer");
        Assert.Equal("Yarın gelecek", Now(c => c.Store.Turns[^1].Otag));
        Assert.Empty(Now(c => c.Jobs.Listed.ToList()));
        Assert.DoesNotContain("jobs True", windows.Done);
        Mood WaitMood() { Until(c => c.Hud.Text == "", "rest"); return Now(c => c.Hud.Mood); }
    }

    [Fact]
    public void AJobsQuestionIsAnsweredWithTell()
    {
        Begin("task Toplantı :: Kur\ndone", "tell 1 saat onda\ndone Tamam");
        Hear("toplantı kur");
        Until(c => c.Jobs.All.Count == 1 && c.Busy == 0, "the job");
        workers[0].OnNews(new WorkerNews.Finished("Takvim boş.\nQUESTION: Saat kaçta?", false));
        Until(c => c.Jobs.All[0].State == Job.States.Question, "the question");
        Assert.Equal("Takvim boş.\nSaat kaçta?", Now(c => c.Jobs.All[0].Text));
        Hear("onda");
        Here.Until(() => workers[0].Said.Count == 2, "the reply");
        Assert.Equal("saat onda", workers[0].Said[1]);
        Assert.Contains("Job 1 \"Toplantı\": question", brain.Sent[2].Text);
    }

    [Fact]
    public void WordsDuringATaskReachIt()
    {
        Begin("wait 400\nclick 0", "done Peki");
        Hear("bas");
        Until(c => c.Busy == 1, "the work");
        Hear("yok ötekine bas");
        Until(c => c.Hud.Text == "Peki", "the answer");
        Assert.Contains("While you worked, the user said: yok ötekine bas", brain.Sent[2].Text);
    }

    [Fact]
    public void ACutOffRequestIsFinishedWithoutMoreWords()
    {
        Begin("more", "ask Ne yazayım?");
        Now(c => { c.Type("Ali'ye şunu"); return 0; });
        Until(c => c.Hud.Text == "Devam et, dinliyorum", "waiting");
        Until(c => c.Hud.Text == "Ne yazayım?", "the question");
        Assert.Contains("The user has stopped talking", brain.Sent[2].Text);
    }

    [Fact]
    public void TheCameraIsForThingsAndThePointerForTheScreen()
    {
        Begin("done Bir fatura", "done Bu bir düğme");
        var frames = Task.Run(() => { while (camera.Stops == 0) { camera.Frames?.Invoke(Still); Thread.Sleep(30); } });
        Hear("şuna bir bak");
        Until(c => c.Hud.Text == "Bir fatura", "the answer");
        Assert.NotNull(brain.Sent[1].Jpeg);
        Assert.False(Now(c => c.Camera.IsOpen));
        Hear("mouse'uma bak");
        Until(c => c.Hud.Text == "Bu bir düğme", "the second answer");
        Assert.Null(brain.Sent[2].Jpeg);
        Assert.Contains("Pointer:", brain.Sent[2].Text);
        Assert.Equal(1, camera.Starts);
    }

    private static readonly CameraFrame Still = new([.. Enumerable.Range(0, 640 * 360).Select(i => (byte)(i / 3 % 2 * 200))], 640, 360, 640, () => [5]);

    [Fact]
    public void DrawingsAreSavedAndFoundAgain()
    {
        Begin("pen red 5 M 0 0 L 100 100\nsavedrawing Ağaç\nclear\nattach Ağaç\ndone Ekledim");
        Hear("ağaç çiz, kaydet, ekle");
        Until(c => c.Hud.Text == "Ekledim", "the end");
        Assert.Equal("Ağaç", Now(c => c.Store.Kept[0].Title));
        Assert.Contains("paste", desktop.Done);
    }

    [Fact]
    public void ListeningIsPausedByWordsAndGoesOnByAClick()
    {
        Begin();
        using var listener = new Listener(new NoMic(), new NoWords());
        Now(c => { c.Attach(listener); c.SetMuted(false, "test"); return 0; });
        Here.Until(() => !listener.IsMuted, "listening");
        Hear("dinlemeyi duraklat");
        Here.Until(() => listener.IsMuted, "the pause");
        Assert.Equal(Mood.Muted, Now(c => c.Hud.Mood));
        Now(c => { c.ToggleMuted("orb"); return 0; });
        Here.Until(() => !listener.IsMuted, "listening again");
        Assert.Equal(["muted False", "muted True", "muted False"], windows.Done);
    }

    private sealed class NoMic : IMicrophone
    {
        public Task Open(Action<float[]> onSound, Action<string> onLost, CancellationToken cancel) => Task.CompletedTask;
        public Task Close() => Task.CompletedTask;
    }

    private sealed class NoWords : IRecognizer { public Task<Heard?> Recognize(float[] sound) => Task.FromResult<Heard?>(null); }

    [Fact]
    public void EscapeStopsEverythingOnTheScreen()
    {
        Begin("pen red 5 M 0 0 L 9 9\nwait 5000\nclick 0\ndone");
        Hear("çiz");
        Here.Until(() => ink.HasArt, "the drawing");
        Now(c => { c.Escape(); return 0; });
        Assert.False(ink.HasArt);
        Until(c => c.Busy == 0, "the end");
        Assert.DoesNotContain("press Gönder", desktop.Done);
    }
}
