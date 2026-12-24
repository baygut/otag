using System.Diagnostics;
using System.Globalization;

namespace Otag;

/// <summary>The lines of a reply on their way from the process to the agent. The same for every assistant.</summary>
public sealed class Replies
{
    private readonly Lock gate = new();
    private readonly SemaphoreSlim arrived = new(0);
    private readonly Queue<Reply> waiting = [];
    private string partial = "";
    private long lastSign = Stopwatch.GetTimestamp(), sent = Stopwatch.GetTimestamp();

    public string Timing { get; private set; } = "";
    /// <summary>Silence is normal for this long, whatever <see cref="Next"/> is told: the model thinks, and says so once.</summary>
    public TimeSpan Patience { get; set; }

    /// <summary>A new request goes out.</summary>
    public void Begin() { sent = Stopwatch.GetTimestamp(); Timing = "reply"; Alive(); }
    /// <summary>The process gave a sign of life.</summary>
    public void Alive() => Interlocked.Exchange(ref lastSign, Stopwatch.GetTimestamp());
    public void Mark(string what) => Timing += $"{(Timing == "reply" ? "" : ",")} {what} {Since.Seconds(sent).ToString("0.00", CultureInfo.InvariantCulture)}s";

    /// <summary>Nothing of an old reply may be left for the next request.</summary>
    public void Clear() { lock (gate) { waiting.Clear(); partial = ""; } Patience = default; }

    /// <summary>The next piece of the reply. Each line goes out as soon as it is whole.</summary>
    public void Write(string piece)
    {
        lock (gate)
        {
            partial += piece;
            while (partial.IndexOf('\n') is var end and >= 0) { Flush(partial[..end]); partial = partial[(end + 1)..]; }
        }
    }

    /// <summary>The last line has no line break after it.</summary>
    public void EndLine() { lock (gate) { Flush(partial); partial = ""; } }
    public void Drop() { lock (gate) partial = ""; }
    public void Line(string line) { lock (gate) Flush(line); }
    public void End(string? error = null) { lock (gate) Add(Reply.End(error)); }

    private void Flush(string line)
    {
        var clean = line.Trim(' ', '\t', '\r');
        if (clean.Length > 0 && !clean.StartsWith("```", StringComparison.Ordinal)) Add(Reply.Of(clean));
    }

    private void Add(Reply reply) { waiting.Enqueue(reply); arrived.Release(); }

    public Reply Next(TimeSpan timeout)
    {
        while (true)
        {
            lock (gate) if (waiting.TryDequeue(out var reply)) return reply;
            if (Stopwatch.GetElapsedTime(Interlocked.Read(ref lastSign)) > (timeout > Patience ? timeout : Patience)) return Reply.End(Reply.Silent);
            arrived.Wait(500);
        }
    }

    public static bool IsConnection(string error)
    {
        string[] signs = ["unable to connect", "certificate", "econn", "enotfound", "etimedout", "timed out", "socket", "network", "overloaded", "529", "503", "502"];
        return signs.Any(s => error.Contains(s, StringComparison.OrdinalIgnoreCase));
    }
}
