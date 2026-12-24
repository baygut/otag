using System.Diagnostics;
using System.Threading.Channels;

namespace Otag;

/// <summary>The microphone of the PC, as 16 kHz sound in one channel.</summary>
public interface IMicrophone
{
    /// <summary>Opens it. Throws, with words for the user, when there is none or it is not allowed.</summary>
    Task Open(Action<float[]> onSound, Action<string> onLost, CancellationToken cancel);
    /// <summary>Lets go of it completely: Windows then shows no microphone in use, and the sound of the PC is as before.</summary>
    Task Close();
}

public interface IRecognizer
{
    /// <summary>Null when nothing was said, or it could not be made out.</summary>
    Task<Heard?> Recognize(float[] sound);
}

/// <summary>
/// Listens from the moment it starts and hands over one sentence at each pause. Sound becomes text on this PC and
/// never leaves it. The Mac app has live words from macOS; here there is one recognizer, so a first quiet moment and
/// long speech take the place of live words. The events come on a thread of its own.
/// </summary>
public sealed class Listener(IMicrophone microphone, IRecognizer recognizer) : IDisposable
{
    /// <summary>What was said so far, at a first quiet moment. More may follow.</summary>
    public Action<string> OnPartial { get; set; } = _ => { };
    public Action<Utterance> OnUtterance { get; set; } = _ => { };
    /// <summary>A sentence just ended; its text comes a moment later.</summary>
    public Action OnPause { get; set; } = () => { };
    /// <summary>What sounded like a sentence was none.</summary>
    public Action OnNothing { get; set; } = () => { };
    /// <summary>Somebody begins to speak.</summary>
    public Action OnVoice { get; set; } = () => { };
    /// <summary>How loud the voice is and its five tones, for the orb.</summary>
    public Action<double, double[]> OnLevel { get; set; } = (_, _) => { };
    public Action<string> OnProblem { get; set; } = _ => { };
    /// <summary>Finds a command that must not wait for a pause, such as "videoyu durdur" while a video talks.</summary>
    public Func<string, string?> Urgent { get; set; } = _ => null;
    /// <summary>While the page flows, a lone "dur" must be known at once.</summary>
    public Func<bool> InHurry { get; set; } = () => false;

    /// <param name="Began">When the voice began, and how long it spoke, to find out where the mouse was at a word.</param>
    public sealed record Utterance(string Text, bool IsUnsure, double Delay, DateTime Began, double Seconds);

    private readonly Ear ear = new();
    private readonly Tones tones = new();
    private readonly SemaphoreSlim opening = new(1);
    private Channel<float[]>? sounds;
    private CancellationTokenSource? running;
    private volatile bool muted = true;
    /// <summary>Sentences are handed over in the order they were said.</summary>
    private Task before = Task.CompletedTask;
    private (string Words, long At) handedOver = ("", 0);

    public bool IsMuted => muted;

    /// <summary>Opens or closes the microphone itself, not just the results.</summary>
    public async Task SetMuted(bool on)
    {
        if (muted == on) return;
        muted = on;
        await opening.WaitAsync();
        try
        {
            if (on) await Shut(); else if (running is null) await Open();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.Error("the microphone", error);
            muted = true;
            await Shut();
            OnProblem(error.Message);
        }
        finally { opening.Release(); }
    }

