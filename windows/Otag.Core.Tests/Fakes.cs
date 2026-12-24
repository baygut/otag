using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // The language of the texts is one for all.

namespace Otag.Tests;

/// <summary>A Turkish PC writes 0,5 and turns I into ı. Everything must work there too: run the tests with OTAG_TEST_CULTURE=tr-TR.</summary>
internal static class Culture
{
    [ModuleInitializer]
    internal static void Set()
    {
        if (Environment.GetEnvironmentVariable("OTAG_TEST_CULTURE") is not { Length: > 0 } name) return;
        var culture = CultureInfo.GetCultureInfo(name);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
    }
}

/// <summary>A main thread whose clock the test turns.</summary>
internal sealed class ManualMain : IMain
{
    private readonly List<(DateTime At, int Order, Action Action)> later = [];
    private int order;
    public DateTime Now { get; private set; } = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Local);

    public void Post(Action action) => action();
    public T Ask<T>(Func<T> question) => question();

    public IDisposable After(double seconds, Action action)
    {
        var item = (Now.AddSeconds(seconds), order++, action);
        later.Add(item);
        return new Ending(() => later.Remove(item));
    }

    public void Pass(double seconds)
    {
        var end = Now.AddSeconds(seconds);
        while (later.Where(l => l.At <= end).OrderBy(l => l.At).ThenBy(l => l.Order).Cast<(DateTime At, int, Action Action)?>().FirstOrDefault() is { } next)
        {
            later.RemoveAll(l => l.Order == next.Item2);
            Now = next.At > Now ? next.At : Now;
            next.Action();
        }
        Now = end;
    }
}

internal sealed class Ending(Action action) : IDisposable { public void Dispose() => action(); }

/// <summary>A main thread of its own, for tests in which the agent runs beside it.</summary>
internal sealed class ThreadMain : IMain, IDisposable
{
    private readonly BlockingCollection<Action> queue = [];
    private readonly Thread thread;
    public DateTime Now => DateTime.Now;

    public ThreadMain()
    {
        thread = new Thread(() => { foreach (var action in queue.GetConsumingEnumerable()) Guard.Run("test main", action); }) { IsBackground = true };
        thread.Start();
    }

    public void Post(Action action) { try { queue.Add(action); } catch (InvalidOperationException) { } }

    public T Ask<T>(Func<T> question)
    {
        if (Thread.CurrentThread == thread) return question();
        var done = new TaskCompletionSource<T>();
        Post(() => { try { done.SetResult(question()); } catch (Exception e) { done.SetException(e); } });
        return done.Task.Result;
    }

    public IDisposable After(double seconds, Action action)
    {
        var isOver = false;
        var timer = new Timer(_ => Post(() => { if (!isOver) action(); }), null, TimeSpan.FromSeconds(seconds), Timeout.InfiniteTimeSpan);
        return new Ending(() => { isOver = true; timer.Dispose(); });
    }

    public void Dispose() => queue.CompleteAdding();
}

/// <summary>A model that answers from a list. Each entry is one reply with its lines.</summary>
internal sealed class ScriptBrain(params string[] replies) : IBrain
{
    private readonly Queue<string> script = new(replies);
    private readonly ConcurrentQueue<Reply> out_ = new();
    public List<(string Text, byte[]? Jpeg)> Sent { get; } = [];
    public string Model { get; set; } = "m";
    public string Effort { get; set; } = "e";
    public string Timing => "reply";
    public int Restarts { get; private set; }
    public Func<string, string?>? Answer { get; set; }

    public void Start() { }
    public void Stop() { }
    public void Dispose() { }
    public void Restart() { Restarts++; out_.Clear(); }
    public void Resend() => Send(Sent[^1].Text, Sent[^1].Jpeg);
    public void Interrupt() { }
    public bool IsConnection(string error) => error.Contains("ECONN");
    public string ToName => "Test";

    public void Send(string text, byte[]? jpeg = null)
    {
        lock (Sent) Sent.Add((text, jpeg));
        var reply = Answer?.Invoke(text) ?? (script.Count > 0 ? script.Dequeue() : "done boş");
        if (reply.StartsWith("ERROR ")) { out_.Enqueue(Reply.End(reply[6..])); return; }
        foreach (var line in reply.Split('\n')) out_.Enqueue(Reply.Of(line));
        out_.Enqueue(Reply.End());
    }

    public Reply Next(TimeSpan timeout)
    {
        for (var i = 0; i < 400; i++) { if (out_.TryDequeue(out var r)) return r; Thread.Sleep(5); }
        return Reply.End(Reply.Silent);
    }
}

internal sealed class FakeApps(params string[] names) : IAppList { public IReadOnlyCollection<string> Names { get; } = names; }

/// <summary>A PC that only writes down what is done to it.</summary>
internal sealed class FakeDesktop : IDesktop, IGlideHands, IAppList
{
    public List<string> Done { get; } = [];
    public Front? Now { get; set; } = new(1, 10, "Chrome");
    public List<Control> Controls { get; set; } =
    [
        new("button", "Gönder", "", new(100, 100, 40, 20), false),
        new("edit", "Mesaj", "", new(100, 200, 400, 60), true),
        new("listitem", "Ali", "", new(10, 50, 80, 300), false),
    ];
    public Func<string, (bool, bool)> Finds { get; set; } = _ => (false, true);
    public Spot Mouse { get; set; } = new(500, 400);
    public (Control, string)? Below { get; set; }
    public string? KeysProblem { get; set; }
    public IReadOnlyCollection<string> Names { get; set; } = ["Google Chrome", "Microsoft Teams", "Notepad"];
    public IAppList Apps => this;

