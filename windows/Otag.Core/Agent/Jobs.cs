using System.Globalization;
using static Otag.Texts;

namespace Otag;

/// <summary>One job that runs in the background with the user's connected services, while they keep working.</summary>
public sealed class Job(int id, string title, string instructions, bool isLookup, DateTime started)
{
    public enum States { Starting, Working, Approval, Question, Done, Failed, Stopped }

    public int Id { get; } = id;
    public string Title { get; } = title;
    public string Instructions { get; } = instructions;
    /// <summary>A question that is looked up. Its answer is said, and it is not listed as a job.</summary>
    public bool IsLookup { get; } = isLookup;
    public DateTime Started { get; } = started;
    /// <summary>What the user said, to put the answer next to it.</summary>
    public string Words { get; set; } = "";
    /// <summary>Everything it did, in order.</summary>
    public List<string> Trail { get; } = [];
    public States State { get; internal set; }
    /// <summary>What it is doing now, in a few words.</summary>
    public string Step { get; internal set; } = L("Hazırlanıyor", "Getting ready");
    public string Text { get; internal set; } = "";
    public Approval? Approval { get; internal set; }
    public DateTime? Ended { get; internal set; }
    internal IWorker? Worker { get; set; }

    public bool IsOpen => State is States.Starting or States.Working or States.Approval or States.Question;

    public string Status => State switch
    {
        States.Approval => L("Onayını bekliyor", "Needs your approval"),
        States.Question => L("Cevabını bekliyor", "Waiting for your answer"),
        States.Done => L("Bitti", "Done"),
        States.Failed => L("Olmadı", "Failed"),
        States.Stopped => L("Durduruldu", "Stopped"),
        _ => Step,
    };
}

/// <summary>All jobs. Used on the main thread only.</summary>
public sealed class Jobs(IMain main, Func<IWorker> start)
{
    public List<Job> All { get; } = [];
    /// <summary>What the user handed over, without the questions.</summary>
    public IEnumerable<Job> Listed => All.Where(j => !j.IsLookup);
    public event Action? Changed;
    /// <summary>A job finished, asks, or needs a decision.</summary>
    public Action<Job> OnNews { get; set; } = _ => { };
    /// <summary>A job came to its end, to be remembered.</summary>
    public Action<Job> OnEnd { get; set; } = _ => { };

    private IWorker? spare;
    private IDisposable? renewal;
    private int nextId = 1;
    private const double Stale = 600;

    /// <summary>
    /// Connecting takes several seconds, so one worker is always kept ready. It reads the connectors and their
    /// sign-ins when it starts; renewing it makes a newly connected service show up here within minutes.
    /// </summary>
    public void Prepare()
    {
        if (spare is not null && (DateTime.UtcNow - spare.Born).TotalSeconds > Stale) { spare.Stop(); spare = null; }
        spare ??= Start();
        renewal?.Dispose();
        renewal = main.After(Stale + 10, Prepare);
    }

    private IWorker? Start()
    {
        try { return start(); } catch (Exception error) { Log.Error("starting a worker", error); return null; }
    }

    /// <summary>The next job starts with the settings of now; running ones go on as they are.</summary>
    public void Renew() { spare?.Stop(); spare = null; Prepare(); }

    public void ShutDown()
    {
        renewal?.Dispose();
        spare?.Stop();
        spare = null;
        foreach (var job in All) job.Worker?.Stop();
    }

