using System.Diagnostics;
using System.Globalization;
using static Otag.Texts;

namespace Otag;

/// <summary>What came of a task.</summary>
public sealed record Outcome(Outcome.Kinds Kind, string Text = "")
{
    public enum Kinds { Answer, Question, More, Ignored, Stopped, Problem }
}

/// <summary>
/// Carries out one task at a time: sends the words and the names of the controls to the model, and runs each command
/// the moment it is written. Runs on a thread of its own, except where noted. The commands are in AgentCommands.cs.
/// </summary>
public sealed partial class Agent(IBrain brain, IDesktop desktop, IAgentHost host)
{
    /// <summary>Whether a line begins with one of the commands.</summary>
    public static bool IsCommand(string line) => line.Trim().Length > 0 && Verbs.Contains(Split(line).Item1);

    public static readonly HashSet<string> Verbs =
    [
        "click", "double", "right", "drag", "set", "type", "press", "pause", "play", "open", "url", "scroll", "glide", "wait", "look", "see", "camera",
        "clickxy", "task", "check", "tell", "stoptask", "card", "closecards", "tasks", "save", "remember", "forget", "savedrawing", "attach", "export",
        "home", "window", "desktop", "highlight", "underline", "circle", "arrow", "drawxy", "canvas", "pen", "shade", "letters", "clear", "more", "ask",
        "ignore", "done",
    ];

    public IBrain Brain { get; } = brain;

    /// <summary>A request that was cut off, to be joined with the next words.</summary>
    private (string Text, long At)? unfinished;
    /// <summary>Words taken for talk with someone else. If that was wrong, the next words say so.</summary>
    private (string Text, long At)? skipped;
    /// <summary>A question the user has not answered yet.</summary>
    private (string Text, long At)? asked;
    private volatile bool stopRequested;
    private Shot? picture;
    /// <summary>The app the plan was made for. Keys go to whatever is in front, so check before sending any.</summary>
    private int? target;
    private int looks;
    private bool acted;
    private const int MostLooks = 5;

    /// <summary>The app the last task was about.</summary>
    public string Place { get; private set; } = "";

    // MARK: From other threads

    private readonly Lock gate = new();
    private readonly List<string> mail = [];
    private Spot? pointer;

    public void Stop() => stopRequested = true;

    /// <summary>Words said while a task runs. They reach that task at once instead of waiting behind it.</summary>
    public void Tell(string words) { lock (gate) mail.Add(words); }

    public List<string> TakeMail() { lock (gate) { List<string> all = [.. mail]; mail.Clear(); return all; } }

    private bool HasMail { get { lock (gate) return mail.Count > 0; } }

    /// <summary>Where the mouse was when the user said "this" or finished speaking.</summary>
    public Spot? Pointer { get { lock (gate) return pointer; } set { lock (gate) pointer = value; } }

    // MARK: The loop

    /// <summary>Pays the slow first request before the user asks for anything.</summary>
    public void WarmUp(string earlier = "")
    {
        Brain.Send((earlier.Length == 0 ? "" : $"Your conversation with the user so far. Do nothing about it now, but \"this\" or \"that\" may mean its last part:\n{earlier}\n\n")
            + "Warm-up, there is no task yet. Reply exactly: done ready");
        while (true)
        {
            var reply = Brain.Next(TimeSpan.FromSeconds(60));
            if (!reply.IsEnd) continue;
            Log.Write(reply.Error is null ? $"warmed up ({Brain.Timing})" : $"warm-up failed: {reply.Error}");
            WarmUpProblem = reply.Error is { } error ? Brain.Explain(error) : null;
            return;
        }
    }

    /// <summary>Why the first request failed, if it did.</summary>
    public string? WarmUpProblem { get; private set; }

    /// <summary>The rest of a cut-off request never came: act on what there is.</summary>
    public Outcome? RunUnfinished()
    {
        if (unfinished is not { } first) return null;
        unfinished = null;
        return Run(first.Text, true, "The user has stopped talking. Do not reply more: act, or ask.");
    }