    private string? Do(string what) { lock (Done) Done.Add(what); return null; }
    private static string At(Spot p) => FormattableString.Invariant($"{p.X:0},{p.Y:0}");

    public Front? FrontWindow() => Now;
    public Snapshot Capture(Front? of = null) => new(of ?? Now, "Sayfa", [.. Controls], 5);
    public (Control Control, string Around)? Under(Spot point, Front front) => Below;
    public (bool InBox, bool OnPage) Find(string words, Front front) => Finds(words);
    public Func<Control, Box> Places { get; set; } = c => c.Frame;
    public Box PlaceOf(Control control) => Places(control);
    public Box? WindowFrame() => new(0, 0, 1000, 800);
    public Shot? Picture() => new([1, 2, 3], new(0, 0, 1000, 800), 0.5);
    public Box? Uncovered(Box at) => new(0, 0, 1000, 760);
    public string? Press(Control control) => Do($"press {control.Name}");
    public string? Click(Spot at, MouseButton button = MouseButton.Left, int count = 1) => Do($"click {At(at)} {button} {count}");
    public void Drag(Spot from, Spot to) => Do($"drag {At(from)} {At(to)}");
    public void Type(string text) => Do($"type {text}");
    public string? Replace(Control control, string text) => Do($"set {control.Name}={text}");
    public string? Keys(string combination) { Do($"keys {combination}"); return KeysProblem; }
    public string? PastePicture(byte[] png) => Do("paste");
    public void Scroll(bool up, int pages, Box? over) => Do(FormattableString.Invariant($"scroll {(up ? "up" : "down")} {pages} {over?.W:0}x{over?.H:0}"));
    public string? Media(bool play) => Do(play ? "play" : "pause");
    public string? OpenApp(string name) { Now = new(2, 20, name); return Do($"open {name}"); }
    public string? OpenAddress(string address) => Do($"url {address}");
    public string? Arrange(string how, string app) => Do($"window {how} {app}".Trim());
    public string? SwitchDesktop(string which) => Do($"desktop {which}");
    public bool IsApp(Front front, string name) => front.App == name;
    public bool OpensAddresses(Front front) => true;

    public void MoveMouse(Spot to) { Mouse = to; Do($"mouse {At(to)}"); }
    public int Wheeled { get; private set; }
    public List<int> Wheels { get; } = [];
    public void Wheel(int units) { Wheeled += units; Wheels.Add(units); }
    public IReadOnlyDictionary<string, Spot> Marks(Box area) => new Dictionary<string, Spot>();
}

internal sealed class FakeInk : IInk
{
    public List<string> Done { get; } = [];
    public bool IsShowing => HasArt;
    public bool HasArt { get; set; }
    public void Mark(MarkKind kind, Box around, string label, double seconds = 15) => Done.Add(FormattableString.Invariant($"{kind} {around.X:0},{around.Y:0},{around.W:0},{around.H:0} {label}").Trim());
    public void Open(string place, string size, Box? over) => Done.Add($"open {place} {size}{(over is null ? "" : " over")}");
    public bool Pen(string path, uint color, double width, bool shade)
    {
        if (SvgPath.Parse(path) is null) return false;
        Done.Add(FormattableString.Invariant($"{(shade ? "shade" : "pen")} {color:X6} {width} {path}"));
        return HasArt = true;
    }
    public void Letters(string text, double x, double y, double size, uint color) => Done.Add(FormattableString.Invariant($"letters {text} {x} {y} {size} {color:X6}"));
    public void Clear() { HasArt = false; Done.Add("clear"); }
    public void ClearMarks() { }
    public byte[]? Picture() => HasArt ? [9] : null;
    public byte[]? OnPaper(byte[] png) => png;
}

internal sealed class FakeWindows : IWindows
{
    public List<string> Done { get; } = [];
    public void ShowJobs(bool on) => Done.Add($"jobs {on}");
    public void ShowHome() => Done.Add("home");
    public void ShowMuted(bool on) => Done.Add($"muted {on}");
}

internal sealed class FakeCamera : ICameraDevice
{
    public Action<CameraFrame>? Frames { get; private set; }
    public string? Problem { get; set; }
    public int LetterCount { get; set; } = 40;
    public int Starts { get; private set; }
    public int Stops { get; private set; }
    public Task<string?> Start(Action<CameraFrame> onFrame, Action<string> onLost) { Starts++; Frames = onFrame; return Task.FromResult(Problem); }
    public void Stop() => Stops++;
    public Task<int> Letters(CameraFrame frame) => Task.FromResult(LetterCount);
}

internal sealed class FakeWorker(DateTime? ready = null) : IWorker
{
    public List<string> Said { get; } = [];
    public List<bool> Decided { get; } = [];
    public bool IsStopped { get; private set; }
    public DateTime Born { get; set; } = DateTime.UtcNow;
    public DateTime ReadyAt => ready ?? DateTime.MinValue;
    public Action<WorkerNews> OnNews { get; set; } = _ => { };
    public void Say(string text) => Said.Add(text);
    public void Decide(Approval approval, bool yes) => Decided.Add(yes);
    public void Stop() => IsStopped = true;

    public static Approval Asks(string action, params (string, string)[] details) => new(Guid.NewGuid().ToString(), "Gmail", action, details, default);
}

internal static class Here
{
    /// <summary>A new folder for one test.</summary>
    public static string Folder() => Directory.CreateTempSubdirectory("otag-test-").FullName;

    public static void Until(Func<bool> condition, string what = "it", double seconds = 10)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!condition()) { Assert.True(Since.Seconds(start) < seconds, $"{what} did not happen"); Thread.Sleep(10); }
    }
}
