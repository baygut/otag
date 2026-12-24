using static Otag.Texts;

namespace Otag;

/// <summary>What the conversation needs from the windows. Main thread.</summary>
public interface IWindows
{
    void ShowJobs(bool on);
    void ShowHome();
    /// <summary>Tells the tray and the settings that listening was paused or goes on.</summary>
    void ShowMuted(bool on);
}

/// <summary>
/// Decides what is to become of each sentence, typed or heard: a yes or no to an approval, a word to the scrolling
/// page, a stop, or a task for the agent. Also joins the agent with the windows, the jobs and the memory. Main
/// thread, except for what <see cref="IAgentHost"/> says.
/// </summary>
public sealed class Conversation : IAgentHost
{
    private readonly IMain main;
    private readonly IDesktop desktop;
    private readonly IInk ink;
    private readonly IWindows windows;
    private readonly IGlideHands hands;

    public HudState Hud { get; }
    public Jobs Jobs { get; }
    public Store Store { get; }
    public Settings Settings { get; }
    public Agent Agent { get; }
    public Glider Glider { get; }
    public CameraControl Camera { get; }
    public Listener? Listener { get; set; }
    /// <summary>Set when something keeps speech from working, such as a missing model: a click on the orb then explains it.</summary>
    public Action? OnCannotListen { get; set; }

    /// <summary>Tasks waiting or running.</summary>
    public int Busy { get; private set; }
    /// <summary>What was done for the current words, for the timeline.</summary>
    private List<string> steps = [];
    private string current = "";
    private DateTime lastWords = DateTime.MinValue;
    private IDisposable? renewal;
    private Task work = Task.CompletedTask;
    private readonly IBrain brain;

    public Conversation(IMain main, IDesktop desktop, IInk ink, IWindows windows, IGlideHands hands, ICameraDevice camera, IBrain brain, Jobs jobs, Store store, Settings settings)
    {
        (this.main, this.desktop, this.ink, this.windows, this.hands, this.brain) = (main, desktop, ink, windows, hands, brain);
        (Jobs, Store, Settings) = (jobs, store, settings);
        Hud = new HudState(main);
        Agent = new Agent(brain, desktop, this);
        Glider = new Glider(main, hands)
        {
            OnEnd = why =>
            {
                Log.Write($"  glide ended: {why}");
                if (why == Glider.Reason.End) Hud.Hint(L("Sayfanın ucuna geldim", "That is the end of the page"));
            },
        };
        Camera = new CameraControl(main, camera);
        jobs.OnNews = News;
        jobs.OnEnd = job => { if (!job.IsLookup) store.Add(job, job.State == Job.States.Done); };
        jobs.Changed += () => Hud.Follow(jobs.Listed.Count(j => j.IsOpen), jobs.All.Any(j => j.IsLookup && j.State is Job.States.Starting or Job.States.Working),
            [.. jobs.All.Where(j => j.Approval is not null).Reverse()]);
    }

    // MARK: The assistant

    /// <summary>Starts it and pays for the slow first request.</summary>
    public void Begin(Action<string?> ready)
    {
        var earlier = Store.Earlier;
        Enqueue(() =>
        {
            string? problem = null;
            try { brain.Start(); Agent.WarmUp(earlier); problem = Agent.WarmUpProblem; }
            catch (Exception error) { Log.Error("starting the assistant", error); problem = error.Message; }
            main.Post(() => ready(problem));
        });
    }

    /// <summary>
    /// Starts the assistant again with the choices of now, once the running task is over. Waits a moment, as people try
    /// a few choices in a row.
    /// </summary>
    public void RenewBrain(Action<string?> ready)
    {
        renewal?.Dispose();
        renewal = main.After(0.8, () =>
        {
            var earlier = Store.Earlier;
            Enqueue(() =>
            {
                string? problem;
                try { brain.Restart(); Agent.WarmUp(earlier); problem = Agent.WarmUpProblem; }
                catch (Exception error) { Log.Error("starting the assistant again", error); problem = error.Message; }
                main.Post(() => ready(problem));
            });
        });
    }

