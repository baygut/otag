using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>Puts it together.</summary>
internal sealed class OtagApp : IWindows
{
    private readonly WpfMain main;
    private readonly Settings settings;
    private readonly Store store;
    /// <summary>Whose subscriptions Otag can work with. The first one that is there is used until the user chooses.</summary>
    private readonly IReadOnlyList<IAssistant> assistants;
    private IAssistant standard;
    private readonly Pc pc;
    private readonly Ink ink = new();
    private readonly CameraDevice eye = new();
    private readonly SpeechControl speech;
    private readonly Jobs jobs;
    private readonly IBrain brain;
    private readonly Conversation talk;
    private readonly Stage stage;
    private readonly JobsWindow jobsWindow;
    private readonly UserWatch watch = new();
    private readonly Microphone microphone;
    private readonly Listener listener;
    private Tray? tray;
    private HomeWindow? home;
    private SetupWindow? setup;
    private HwndSource? keys;
    private long lastTick;
    private DateTime lastFault = DateTime.MinValue;

    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Otag");

    public OtagApp()
    {
        main = new WpfMain(Application.Current.Dispatcher);
        settings = new Settings(Folder);
        store = new Store(Folder, main);
        assistants = [new Claude.ClaudeCode(Folder), new Codex.ChatGpt(Folder)];
        standard = assistants[0];
        pc = new Pc(main);
        speech = new SpeechControl(main, settings, Folder) { OnReady = SpeechIsReady };
        jobs = new Jobs(main, () => { var a = Chosen; return a.StartWorker(new(settings.JobModel(a), settings.JobEffort(a), () => Prompts.Job(settings, store, a.Id))); });
        brain = new AnyBrain(() => Chosen, a => new(settings.Model(a), settings.Effort(a), () => Prompts.Brain(settings, store, a)));
        talk = new Conversation(main, pc, ink, this, new GlideHands(), eye, brain, jobs, store, settings) { OnCannotListen = ShowSetup };
        stage = new Stage(talk.Hud, talk.Camera, settings)
        {
            OnClick = () => talk.ToggleMuted("orb"), OnTyped = talk.Type, OnChoice = line => talk.Type(line), OnDecision = talk.Jobs.Decide, OnPlaced = () => { if (jobsWindow!.IsVisible) ShowJobs(true); },
        };
        jobsWindow = new JobsWindow(jobs, job => talk.Hud.Show(new Card(Card.Kinds.Text, job.Title, job.Text)));
        microphone = new Microphone(() => settings.CancelsEcho);
        listener = new Listener(microphone, speech);
        Connect();
    }

    private void Connect()
    {
        eye.OnPicture = stage.Picture;
        talk.Hud.Changed += () => { stage.Refresh(); Watch(); };
        talk.Camera.Changed += () => { stage.Refresh(); Watch(); };
        ink.OnChanged = () => { stage.Raise(); Watch(); };
        talk.Glider.OnRunning = on =>
        {
            lastTick = Stopwatch.GetTimestamp();
            System.Windows.Media.CompositionTarget.Rendering -= Glide;
            if (on) System.Windows.Media.CompositionTarget.Rendering += Glide;
            Watch();
        };
        watch.OnEscape = () => main.Post(talk.Escape);
        watch.OnTouch = isKey => main.Post(() => talk.Touched(isKey));
        settings.OrbChanged += stage.Fit;
        settings.AssistantChanged += () => { Trouble = null; Renew(); jobs.Renew(); };
        settings.ModelChanged += Renew;
        settings.JobModelChanged += jobs.Renew;
        settings.LanguageChanged += () => { tray?.Build(); stage.Fit(); Renew(); jobs.Renew(); speech.Begin(); };
        // Opened again, the microphone follows the new choice.
        settings.SpeechChanged += () => { if (!listener.IsMuted) Guard.Later("reopening the microphone", async () => { await listener.SetMuted(true); await listener.SetMuted(false); }); };
        Guard.Failed += feature => main.Post(() =>
        {
            // One fault may come many times a second.
            if ((DateTime.Now - lastFault).TotalSeconds < 20) return;
            lastFault = DateTime.Now;
            talk.Hud.Hint(L($"Bir hata oldu ({feature}), kayda yazdım.", $"Something went wrong ({feature}); it is in the log."), Mood.Problem);
        });
    }

    private IAssistant Chosen => assistants.FirstOrDefault(a => a.Id == settings.Assistant) ?? standard;
    /// <summary>What keeps the assistant from working, in words for the user.</summary>
    public string? Trouble { get; private set; }

    /// <summary>Before the first start there is nothing to renew.</summary>
    private void Renew() { if (isStarted) talk.RenewBrain(Ready); else StartAssistant(); }

    private void Ready(string? problem)
    {
        Log.Write(problem is null ? $"ready ({Chosen.Name}, {brain.Model}, {brain.Effort})" : $"{Chosen.Name} did not start: {problem}");
        Trouble = problem;
        if (problem is not null) talk.Hud.Say(problem, Mood.Problem);
    }

