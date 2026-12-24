namespace Otag;

/// <summary>
/// What Otag shows next to the orb: its mood, what it says or does, cards and approvals. The windows only draw it.
/// Main thread, except <see cref="SetLevel"/>.
/// </summary>
public sealed class HudState(IMain main)
{
    public Mood Mood { get; private set; } = Mood.Muted;
    public string Text { get; private set; } = "";
    public string Step { get; private set; } = "";
    public bool IsTyping { get; private set; }
    /// <summary>Running background jobs, shown as a small number.</summary>
    public int Running { get; private set; }
    /// <summary>Newest first, three at most, so that the screen stays the user's.</summary>
    public IReadOnlyList<Card> Cards => cards;
    /// <summary>Jobs that wait for a yes, oldest first.</summary>
    public IReadOnlyList<Job> Approvals { get; private set; } = [];
    /// <summary>Since when the newest approval can be seen. A yes from before that was about something else.</summary>
    public DateTime AskedAt { get; private set; }
    public event Action? Changed;

    private readonly List<Card> cards = [];
    private Mood resting = Mood.Muted;
    /// <summary>Something is being looked up: the orb goes on turning after "Bakıyorum".</summary>
    private bool isLooking;
    private IDisposable? clear;

    private volatile Voice voice = new(0, []);
    private sealed record Voice(double Level, double[] Tones);
    /// <summary>How loud the voice is and its five tones, 0 to 1. The orb asks for them at each frame.</summary>
    public (double Level, double[] Tones) Sound => (voice.Level, voice.Tones);
    public void SetLevel(double level, double[] tones) => voice = new(level > 0.02 ? level : 0, tones);

    private Mood Calm => resting != Mood.Idle ? resting : Approvals.Count > 0 ? Mood.Question : isLooking ? Mood.Working : Mood.Idle;
    private bool IsQuiet => Text.Length == 0 && Step.Length == 0;

    /// <summary>What the jobs in the background need from the orb.</summary>
    public void Follow(int running, bool looking, IReadOnlyList<Job> approvals)
    {
        // The numbers of two programs may be the same, so the job belongs to it.
        List<string> now = [.. approvals.Select(j => $"{j.Id}/{j.Approval?.Request}")];
        var same = now.SequenceEqual(shown);
        if (running == Running && looking == isLooking && same) return;
        (Running, isLooking) = (running, looking);
        if (!same) { (Approvals, AskedAt) = ([.. approvals], main.Now); shown = now; }
        if (IsQuiet && (Mood != Mood.Working || !looking)) Mood = Calm;
        Changed?.Invoke();
    }
    private List<string> shown = [];

    public void SetResting(Mood mood)
    {
        resting = mood;
        if (IsQuiet) Mood = Calm;
        if (mood == Mood.Muted) SetLevel(0, []);
        Changed?.Invoke();
    }

    /// <summary>Something is being heard. The words themselves are not shown.</summary>
    public void Listening()
    {
        if (Mood is Mood.Question or Mood.Working || Mood == Calm) return;
        Mood = Calm;
        Changed?.Invoke();
    }

    private void Change(string text, string step, Mood mood) { (Text, Step, Mood) = (text, step, mood); Changed?.Invoke(); }

    /// <summary>The orb itself shows the thinking; words come only with a step that says more.</summary>
    public void Working(string step = "") { clear?.Dispose(); Change("", step, Mood.Working); }

    public void Say(string text, Mood mood = Mood.Idle, double? seconds = null)
    {
        clear?.Dispose();
        Change(text, "", mood == Mood.Idle ? Calm : mood);
        // Time to notice it, plus time to read it.
        Rest(seconds ?? (mood == Mood.Question ? 60 : Math.Min(25, 5 + text.Length * 0.07)));
    }

    public void Hint(string text, Mood mood = Mood.Idle) => Say(text, mood, 2.5);

    public void Rest(double after = 0)
    {
        clear?.Dispose();
        clear = main.After(after, () => { if (!IsTyping) Change("", "", Calm); });
    }

    // MARK: Cards

    public void Show(Card card)
    {
        cards.Insert(0, card);
        if (cards.Count > 3) cards.RemoveRange(3, cards.Count - 3);
        Changed?.Invoke();
    }

    public void Close(Guid id) { if (cards.RemoveAll(c => c.Id == id) > 0) Changed?.Invoke(); }
    public void CloseCards() { if (cards.Count > 0) { cards.Clear(); Changed?.Invoke(); } }

    // MARK: Typing

    public void StartTyping() { clear?.Dispose(); (Text, Step, IsTyping) = ("", "", true); Changed?.Invoke(); }
    public void StopTyping() { IsTyping = false; if (IsQuiet) Mood = Calm; Changed?.Invoke(); }
}