    public Job Begin(string title, string instructions, bool lookup = false)
    {
        var job = new Job(nextId++, title, instructions, lookup, main.Now);
        All.Insert(0, job);
        if (All.Count > 40 && All.FindLastIndex(j => !j.IsOpen) is var old and > 0) { All[old].Worker?.Stop(); All.RemoveAt(old); }
        var worker = spare ?? Start();
        spare = null;
        if (worker is null) { Finish(job, Job.States.Failed, L("Arka plan görevi başlatılamadı.", "The background job could not be started.")); return job; }
        job.Worker = worker;
        worker.OnNews = news => main.Post(() => Guard.Run("a background job", () => Take(news, job)));
        var wait = Math.Max(0, (worker.ReadyAt - DateTime.UtcNow).TotalSeconds);
        if (wait > 0) job.Step = L("Servislere bağlanıyor", "Connecting to services");
        main.After(wait, () =>
        {
            if (!job.IsOpen) return;
            (job.State, job.Step) = (Job.States.Working, L("Başladı", "Started"));
            var date = main.Now.ToString("dddd, d MMMM yyyy HH:mm", CultureInfo.InvariantCulture);
            worker.Say($"It is {date}, time zone {TimeZoneInfo.Local.Id}.\n\nJob: {instructions}" + (lookup
                ? "\n\nThis is a quick question, not a piece of work. Only look, change nothing. Answer in one to three short sentences, or a few short lines, in plain text: it is shown in a small bubble." : ""));
            Prepare();
            Changed?.Invoke();
        });
        Log.Write($"job {job.Id} started{(lookup ? " (lookup)" : "")}: {title}");
        Changed?.Invoke();
        return job;
    }

    public void Answer(Job job, string text)
    {
        if (job.Worker is null) return;
        (job.State, job.Step, job.Ended) = (Job.States.Working, L("Devam ediyor", "Going on"), null);
        job.Worker.Say(text);
        Changed?.Invoke();
    }

    public void Stop(Job job)
    {
        job.Approval = null;
        Finish(job, Job.States.Stopped, job.Text);
        job.Worker?.Stop();
        job.Worker = null;
    }

    public void Remove(Job job) { job.Worker?.Stop(); job.Worker = null; All.Remove(job); Changed?.Invoke(); }

    public void Decide(Job job, bool yes)
    {
        if (job.Approval is not { } approval) return;
        job.Worker?.Decide(approval, yes);
        (job.Approval, job.State) = (null, Job.States.Working);
        job.Step = yes ? L("Onayladın, yapıyor", "Approved, doing it") : L("Reddettin, devam ediyor", "Declined, going on");
        Log.Write($"job {job.Id}: {(yes ? "approved" : "declined")} {approval.Service} {approval.Action}");
        Changed?.Invoke();
    }

    /// <summary>For the voice model, so that it can answer "mail işi ne oldu?".</summary>
    public string Summary => string.Join('\n', All.Take(6).Select(j =>
        $"Job {j.Id} \"{j.Title}\": {j.State.ToString().ToLowerInvariant()}{(j.IsOpen ? $", {j.Step}" : "")}{(j.Text.Length == 0 ? "" : $". Said: {j.Text.Cut(500)}")}"));

    private void Finish(Job job, Job.States state, string text)
    {
        (job.State, job.Text, job.Ended) = (state, text, main.Now);
        Log.Write($"job {job.Id} {state} after {(int)(main.Now - job.Started).TotalSeconds} s: {text.Cut(300)}");
        Changed?.Invoke();
        if (state != Job.States.Stopped) OnNews(job);
        if (state is Job.States.Done or Job.States.Failed) OnEnd(job);
    }

    private void Take(WorkerNews news, Job job)
    {
        switch (news)
        {
            case WorkerNews.Step(var words):
                if (!job.IsOpen) return;
                job.Step = words;
                if (job.Trail.LastOrDefault() != words) job.Trail.Add(words);
                Changed?.Invoke();
                break;
            case WorkerNews.Asks(var approval):
                if (!job.IsOpen) { job.Worker?.Decide(approval, false); return; }
                (job.Approval, job.State, job.Step) = (approval, Job.States.Approval, L("Onayını bekliyor", "Needs your approval"));
                Log.Write($"job {job.Id} needs approval: {approval.Service} {approval.Action}");
                Changed?.Invoke();
                OnNews(job);
                break;
            case WorkerNews.Finished(var text, var failed):
                if (!job.IsOpen) return;
                job.Approval = null;
                if (failed) { Finish(job, Job.States.Failed, text); return; }
                var mark = text.LastIndexOf("QUESTION:", StringComparison.Ordinal);
                if (mark < 0) Finish(job, Job.States.Done, text);
                else Finish(job, Job.States.Question, text[..mark] + text[(mark + 9)..].Trim());
                break;
            case WorkerNews.Gone:
                job.Approval = null;
                if (job.IsOpen) Finish(job, Job.States.Failed, L("Bağlantı koptu.", "The connection was lost."));
                break;
        }
    }
}