    /// <summary>One thing after the other, away from the main thread.</summary>
    private void Enqueue(Action action) => work = work.ContinueWith(_ => { Guard.Run("the agent", action); }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

    // MARK: Hearing

    /// <summary>Connects a listener. Its events come on other threads.</summary>
    public void Attach(Listener listener)
    {
        Listener = listener;
        listener.OnVoice = () => main.Post(StartTrack);
        listener.OnPartial = words => main.Post(() => Partly(words));
        listener.OnPause = () => main.Post(() => { if (Busy == 0) Hud.Working(); });
        listener.OnNothing = () => main.Post(() => { if (Busy == 0) StopThinking(); });
        listener.OnUtterance = u => main.Post(() => Guard.Run("hearing", () => Hear(u)));
        listener.OnLevel = Hud.SetLevel;
        listener.OnProblem = problem => main.Post(() =>
        {
            Log.Write($"sound problem: {problem}");
            Hud.SetResting(Mood.Problem);
            Hud.Say(L($"Ses sorunu: {problem}", $"Sound problem: {problem}"), Mood.Problem);
            windows.ShowMuted(true);
        });
        // While the page flows, a "dur" must not wait for a pause. Neither must a stop while a task runs.
        listener.Urgent = words => (Glider.IsOn && GlideWords.EndingIn(words) is not null) || (Busy > 0 && Spoken.IsStop(words)) ? words : Instant.MediaCommandEnding(words);
        listener.InHurry = () => Glider.IsOn;
    }

    private void Partly(string words)
    {
        lastWords = main.Now;
        if (Busy == 0 && CameraWords.MayBeMeant(words)) Camera.GetReady();
        if (Busy == 0) Hud.Listening();
    }

    /// <summary>Where the mouse was while they spoke. People point, then move on.</summary>
    private readonly List<(DateTime At, Spot Spot)> track = [];
    private bool isTracking;

    private void StartTrack()
    {
        lastWords = main.Now;
        if (track.Count > 1200) track.RemoveRange(0, 600);
        if (isTracking) return;
        isTracking = true;
        Follow();
        void Follow()
        {
            track.Add((main.Now, hands.Mouse));
            if ((main.Now - lastWords).TotalSeconds < 30 && Listener?.IsMuted == false) main.After(0.06, Follow); else isTracking = false;
        }
    }

    private Spot MouseAt(DateTime at) => track.Count == 0 ? hands.Mouse : track.MinBy(t => Math.Abs((t.At - at).TotalSeconds)).Spot;

    public void Hear(Listener.Utterance heard)
    {
        Understand(heard);
        // The orb began to think at the pause. When nothing came of the words, it must not go on for ever.
        if (Busy == 0) StopThinking();
    }

    private void StopThinking() { if (Hud is { Mood: Mood.Working, Text: "", Step: "" }) Hud.Rest(); }

    private void Understand(Listener.Utterance heard)
    {
        var words = heard.Text;
        lastWords = main.Now;
        Log.Write($"> heard: {words}   ({heard.Delay:0.00}s after the last sound{(heard.IsUnsure ? ", unsure" : "")})");
        Spot? point = Spoken.PointsAt(words) is { } part && heard.Seconds > 0 ? MouseAt(heard.Began.AddSeconds(heard.Seconds * part)) : null;
        // It opened for words that turned out to mean something else.
        if (Camera.IsAhead && !CameraWords.IsMeant(words)) Camera.Close();
        if (Camera.IsOpen && Spoken.ClosesCamera(words)) { Camera.Cancel(); Hud.Rest(); return; }
        if (Decide(words, heard.IsUnsure, heard.Delay)) return;
        // "yukarı" acted at once; the rest of "yukarı kaydır" comes a moment later.
        if (Glider.IsOn && Glider.IsRest(words)) return;
        if (Glider.IsOn && GlideWords.EndingIn(words) is { } word) { Log.Write($"  glide: {word}"); Glider.Apply(word); return; }
        if (Spoken.IsStop(words))
        {
            if (Busy > 0) { Agent.Stop(); return; }
            if (Glider.JustEnded) { Hud.Rest(); return; }
            // Nothing to stop here, so they mean what is playing.
            Media(false);
            return;
        }
        if (Spoken.IsPauseListening(words)) { SetMuted(true, "voice"); return; }
        // A media command does not disturb a running task, so it need not go through it.
        if (Instant.MediaCommandEnding(words) is { } media && Instant.Match(media, desktop.Apps) is { } action) { Media(action.Argument == "play"); return; }
        if (Spoken.Points(words)) Agent.Pointer = point ?? hands.Mouse;
        Submit(words, true, heard.IsUnsure);
    }

    private void Media(bool play)
    {
        Log.Write($"  media: {(play ? "play" : "pause")}");
        Task.Run(() => Guard.Get<string?>("media", "it failed", () => desktop.Media(play))).ContinueWith(done => main.Post(() =>
        {
            if (done.Result is { } problem) { Log.Write($"  media: {problem}"); Hud.Rest(); }
            else Hud.Hint(play ? L("Devam ettirdim", "Playing") : L("Duraklattım", "Paused"));
        }), TaskScheduler.Default);
    }

    /// <summary>Something typed, chosen on a card or written in the window.</summary>
    public void Type(string words)
    {
        Log.Write($"> typed: {words}");
        if (!Decide(words, false, 0)) Submit(words, false);
    }

    /// <summary>A yes or no to what waits under the orb.</summary>
    private bool Decide(string words, bool unsure, double before)
    {
        var approvals = Hud.Approvals;
        if (approvals.Count == 0) return false;
        if (Verdict.Of(words, null, unsure) is not { } yes)
        {
            // Nearly a yes. Say what is missing instead of guessing or keeping quiet.
            if (!Verdict.Agrees(words) && Verdict.Of(words) != true) return false;
            Log.Write("  not a full yes");
            Hud.Say(L("Onaylıyorsan \"onaylıyorum\" de ya da düğmeye bas.", "If that was a yes, say \"approve\" or use the button."), Mood.Question, 5);
            return true;
        }
        // The sentence must have begun after the card could be read.
        var spoken = before + words.Length * 0.06;
        if ((main.Now - Hud.AskedAt).TotalSeconds - spoken <= 0.6) { Log.Write("  said before the approval was shown"); return true; }
        if (approvals.Count > 1)
        {
            Hud.Hint(L("Birden fazla onay var, hangisi olduğunu düğmeyle seç.", "More than one approval is waiting. Pick it with its button."), Mood.Question);
            return true;
        }
        Log.Write($"  in words: {(yes ? "yes" : "no")}");
        Jobs.Decide(approvals[0], yes);
        Hud.Hint(yes ? L("Onayladın, yapıyorum", "Approved, doing it") : L("Tamam, yapmıyorum", "All right, I will not"));
        return true;
    }

    // MARK: Tasks

    public void Submit(string task, bool heard, bool unsure = false)
    {
        ink.ClearMarks();
        // Whatever comes next needs a page that stands still.
        Glider.Stop(Glider.Reason.Asked);
        if (Busy == 0 && GlideWords.RequestIn(task) is { } request) { Flow(request, desktop.WindowFrame()); return; }
        Hud.Working();
        var note = unsure ? "Recognition was unsure." : "";
        if (Busy > 0) { Agent.Tell(note.Length == 0 ? task : $"{task} ({note})"); return; }
        Perform(task, agent =>
        {
            if (!heard) Thread.Sleep(60);
            return agent.Run(task, heard, note);
        });
    }

    private void Flow(GlideWords.Request request, Box? place)
    {
        Log.Write($"  glide: {(request.Up ? "up" : "down")} {(int)request.Speed}");
        if (place is null) { Hud.Hint(L("Kaydıracak bir pencere yok", "There is no window to scroll")); return; }
        Glider.Start(request, place);
        Hud.Hint(L("Kayıyor. Durması için \"dur\" de.", "Scrolling. Say \"stop\" to stop."));
    }

    private void Perform(string words, Func<Agent, Outcome?> action)
    {
        if (Busy == 0) steps = [];
        current = words;
        Busy++;
        Enqueue(() =>
        {
            Outcome? outcome;
            try { outcome = action(Agent); }
            catch (Exception error) { Log.Error("a task", error); outcome = new(Outcome.Kinds.Problem, L("Bir hata oldu, kayda yazdım", "Something went wrong; it is in the log")); }
            main.Post(() =>
            {
                Busy--;
                // Said in the moment between the last step and now.
                var late = Busy == 0 ? Agent.TakeMail() : [];
                if (late.Count > 0) Submit(string.Join(' ', late), true);
                else if (outcome is not null) Present(outcome, words);
            });
        });
    }

    private void Present(Outcome outcome, string words)
    {
        var text = outcome.Text;
        Log.Write($"{outcome.Kind.ToString().ToLowerInvariant()}: {text}");
        switch (outcome.Kind)
        {
            case Outcome.Kinds.Answer:
                Store.Add(words, text, app: Agent.Place, steps: steps);
                Hud.Say(text.Length == 0 ? L("Tamam", "OK") : text);
                break;
            case Outcome.Kinds.Question:
                Store.Add(words, text, true, Agent.Place, steps);
                Hud.Say(text, Mood.Question);
                break;
            case Outcome.Kinds.More:
                Hud.Say(L("Devam et, dinliyorum", "Go on, I am listening"), Mood.Question, 8);
                FinishLater(words);
                break;
            // Silence would look like a fault.
            case Outcome.Kinds.Ignored: Hud.Say(L("Bana değil sandım. Banaysa \"sana dedim\" de.", "I thought that was not for me. If it was, say \"I meant you\"."), Mood.Muted, 3.5); break;
            case Outcome.Kinds.Stopped: Hud.Hint(L("Durdum", "Stopped")); break;
            case Outcome.Kinds.Problem: Hud.Say(L($"Olmadı: {text}", $"That failed: {text}"), Mood.Problem); break;
        }
    }

    /// <summary>A cut-off request must not hang: if nothing follows, act on it or ask.</summary>
    private void FinishLater(string words) => main.After(4, () =>
    {
        if (Busy > 0) return;
        if ((main.Now - lastWords).TotalSeconds < 2.5) { FinishLater(words); return; }
        Perform(words, agent => agent.RunUnfinished());
    });

    // MARK: The user's hands

    /// <summary>A click on the orb pauses listening or goes on with it.</summary>
    public void ToggleMuted(string by) => SetMuted(Listener is { IsMuted: false }, by);

    public void SetMuted(bool on, string by)
    {
        track.Clear();
        if (Listener is null)
        {
            if (!on) OnCannotListen?.Invoke();
            return;
        }
        Log.Write($"{(on ? "muted" : "listening again")} ({by})");
        Hud.SetResting(on ? Mood.Muted : Mood.Idle);
        Hud.Hint(on ? L("Dinlemiyorum. Küreye tıklayınca dinlerim.", "Not listening. Click the orb and I will.") : L("Dinliyorum", "Listening"), on ? Mood.Muted : Mood.Idle);
        windows.ShowMuted(on);
        var listener = Listener;
        Guard.Later("the microphone", () => listener.SetMuted(on));
    }

    /// <summary>Escape: everything that runs on the screen stops. Jobs go on.</summary>
    public void Escape()
    {
        Glider.Stop(Glider.Reason.User);
        Agent.Stop();
        ink.Clear();
        Camera.Cancel();
    }

    /// <summary>The user pressed a key, clicked or turned the wheel. A mark no longer sits on what it points at then.</summary>
    public void Touched(bool isKey)
    {
        if (!isKey) ink.ClearMarks();
        Glider.Stop(Glider.Reason.User);
    }

    // MARK: Background jobs

    private void News(Job job)
    {
        // It shows by itself under the orb.
        if (job.State == Job.States.Approval) return;
        if (job.IsLookup)
        {
            Store.Answer(job.Words, job.Text, job.Trail);
            // A task on the screen keeps its place there; then the answer goes on a card.
            if (Busy > 0) Hud.Show(new Card(Card.Kinds.Text, job.Title, job.Text));
            else if (job.State == Job.States.Failed) Hud.Say(L($"Bakamadım: {job.Text}", $"I could not look it up: {job.Text}"), Mood.Problem);
            else Hud.Say(job.Text, job.State == Job.States.Question ? Mood.Question : Mood.Idle);
            return;
        }
        windows.ShowJobs(true);
        if (Busy > 0) return;
        switch (job.State)
        {
            case Job.States.Done: Hud.Hint(L($"{job.Title}: bitti", $"{job.Title}: done")); break;
            case Job.States.Failed: Hud.Hint(L($"{job.Title}: olmadı", $"{job.Title}: failed"), Mood.Problem); break;
            case Job.States.Question: Hud.Say(job.Text, Mood.Question); break;
        }
    }

    // MARK: IAgentHost, on the agent's thread

    void IAgentHost.Step(string words) => main.Post(() => { steps.Add(words); Hud.Working(words); });
    string IAgentHost.JobsNow => main.Ask(() => Jobs.Summary) is { Length: > 0 } all ? $"Background jobs:\n{all}\n" : "";

    void IAgentHost.BeginJob(string title, string instructions, bool lookup) => main.Post(() =>
    {
        var job = Jobs.Begin(title, instructions, lookup);
        job.Words = current;
        if (!lookup) windows.ShowJobs(true);
    });

    void IAgentHost.TellJob(int id, string text) => main.Post(() => { if (Jobs.All.Find(j => j.Id == id) is { } job) Jobs.Answer(job, text); });
    void IAgentHost.StopJob(int id) => main.Post(() => { if (Jobs.All.Find(j => j.Id == id) is { IsOpen: true } job) Jobs.Stop(job); });
    void IAgentHost.ShowJobs(bool on) => main.Post(() => windows.ShowJobs(on));
    void IAgentHost.ShowCard(Card card) => main.Post(() => { Log.Write($"  card {card.Kind}: {card.Title}"); Hud.Show(card); });
    void IAgentHost.CloseCards() => main.Post(Hud.CloseCards);
    void IAgentHost.Save(string title, string text) => main.Post(() => Store.Save(title, text));
    void IAgentHost.SaveDrawing(string title) => main.Post(() => { if (ink.Picture() is { } png) Store.Save(title.Length == 0 ? L("Çizim", "Drawing") : title, "", png); });

    void IAgentHost.Remember(string name, string meaning) => main.Post(() =>
    {
        Store.Remember(name, meaning);
        steps.Add(L($"Aklıma yazdım: {name}", $"Remembered: {name}"));
    });

    void IAgentHost.Forget(string name) => main.Post(() => Store.Forget(name));
    void IAgentHost.ShowHome() => main.Post(windows.ShowHome);
    void IAgentHost.Glide(GlideWords.Request request, Box place) => main.Post(() => Flow(request, place));

    (string Title, byte[] Png)? IAgentHost.Drawing(string title) => main.Ask<(string, byte[])?>(() =>
    {
        var found = title.Length == 0 && ink.Picture() is { } now ? (L("Çizim", "Drawing"), now) : Store.Drawing(title);
        return found is { } one && ink.OnPaper(one.Item2) is { } paper ? (one.Item1, paper) : null;
    });

    string? IAgentHost.Export(string title, byte[] png)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        try
        {
            Directory.CreateDirectory(folder);
            var name = string.Join(' ', title.Split(['<', '>', ':', '"', '/', '\\', '|', '?', '*', '\n', '\r'])).Trim(' ', '.').Cut(100);
            if (name.Length == 0) name = "Otag";
            var file = Path.Combine(folder, name + ".png");
            for (var n = 2; File.Exists(file); n++) file = Path.Combine(folder, $"{name} {n}.png");
            File.WriteAllBytes(file, png);
            Log.Write($"  exported {Path.GetFileName(file)}");
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return $"it could not be written: {error.Message}"; }
    }

    CameraLook IAgentHost.Look(string hint)
    {
        var look = new TaskCompletionSource<CameraLook>(TaskCreationOptions.RunContinuationsAsynchronously);
        main.Post(() => { if (!Guard.Run("the camera", () => Camera.Look(hint, l => look.TrySetResult(l)))) look.TrySetResult(CameraLook.Failed(L("Kamera açılamadı.", "The camera could not be opened."))); });
        return look.Task.Wait(TimeSpan.FromSeconds(90)) ? look.Task.Result : CameraLook.Failed(L("Kameradan görüntü gelmedi.", "No picture came from the camera."));
    }

    void IAgentHost.CloseCamera() => main.Post(Camera.Close);
    T IAgentHost.Draw<T>(Func<IInk, T> action) => main.Ask(() => action(ink));
}