    private void Glide(object? sender, EventArgs e)
    {
        var passed = Since.Seconds(lastTick);
        if (passed < 0.004) return;
        lastTick = Stopwatch.GetTimestamp();
        Guard.Run("scrolling", () => talk.Glider.Tick(passed));
    }

    /// <summary>Escape and the user's own hand matter only while Otag does something on the screen.</summary>
    private void Watch() => watch.Need(talk.Busy > 0 || talk.Glider.IsOn || ink.IsShowing || talk.Camera.IsOpen);

    // MARK: Start and end

    public void Begin()
    {
        tray = new Tray(ShowHome, () => talk.ToggleMuted("tray"), stage.StartTyping, () => Application.Current.Shutdown());
        stage.Show();
        RegisterKey();
        Task.Run(() => pc.Apps.Names); // Reads the list of apps now rather than at the first "aç".
        talk.Attach(listener);
        talk.Listener = null; // Until speech is ready, a click on the orb explains what is missing.
        Guard.Later("looking for the assistant", async () =>
        {
            var state = await Chosen.CheckAsync();
            // Nobody has chosen yet: take the other one when only that is there.
            if (settings.Assistant is null && !state.IsInstalled && await assistants[1].CheckAsync() is { IsInstalled: true } other) (standard, state) = (assistants[1], other);
            Log.Write($"{Chosen.Program}: installed {state.IsInstalled}, signed in {state.IsSignedIn?.ToString() ?? "unknown"}");
            var isReady = state is { IsInstalled: true } and not { IsSignedIn: false };
            if (isReady) StartAssistant();
            if (!isReady || speech.NeedsModel) ShowSetup(state);
        });
        speech.Begin();
    }

    private bool isStarted;

    private void StartAssistant()
    {
        if (isStarted) return;
        isStarted = true;
        jobs.Prepare();
        talk.Begin(Ready);
    }

    private void SpeechIsReady()
    {
        if (talk.Listener is not null) return; // Only the model or the language has changed.
        talk.Listener = listener;
        if (settings.ListensAtStart) talk.SetMuted(false, "start"); else ShowMuted(true);
    }

    private void RegisterKey()
    {
        keys = new HwndSource(new HwndSourceParameters("Otag keys") { ParentWindow = -3 }); // Only for messages.
        keys.AddHook((nint window, int message, nint first, nint second, ref bool handled) =>
        {
            if (message == 0x0312) { handled = true; Guard.Run("the hot key", stage.StartTyping); }
            return 0;
        });
        // Ctrl, Alt, and not again while it is held down.
        if (Native.RegisterHotKey(keys.Handle, 1, 0x1 | 0x2 | 0x4000, 0x20)) return;
        Log.Write($"Ctrl+Alt+Space is taken by another app ({Marshal.GetLastWin32Error()})");
        talk.Hud.Say(L("Ctrl+Alt+Space başka bir uygulamada kullanılıyor. Yazmak için saatin yanındaki simgeyi kullan.", "Ctrl+Alt+Space is used by another app. To type, use the icon next to the clock."), Mood.Problem);
    }

    public void End()
    {
        void Try(string what, Action action) => Guard.Run($"ending: {what}", action);
        Try("memory", store.WriteNow);
        Try("tray", () => tray?.Dispose());
        Try("key", () => { if (keys is not null) { Native.UnregisterHotKey(keys.Handle, 1); keys.Dispose(); } });
        Try("watch", watch.Dispose);
        Try("listener", listener.Dispose);
        Try("camera", eye.Stop);
        Try("speech", speech.Dispose);
        Try("jobs", jobs.ShutDown);
        Try("assistant", brain.Dispose);
        Log.Write("ended");
    }

    public void Save() => Guard.Run("saving", store.WriteNow);

    // MARK: Windows

    public void ShowHome()
    {
        home ??= new HomeWindow(new HomeContext { Assistants = assistants, Chosen = () => Chosen, Trouble = () => Trouble, Talk = talk, Speech = speech, Renew = () => { Renew(); jobs.Renew(); }, Paper = ink.OnPaper });
        home.Open();
    }

    private void ShowSetup() => ShowSetup(null);

    private void ShowSetup(AssistantState? state)
    {
        if (setup is null)
        {
            setup = new SetupWindow(assistants, () => Chosen, speech, settings, state, () => { if (isStarted) Renew(); else StartAssistant(); });
            setup.Closed += (_, _) => setup = null;
            setup.Show();
        }
        setup.Activate();
    }

    public void ShowJobs(bool on)
    {
        // On the other side when the orb and its answers are on the right.
        var carry = stage.Carry;
        if (on) { jobsWindow.Open(carry.Home.X > carry.Width - 560 && carry.Home.Y < carry.Height * 0.55); stage.Raise(); }
        else jobsWindow.FadeOut();
    }

    public void ShowMuted(bool on) => tray?.Show(on);
}
