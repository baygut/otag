namespace Otag;

/// <summary>What scrolling needs from the PC.</summary>
public interface IGlideHands
{
    Spot Mouse { get; }
    void MoveMouse(Spot to);
    /// <summary>Turns the wheel over whatever is under the mouse; up is positive, 120 is one notch.</summary>
    void Wheel(int units);
    /// <summary>
    /// Finds a few texts in the area and says where they are now, by a name that stays the same while they scroll.
    /// May take a moment, so it is asked for on another thread.
    /// </summary>
    IReadOnlyDictionary<string, Spot> Marks(Box area);
}

/// <summary>
/// Scrolling that flows until the user says stop. It speeds up and slows down softly, and takes a few words on the
/// way ("daha hızlı", "yavaş", "yukarı") without asking the model. Main thread; <see cref="Tick"/> comes from the
/// app about sixty times a second while it is on.
/// </summary>
public sealed class Glider(IMain main, IGlideHands hands)
{
    public enum Reason { Asked, User, End, Late }

    public Action<Reason> OnEnd { get; set; } = _ => { };
    /// <summary>Tells the app to start or stop calling <see cref="Tick"/>.</summary>
    public Action<bool> OnRunning { get; set; } = _ => { };

    /// <summary>Asked by the listener on its own thread too.</summary>
    public bool IsOn => flowing;
    private volatile bool flowing;
    /// <summary>A "dur" that comes just after the end still belongs to the scrolling, not to the music.</summary>
    public bool JustEnded => (main.Now - ended).TotalSeconds < 3;

    /// <summary>A notch of the wheel moves a page by about this many points in most apps.</summary>
    private const double UnitsPerPoint = 1.2;

    // Points per second; up is positive, as for a wheel.
    private double speed, goal, rest;
    private Box area;
    /// <summary>Where the mouse was, when it had to be moved onto the page.</summary>
    private Spot? home;
    private Spot parked;
    private (GlideWords.Word Word, DateTime At)? heard;
    private DateTime began, ended = DateTime.MinValue;
    private Reason reason;
    private int run;

    public void Start(GlideWords.Request request, Box? over)
    {
        if (over is not { W: > 2, H: > 2 } place) return;
        goal = (request.Up ? 1 : -1) * request.Speed;
        area = place;
        if (flowing) return;
        (speed, rest, began, heard, home, isCoarse, stuck, marks, reason) = (0, 0, main.Now, null, null, false, 0, null, Reason.Asked);
        // The wheel acts on what is under the mouse. A mouse that is on the page already stays there.
        if (!place.Grow(-place.W * 0.2, -place.H * 0.1).Contains(hands.Mouse))
        {
            home = hands.Mouse;
            parked = new(Math.Round(place.Center.X), Math.Round(place.Center.Y + place.H * 0.12));
            hands.MoveMouse(parked);
        }
        flowing = true;
        run++;
        OnRunning(true);
        Probe(run);
    }

    public void Apply(GlideWords.Word word)
    {
        // The same words may be reported twice: once early, once when the sentence is over.
        if (heard is { } h && h.Word == word && (main.Now - h.At).TotalSeconds < 1.2) return;
        heard = (word, main.Now);
        void Set(double size) => goal = (goal < 0 ? -1 : 1) * Math.Clamp(size, 50, 2400);
        switch (word)
        {
            case GlideWords.Word.Stop: (goal, reason) = (0, Reason.Asked); break;
            case GlideWords.Word.Faster: Set(Math.Abs(goal) * 1.8); break;
            case GlideWords.Word.Slower: Set(Math.Abs(goal) / 1.8); break;
            case GlideWords.Word.Up: goal = Math.Abs(goal); break;
            case GlideWords.Word.Down: goal = -Math.Abs(goal); break;
        }
    }

    /// <summary>The tail of a command that was already carried out.</summary>
    public bool IsRest(string words) => heard is { } h && (main.Now - h.At).TotalSeconds < 3 && GlideWords.IsRest(words);

    /// <summary>At once: the user took over, or something else is to happen on the screen.</summary>
    public void Stop(Reason why)
    {
        if (!flowing) return;
        flowing = false;
        ended = main.Now;
        OnRunning(false);
        if (home is { } back && hands.Mouse.To(parked) < 3) hands.MoveMouse(back);
        home = null;
        OnEnd(why);
    }

    public void Tick(double seconds)
    {
        if (!flowing) return;
        var dt = Math.Clamp(seconds, 0.001, 0.05);
        speed += (goal - speed) * (1 - Math.Exp(-dt * (goal == 0 ? 9 : 4)));
        if (goal == 0 && Math.Abs(speed) < 14) { Stop(reason); return; }
        // The mouse left the page: that is the user, who wants it back.
        if (!area.Grow(4, 4).Contains(hands.Mouse)) { Log.Write("  mouse left the page"); Stop(Reason.User); return; }
        if ((main.Now - began).TotalSeconds > 600) { Stop(Reason.Late); return; }
        rest += speed * dt * UnitsPerPoint;
        var step = isCoarse ? 120 : 1;
        var whole = (int)Math.Truncate(rest / step) * step;
        rest -= whole;
        if (whole != 0) hands.Wheel(whole);
    }

    // MARK: The end of the page

    private IReadOnlyDictionary<string, Spot>? marks;
    private int stuck;
    /// <summary>Some older apps only know whole notches of the wheel. When nothing moves, that is tried before giving up.</summary>
    private bool isCoarse;

    /// <summary>
    /// Remembers a few texts on the page and looks whether they still move. If none does, this is the end. Fixed
    /// headers never move, so one moving text is enough to go on.
    /// </summary>
    private void Probe(int mine)
    {
        main.After(0.7, () =>
        {
            if (!flowing || run != mine) return;
            var place = area;
            Task.Run(() => Guard.Get<IReadOnlyDictionary<string, Spot>>("looking for the end of the page", new Dictionary<string, Spot>(), () => hands.Marks(place)))
                .ContinueWith(found => main.Post(() => { if (flowing && run == mine) { Compare(found.Result); if (flowing) Probe(mine); } }), TaskScheduler.Default);
        });
    }

    internal void Compare(IReadOnlyDictionary<string, Spot> now)
    {
        var before = marks;
        marks = now;
        if (goal == 0 || before is null || before.Count < 2 || now.Count < 2) return;
        // All of them at the same places: nothing moved. Any text that came, went or moved means that it flows.
        var still = before.Count == now.Count && before.All(m => now.TryGetValue(m.Key, out var at) && at.To(m.Value) < 2);
        stuck = still ? stuck + 1 : 0;
        if (stuck < 2) return;
        if (!isCoarse && (main.Now - began).TotalSeconds < 5) { (isCoarse, stuck, rest) = (true, 0, 0); Log.Write("  the page does not move; trying whole notches"); return; }
        Stop(Reason.End);
    }
}