    private async Task Open()
    {
        running = new CancellationTokenSource();
        var mine = running.Token;
        // Old sound is dropped rather than heard late when the PC cannot keep up.
        sounds = Channel.CreateBounded<float[]>(new BoundedChannelOptions(3000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        var (reader, writer) = (sounds.Reader, sounds.Writer);
        ear.Forget();
        _ = Task.Run(() => Hear(reader, mine), CancellationToken.None);
        await microphone.Open(s => writer.TryWrite(s), why => Guard.Later("reopening the microphone", () => Reopen(why, mine)), mine);
    }

    private async Task Shut()
    {
        running?.Cancel();
        running = null;
        sounds?.Writer.TryComplete();
        await microphone.Close();
        OnLevel(0, new double[5]);
    }

    /// <summary>Headphones plugged in or out: the device may be back in a moment, under another name.</summary>
    private async Task Reopen(string why, CancellationToken old)
    {
        Log.Write($"microphone lost: {why}");
        await opening.WaitAsync();
        try
        {
            if (muted || old.IsCancellationRequested) return;
            for (var tries = 1; ; tries++)
            {
                await Shut();
                await Task.Delay(600 * tries);
                if (muted) return;
                try { await Open(); Log.Write("microphone is back"); return; }
                catch (Exception error) when (tries < 5) { Log.Write($"not yet: {error.Message}"); }
            }
        }
        catch (Exception error) { Log.Error("reopening the microphone", error); muted = true; await Shut(); OnProblem(error.Message); }
        finally { opening.Release(); }
    }

    private async Task Hear(ChannelReader<float[]> reader, CancellationToken cancel)
    {
        (long Mark, Task<Heard?> Text)? early = null;
        try
        {
            await foreach (var sound in reader.ReadAllAsync(cancel))
            {
                ear.IsHurried = InHurry();
                var (level, bands) = tones.Measure(sound);
                OnLevel(level, bands);
                switch (ear.Take(sound))
                {
                    case Ear.Signs.Began: OnVoice(); break;
                    case Ear.Signs.Dip:
                        var mark = ear.Mark;
                        var text = Recognize(ear.Sentence());
                        early = (mark, text);
                        Follow(text, () => ear.Mark == mark && ear.IsSpeaking, cancel);
                        break;
                    case Ear.Signs.Long: LookForUrgent(ear.Tail(3.5), cancel); break;
                    case Ear.Signs.Over:
                        var known = early is { } e && e.Mark == ear.Mark ? e.Text : Recognize(ear.Sentence());
                        early = null;
                        Finish(known, ear.Length, ear.Quiet, ear.Voiced, cancel);
                        ear.Clear();
                        break;
                }
                if (Interlocked.Exchange(ref dropped, 0) == 1) { ear.Clear(); early = null; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { Log.Error("listening", error); OnProblem(error.Message); }
    }

    /// <summary>Set when a command was taken out of running speech; the rest of that speech is over with it.</summary>
    private int dropped;
    private long urgentAt;

    private Task<Heard?> Recognize(float[] sound) => Task.Run(async () =>
    {
        try { return await recognizer.Recognize(sound); }
        catch (Exception error) { Log.Error("recognizing speech", error); return null; }
    });

    /// <summary>Tells about the words at a first quiet moment, and acts at once on what must not wait.</summary>
    private async void Follow(Task<Heard?> text, Func<bool> isStillSo, CancellationToken cancel)
    {
        if (await text is not { } heard || cancel.IsCancellationRequested) return;
        Guard.Run("early words", () =>
        {
            if (!isStillSo()) return;
            if (!TakeUrgent(heard.Text)) OnPartial(heard.Text);
        });
    }

    private async void LookForUrgent(float[] sound, CancellationToken cancel)
    {
        if (await Recognize(sound) is { } heard && !cancel.IsCancellationRequested) Guard.Run("urgent words", () => TakeUrgent(heard.Text));
    }

    private bool TakeUrgent(string words)
    {
        if (Urgent(words) is not { } command) return false;
        // The same command is found again in the next stretch of sound.
        if (Since.Seconds(Interlocked.Exchange(ref urgentAt, Stopwatch.GetTimestamp())) < 2.5) return true;
        Interlocked.Exchange(ref dropped, 1);
        OnUtterance(new(command, false, 0, DateTime.Now, 0));
        return true;
    }

    private void Finish(Task<Heard?> text, double seconds, double quiet, double voiced, CancellationToken cancel)
    {
        var ended = Stopwatch.GetTimestamp();
        var began = DateTime.Now.AddSeconds(-seconds - quiet);
        // A very short sound is often nothing; the orb should not jump at each one.
        if (voiced > 0.3) OnPause();
        var last = before;
        before = Task.Run(async () =>
        {
            await last;
            var heard = await text;
            if (cancel.IsCancellationRequested) return;
            Guard.Run("a sentence", () =>
            {
                // It was acted on already, at the first quiet moment.
                var isDone = Since.Seconds(Interlocked.Read(ref urgentAt)) < quiet + Since.Seconds(ended) + 0.3 && heard is not null && Urgent(heard.Text) is not null;
                if (heard is null || isDone) { OnNothing(); return; }
                if (heard.Text == handedOver.Words && Since.Seconds(handedOver.At) < 1.5) { OnNothing(); return; }
                handedOver = (heard.Text, Stopwatch.GetTimestamp());
                OnUtterance(new(heard.Text, heard.Sure < SpeechText.Unsure, quiet + Since.Seconds(ended), began, seconds));
            });
        }, CancellationToken.None);
    }

    public void Dispose()
    {
        muted = true;
        running?.Cancel();
        sounds?.Writer.TryComplete();
        Guard.Later("closing the microphone", microphone.Close);
    }
}
