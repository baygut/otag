using System.Diagnostics;
using static Otag.Texts;

namespace Otag;

/// <summary>The camera of the PC. Pictures come on a thread of its own.</summary>
public interface ICameraDevice
{
    /// <summary>Opens the camera. Gives back what went wrong, in the user's words, or null.</summary>
    Task<string?> Start(Action<CameraFrame> onFrame, Action<string> onLost);
    /// <summary>Lets go of the camera, so that its light goes out.</summary>
    void Stop();
    /// <summary>How many letters there are in a picture; 0 when it cannot be known.</summary>
    Task<int> Letters(CameraFrame frame);
}

/// <summary>
/// Looks at what the user holds up. It opens, watches the picture on this PC, and takes a look by itself as soon as
/// something is steady and sharp. It stays open while the look is being read, so that a better one can follow, and
/// closes the moment the answer begins. Main thread, except where noted.
/// </summary>
public sealed class CameraControl(IMain main, ICameraDevice device)
{
    public bool IsOpen { get; private set; }
    /// <summary>What it is doing, or what would help, in a few words.</summary>
    public string Note { get; private set; } = "";
    public bool IsReading { get; private set; }
    /// <summary>Open, or opening, before anybody has asked for a look.</summary>
    public bool IsAhead { get; private set; }
    public event Action? Changed;

    private readonly CameraWatch watch = new();
    private readonly Lock gate = new();
    private Action<CameraLook>? done;
    /// <summary>Closed by the user while a look was being read: it must not open again by itself.</summary>
    private bool refused;
    private bool isStarting;
    private Action afterStart = () => { };
    private int generation;
    private volatile bool isCounting;
    private long counted;

    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private static string Asking => L("Bakıyorum, göster", "Looking, show me");

    /// <summary>The next good look. Opens the camera when it is not open yet. <paramref name="then"/> comes once.</summary>
    public void Look(string hint, Action<CameraLook> then)
    {
        if (refused) { refused = false; then(CameraLook.Cancelled); return; }
        done = then;
        // Nothing has been seen yet the first time, so there is nothing to put right.
        if (IsOpen) { Want(IsAhead ? "" : hint, !IsAhead); IsAhead = false; return; }
        Start(() => { IsAhead = false; Want("", false); });
    }

    /// <summary>
    /// Opens while they are still speaking, so that it already sees well when the sentence is over. If the rest of
    /// the sentence is about something else, <see cref="Close"/> ends it.
    /// </summary>
    public void GetReady()
    {
        if (IsOpen || isStarting) return;
        IsAhead = true;
        Start(() => { });
        var mine = generation;
        main.After(6, () => { if (IsAhead && generation == mine) Close(); });
    }

    private void Start(Action then)
    {
        afterStart = then;
        if (isStarting) return;
        isStarting = true;
        Note = Asking;
        var mine = ++generation;
        lock (gate) watch.Open(Now);
        Guard.Later("the camera", async () =>
        {
            string? problem;
            try { problem = await device.Start(f => See(f, mine), why => main.Post(() => { if (generation == mine) Finish(CameraLook.Failed(why)); })); }
            catch (Exception error) { Log.Error("opening the camera", error); problem = L("Kamera açılamadı.", "The camera could not be opened."); }
            main.Post(() =>
            {
                if (generation != mine) { return; }
                isStarting = false;
                if (problem is not null) { Finish(CameraLook.Failed(problem)); return; }
                lock (gate) watch.Open(Now);
                IsOpen = true;
                Changed?.Invoke();
                afterStart();
                afterStart = () => { };
            });
        });
    }

    private void Want(string hint, bool again)
    {
        (IsReading, Note) = (false, hint.Length == 0 ? Asking : hint);
        lock (gate) watch.Want(Now, again);
        Changed?.Invoke();
    }

    /// <summary>Closes at once: the answer has begun, or nobody needs it any more.</summary>
    public void Close()
    {
        (refused, IsAhead) = (false, false);
        if (!IsOpen && !isStarting) return;
        generation++;
        lock (gate) watch.Rest();
        (IsOpen, IsReading, isStarting) = (false, false, false);
        Guard.Run("closing the camera", device.Stop);
        Changed?.Invoke();
    }

    /// <summary>The user does not want it.</summary>
    public void Cancel()
    {
        if (!IsOpen && !isStarting) return;
        var isWaiting = done is not null;
        Finish(CameraLook.Cancelled);
        refused = !isWaiting;
    }

    private void Finish(CameraLook look)
    {
        if (look.Jpeg is null) Close();
        var then = done;
        done = null;
        then?.Invoke(look);
    }

    /// <summary>On the camera's own thread.</summary>
    private void See(CameraFrame frame, int mine)
    {
        if (generation != mine) return;
        Count(frame);
        bool take;
        lock (gate) take = watch.Look(frame, Now);
        if (!take) return;
        var jpeg = frame.Jpeg();
        main.Post(() =>
        {
            if (!IsOpen || generation != mine) return;
            if (jpeg is null) { lock (gate) watch.Want(Now, true); return; }
            (IsReading, Note) = (true, L("Yakaladım, okuyorum", "Got it, reading"));
            Changed?.Invoke();
            Finish(CameraLook.Of(jpeg));
        });
    }

    /// <summary>Counts letters about ten times a second, so that the rest of the PC keeps its strength.</summary>
    private void Count(CameraFrame frame)
    {
        if (isCounting || Since.Seconds(counted) < 0.1) return;
        isCounting = true;
        Guard.Later("counting letters", async () =>
        {
            try { var n = await device.Letters(frame); lock (gate) watch.Letters = n; }
            finally { counted = Stopwatch.GetTimestamp(); isCounting = false; }
        });
    }
}