    /// <summary>Runs a task, and once more on a fresh connection if the model never answered.</summary>
    public Outcome Run(string task, bool heard = false, string note = "")
    {
        looks = 0;
        try
        {
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                var outcome = Attempt(task, heard, note);
                if (outcome is not { Kind: Outcome.Kinds.Problem, Text: Reply.Silent }) return outcome;
                Log.Write("no reply; starting a new connection");
                host.Step(L("Bağlantı yenileniyor", "Reconnecting"));
                try { Brain.Restart(); }
                catch (Exception error) { Log.Error("restarting the assistant", error); return Problem(error.Message); }
                // Steps may already have been done, so only a task that never got going is repeated.
                if (attempt == 2 || acted || stopRequested) break;
            }
            return Problem(L("Cevap gelmedi, bağlantıyı yeniledim. Tekrar söyler misin?", "There was no answer, so I reconnected. Could you say that again?"));
        }
        finally { if (looks > 0) host.CloseCamera(); }
    }

    private static Outcome Problem(string why) => new(Outcome.Kinds.Problem, why);

    private Outcome Attempt(string task, bool heard, string note)
    {
        (acted, sending, pointedIndex, stopRequested) = (false, false, null, false);
        if (heard && unfinished is { } first && Since.Seconds(first.At) < 20) task = first.Text + " " + task;
        unfinished = null;
        void AddNote(string text) => note += (note.Length == 0 ? "" : "\n") + text;
        if (asked is { } question && Since.Seconds(question.At) < 90)
            AddNote($"This is most likely the answer to your question: {question.Text}\nIf it tells what they mean by something, remember it too.");
        asked = null;
        if (skipped is { } before && Since.Seconds(before.At) < 90)
            AddNote($"Just before, you ignored: \"{before.Text}\". If they now say it was for you, complain that nothing happens, or repeat it, act on those earlier words.");
        skipped = null;
        var start = Stopwatch.GetTimestamp();
        void Report(string line) => Log.Write($"{Since.Seconds(start).ToString("0.00", CultureInfo.InvariantCulture),6}s  {line}");

        // On a Turkish PC "Kamera" is an app too, but "kamerayı aç, bak" is for Otag's own eyes.
        if (!CameraWords.IsMeant(task) && Instant.Match(task, desktop.Apps) is { } instant)
        {
            Report($"instant: {instant.Name}");
            return instant.Run(desktop) is { } wrong ? Problem(wrong) : new(Outcome.Kinds.Answer, L("Tamam", "OK"));
        }

        var snapshot = desktop.Capture();
        (target, Place) = (snapshot.Front?.Pid, snapshot.App);
        Report($"read {snapshot.App}: {snapshot.Controls.Count} controls in {(int)snapshot.Millis} ms");
        var pointing = PointerNote(snapshot);
        if (pointing.Length > 0) Report(pointing.Trim());
        var opening = $"{(heard ? "Heard" : "Task")}: {task}\n{note}\n{pointing}{host.JobsNow}\n";
        if (CameraWords.IsMeant(task))
        {
            looks = 1;
            var look = host.Look("");
            if (look.IsCancelled) { Report("camera cancelled"); return new(Outcome.Kinds.Stopped); }
            if (look.Jpeg is null) return Problem(look.Problem);
            Report($"look 1 at once, {look.Jpeg.Length / 1024} KB");
            Brain.Send(opening + "The camera was opened for this at once. " + LookNote(false) + " If they clearly meant something on the screen instead, reply look.", look.Jpeg);
        }
        else Brain.Send(opening + snapshot.Text);

        int retries = 0, doubts = 0;
        for (var round = 1; round <= 20; round++)
        {
            string? problem = null;
            bool wantsPicture = false, wantsCamera = false, paused = false;
            var hint = "";
            Outcome? final = null;
            var lineSeen = false; // In this reply; its steps may already have been carried out.
            while (true)
            {
                var reply = Brain.Next(TimeSpan.FromSeconds(20));
                if (reply.IsEnd)
                {
                    if (reply.Error is not { } error) { Report($"({Brain.Timing})"); break; }
                    Report($"model error: {error}");
                    if (error == Reply.Silent || !Brain.IsConnection(error)) return Problem(Brain.Explain(error));
                    // Nothing was done since the last message, so asking again repeats no action.
                    if (retries >= 3 || lineSeen || stopRequested)
                    {
                        var why = error.Contains("certificate", StringComparison.OrdinalIgnoreCase) ? L(" (güvenlik sertifikası doğrulanamadı)", " (its security certificate could not be verified)") : "";
                        return Problem(L($"{Brain.ToName} bağlanamadım{why}. İnternetini veya VPN'ini kontrol et.", $"I could not reach {Brain.ToName}{why}. Check your internet or VPN."));
                    }
                    retries++;
                    host.Step(L($"Bağlantı koptu, yeniden deniyorum ({retries})", $"Connection lost, trying again ({retries})"));
                    Thread.Sleep(retries * 1000);
                    Brain.Resend();
                    continue;
                }
                var line = reply.Line!;
                lineSeen = true;
                if (stopRequested)
                {
                    Brain.Interrupt();
                    while (!Brain.Next(TimeSpan.FromSeconds(10)).IsEnd) { }
                    Report("stopped");
                    return new(Outcome.Kinds.Stopped);
                }
                // After a failure or a pause, the rest of the reply was planned for a stale screen.
                if (problem is not null || paused || final is not null) continue;
                if (HasMail) { paused = true; continue; } // So was one made before the user's newest words.
                var (verb, rest) = Split(line);
                // Now and then the model explains itself; that is not a failed command.
                if (!Verbs.Contains(verb)) { Report($"note: {line}"); continue; }
                Report(line);
                // The answer has begun, so nothing more needs to be seen.
                if (looks > 0 && verb != "camera") host.CloseCamera();
                switch (verb)
                {
                    case "more": final = new(Outcome.Kinds.More); break;
                    case "ask": final = new(Outcome.Kinds.Question, rest.Replace("\\n", "\n")); break;
                    case "done": final = new(Outcome.Kinds.Answer, rest.Replace("\\n", "\n")); break;
                    case "ignore": final = new(Outcome.Kinds.Ignored); break;
                    case "look": paused = true; break;
                    case "see": (paused, wantsPicture) = (true, true); break;
                    case "camera": (paused, wantsCamera, hint) = (true, true, rest); break;
                    default:
                        if (Describe(verb, rest, snapshot) is { } words) host.Step(words);
                        acted = true;
                        try { problem = Perform(verb, rest, snapshot); }
                        catch (Exception error) { Log.Error($"command {verb}", error); problem = $"it failed inside Otag: {error.Message}"; }
                        if (problem is not null) Report($"failed: {problem}");
                        break;
                }
            }
            if (stopRequested) { TakeMail(); Report("stopped"); return new(Outcome.Kinds.Stopped); } // The reply is already over.
            var said = TakeMail();
            var doubt = "";
            if (said.Count == 0 && final is { Kind: Outcome.Kinds.Answer } answer && ClaimsSent(answer.Text) && snapshot.Front is { } front)
            {
                var (proof, still) = CheckSent(front);
                Report($"sent? {(proof.Length == 0 ? "yes, seen on the page" : proof)}");
                if (proof.Length > 0)
                {
                    doubts++;
                    // Better an honest no than a yes that is not true.
                    if (doubts > 2 && still) return new(Outcome.Kinds.Answer, L("Gönderemedim, mesaj hâlâ kutuda duruyor.", "I could not send it. The message is still in the box."));
                    if (doubts <= 2) (doubt, final, wantsPicture) = (proof, null, !still);
                }
            }
            if (said.Count == 0 && final is not null)
            {
                var now = Stopwatch.GetTimestamp();
                if (final.Kind == Outcome.Kinds.More) unfinished = (task, now);
                if (final.Kind == Outcome.Kinds.Question) asked = (final.Text, now);
                if (final.Kind == Outcome.Kinds.Ignored) skipped = (task, now);
                return final;
            }
            if (wantsCamera && said.Count == 0)
            {
                looks++;
                var look = host.Look(hint);
                if (look.IsCancelled) { Report("camera cancelled"); return new(Outcome.Kinds.Stopped); }
                if (look.Jpeg is null) return Problem(look.Problem);
                Report($"look {looks}, {look.Jpeg.Length / 1024} KB");
                picture = null; // Its pixels are not places on the screen.
                Brain.Send($"Their words were: {task}\n{LookNote(looks >= MostLooks)}", look.Jpeg);
                continue;
            }

            snapshot = Settle();
            pointedIndex = null; // The numbers are new now.
            (target, Place) = (snapshot.Front?.Pid, snapshot.App);
            var message = problem is null ? "" : $"Your last command failed: {problem}. Later ones were skipped.\n";
            if (doubt.Length > 0) message += $"You said it was sent, but: {doubt}\n";
            if (said.Count > 0)
            {
                Report($"meanwhile: {string.Join(" / ", said)}");
                message += $"While you worked, the user said: {string.Join(" / ", said)}\nThe newest words win: change course, stop, or answer accordingly, and drop what they replace.\n";
            }
            if (round >= 6 && said.Count == 0) message += $"This has taken {round} rounds. Finish in the next one or two, or ask, or write done and say what blocks you.\n";
            if (said.Count > 0) message += PointerNote(snapshot);
            message += "Screen now:\n" + snapshot.Text;
            byte[]? jpeg = null;
            if (wantsPicture && desktop.Picture() is { } shot)
            {
                (jpeg, picture) = (shot.Jpeg, shot);
                if (pointed is { } p && shot.Frame.Contains(p))
                    message = $"The pointer is at pixel {(int)((p.X - shot.Frame.X) * shot.Scale)} {(int)((p.Y - shot.Frame.Y) * shot.Scale)} of the picture.\n{message}";
            }
            else if (wantsPicture) message = "No picture could be taken.\n" + message;
            Brain.Send(message, jpeg);
        }
        Report("gave up after 20 rounds");
        return Problem(L("20 adımda bitiremedim", "I could not finish it in 20 steps"));
    }

    private static string LookNote(bool last) => "This is what the camera sees now. " + (last
        ? "It was the last look. Answer with what you can see, or say what was missing."
        : "If you can answer from it, do so now; the camera closes by itself. If what they mean is not in it yet, or cannot be read, reply only: camera HINT, with at most five words that help them, such as Biraz yaklaştır. The next look comes by itself.");

    internal static (string, string) Split(string line)
    {
        var clean = line.Trim();
        var space = clean.IndexOf(' ');
        return space < 0 ? (clean.ToLowerInvariant(), "") : (clean[..space].ToLowerInvariant(), clean[(space + 1)..].Trim());
    }

    /// <summary>Waits until two reads agree instead of sleeping for a fixed time.</summary>
    private Snapshot Settle()
    {
        var start = Stopwatch.GetTimestamp();
        Thread.Sleep(80);
        var last = desktop.Capture();
        while (Since.Seconds(start) < 1.5)
        {
            Thread.Sleep(80);
            var now = desktop.Capture();
            if (now.Text == last.Text && now.Controls.Count > 0) return now;
            last = now;
        }
        return last;
    }

    // MARK: What the pointer is on

    /// <summary>Kept for the picture, which may only be asked for a round later.</summary>
    private Spot? pointed;
    /// <summary>It is framed only once a command really uses it: most sentences with "bu" or "burada" do not point at anything.</summary>
    private int? pointedIndex;

    /// <summary>Names what the pointer is on, and adds it to the list when it was not there.</summary>
    private string PointerNote(Snapshot snapshot)
    {
        if (Pointer is not { } point || snapshot.Front is not { } front) return "";
        (Pointer, pointed) = (null, point);
        var under = desktop.Under(point, front);
        var all = snapshot.Controls;
        var index = Enumerable.Range(0, all.Count).Where(i => all[i].Frame.Contains(point)).OrderBy(i => all[i].Frame.Area).Cast<int?>().FirstOrDefault();
        // Between two controls, people mean the one next to the pointer.
        if (index is null && under is null)
            index = Enumerable.Range(0, all.Count).Where(i => all[i].Frame.Away(point) < 40).OrderBy(i => all[i].Frame.Away(point)).Cast<int?>().FirstOrDefault();
        if (under is { } u && (index is not { } known || u.Control.Frame.Area < all[known].Frame.Area * 0.8)) { all.Add(u.Control); index = all.Count - 1; }
        if (index is not { } chosen) return "Pointer: on something without a name; use see to look at it\n";
        pointedIndex = chosen;
        Log.Write($"  pointer {(int)point.X},{(int)point.Y}: {all[chosen].Role} \"{all[chosen].Name.Cut(50)}\"");
        return $"Pointer: on [{chosen}]{(under is { Around.Length: > 0 } a ? $", part of \"{a.Around}\"" : "")}\n";
    }

    // MARK: Was it really sent?

    /// <summary>The last text it wrote into a box, and whether something was done since that sends.</summary>
    private string written = "";
    private bool sending;

    public static bool ClaimsSent(string words)
    {
        var said = Turkish.Lower(words);
        string[] claims = ["gönderdim", "gönderildi", "ilettim", "iletildi", "yolladım", "i sent", "ı sent", "sent it", "message sent", "it is sent", "ıt is sent", "sent the"];
        return claims.Any(c => said.Contains(c, StringComparison.Ordinal));
    }

    /// <summary>Watches the commands for writing and sending.</summary>
    private void Watch(string verb, string rest, Snapshot snapshot)
    {
        switch (verb)
        {
            case "type":
                var text = rest.Replace("\\n", " ").Trim();
                if (text.Length > 0) written = text;
                if (rest.EndsWith("\\n", StringComparison.Ordinal)) sending = true;
                break;
            case "set": written = Split(rest).Item2; break;
            case "press":
                if (rest.Contains("return", StringComparison.OrdinalIgnoreCase) || rest.Contains("enter", StringComparison.OrdinalIgnoreCase)) sending = true;
                break;
            case "click":
                if (Number(rest) is not { } i || i >= snapshot.Controls.Count) return;
                var name = Turkish.Lower(snapshot.Controls[i].Label);
                if (!((string[])["send", "gönder", "submit", "post", "ilet"]).Any(w => name.StartsWith(w, StringComparison.Ordinal))) return;
                sending = true;
                // The user may have written it, or an earlier task did.
                var boxes = snapshot.Controls.Where(c => c.Role is "edit" && c.Value.Length > 0).ToList();
                if ((boxes.FirstOrDefault(b => b.IsFocused) ?? boxes.LastOrDefault()) is { } box) written = box.Value.Replace("...", "");
                break;
        }
    }

    /// <summary>Empty when the message is on the page and no longer in its box; otherwise what is wrong.</summary>
    private (string Proof, bool StillInBox) CheckSent(Front front)
    {
        if (!sending) return ("nothing you did in this task sends anything. Look at the screen, send it if it is not sent, and then say what is true.", false);
        if (written.Length == 0) return ("that was not a text Otag can look for. Look at the picture: the message or the image must stand in the chat and no longer in the box. Then say what is true.", false);
        (bool InBox, bool OnPage) last;
        var start = Stopwatch.GetTimestamp();
        do
        {
            last = desktop.Find(written, front);
            if (last is { OnPage: true, InBox: false }) return ("", false);
            Thread.Sleep(250);
        } while (Since.Seconds(start) < 2.5);
        return last.InBox
            ? ($"the text \"{written.Cut(60)}\" is still in the box, so it was NOT sent. Send it another way, such as with the send button or ctrl+enter, then write done.", true)
            : ($"the box is empty, but the text \"{written.Cut(60)}\" is not on the page. Look at the picture and say what is true.", false);
    }
}
