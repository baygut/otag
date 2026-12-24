using System.Text.Json;

namespace Otag;

/// <summary>One thing to pick in the settings: a model, or how much it thinks.</summary>
/// <param name="Efforts">For a model: how much it can think. Empty means that this is not known.</param>
public sealed record Choice(string Id, string Name, Func<string> About, bool IsAdvised = false, IReadOnlyList<string>? Efforts = null);

/// <summary>Whether the assistant's program is there and signed in. Null means: could not be found out.</summary>
public sealed record AssistantState(bool IsInstalled, bool? IsSignedIn, string Detail);

/// <summary>A service the user connected to their account, or set up on this PC.</summary>
public sealed record Service(string Name, bool IsReady);

public sealed record Skill(string Name, string About);

/// <summary>
/// The AI behind Otag, reached through its maker's own program and the user's own sign-in. Everything that knows
/// which one it is stays behind this interface; the rest of the app takes names, models and texts from here.
/// </summary>
public interface IAssistant
{
    string Id { get; }
    /// <summary>As the user knows it.</summary>
    string Name { get; }
    /// <summary>The program that has to be installed, such as "Claude Code".</summary>
    string Program { get; }
    string InstallPage { get; }
    /// <summary>What to type in a terminal to sign in.</summary>
    string SignInCommand { get; }
    /// <summary>Where services are connected to the account.</summary>
    string ServicesPage { get; }
    /// <summary>The first one advised, or else the first, is used until the user chooses. May be empty until the program has told them.</summary>
    IReadOnlyList<Choice> Models { get; }
    /// <summary>The models or the skills turned out to be others. Comes on any thread.</summary>
    event Action? Changed;
    /// <summary>The user's own skills, which jobs can use. Read fresh each time.</summary>
    IReadOnlyList<Skill> Skills { get; }

    // MARK: Texts for the user

    /// <summary>Under the choice in the settings: what it needs, and what it cannot do.</summary>
    string About { get; }
    string Missing { get; }
    string SignedOut { get; }
    string ServicesNote { get; }
    string SkillsNote(int count);
    /// <summary>"to Claude". Turkish endings follow the sound of the name.</summary>
    string ToName { get; }

    Task<AssistantState> CheckAsync(CancellationToken cancel = default);
    Task<IReadOnlyList<Service>> ServicesAsync(CancellationToken cancel = default);
    IBrain CreateBrain(Setup setup);
    /// <summary>Starts the process for one background job. Throws when it cannot start.</summary>
    IWorker StartWorker(Setup setup);
}

/// <summary>What a process starts with. The instructions are asked for at each start, as what Otag knows grows.</summary>
public sealed record Setup(string Model, string Effort, Func<string> Instructions);

/// <summary>
/// The quick mind: a process that stays open, so that only the first request pays for its start. Used from one
/// thread, except <see cref="Stop"/>.
/// </summary>
public interface IBrain : IDisposable
{
    string Model { get; set; }
    string Effort { get; set; }
    /// <summary>Where the time of the last reply went, for the log.</summary>
    string Timing { get; }
    void Start();
    void Stop();
    /// <summary>Starts over after a reply that never came, or with a new model. The conversation so far is lost.</summary>
    void Restart();
    void Send(string text, byte[]? jpeg = null);
    /// <summary>Asks the same thing again after a reply that failed on the way.</summary>
    void Resend();
    void Interrupt();
    /// <summary>Waits for the next line or the end of the reply. The timeout counts from the last sign of life.</summary>
    Reply Next(TimeSpan timeout);
    /// <summary>Whether an error is about reaching the service, which often works a moment later.</summary>
    bool IsConnection(string error) => Replies.IsConnection(error);
    /// <summary>An error in words that say what to do. Others are passed on as they are.</summary>
    string Explain(string error) => error;
    /// <summary>"to Claude", for messages.</summary>
    string ToName { get; }
}

/// <summary>One line of a reply, or its end with what went wrong, if anything.</summary>
public readonly record struct Reply(string? Line, string? Error)
{
    public const string Silent = "no reply";
    public bool IsEnd => Line is null;
    public static Reply Of(string line) => new(line, null);
    public static Reply End(string? error = null) => new(null, error);
}

/// <summary>A process that works on one background job and can reach the user's services.</summary>
public interface IWorker
{
    /// <summary>When it is ready to begin. Before that it still connects to the services.</summary>
    DateTime ReadyAt { get; }
    DateTime Born { get; }
    /// <summary>Comes on any thread. Set before the first <see cref="Say"/>.</summary>
    Action<WorkerNews> OnNews { set; }
    void Say(string text);
    void Decide(Approval approval, bool yes);
    void Stop();
}

public abstract record WorkerNews
{
    /// <summary>What it does now, in the user's words.</summary>
    public sealed record Step(string Words) : WorkerNews;
    public sealed record Asks(Approval Approval) : WorkerNews;
    public sealed record Finished(string Text, bool Failed) : WorkerNews;
    public sealed record Gone : WorkerNews;
}

/// <summary>Something that waits for the user's yes: what would happen, where, and with which details.</summary>
public sealed record Approval(string Request, string Service, string Action, IReadOnlyList<(string Name, string Value)> Details, JsonElement Input);

public static class Assistants
{
    /// <summary>An error of the program in words that say what to do.</summary>
    public static string Explain(this IAssistant assistant, string error) =>
        ((string[])["not logged in", "/login", "unauthorized", "401"]).Any(s => error.Contains(s, StringComparison.OrdinalIgnoreCase)) ? assistant.SignedOut : error;

    /// <summary>How much a model can think, by the names that both makers use.</summary>
    public static (string Name, string About) Effort(string id) => id switch
    {
        "none" => (Texts.L("Yok", "None"), Quick), "minimal" => (Texts.L("En az", "Minimal"), Quick), "low" => (Texts.L("Az", "Low"), Quick),
        "medium" => (Texts.L("Orta", "Medium"), Texts.L("Biraz bekletir, daha az yanılır.", "Takes a little longer, errs less.")),
        "high" => (Texts.L("Çok", "High"), Texts.L("Zor işler için. Belirgin şekilde bekletir.", "For hard work. Noticeably slower.")),
        "xhigh" => (Texts.L("Daha çok", "Extra high"), Long), "max" => (Texts.L("En çok", "Max"), Long),
        _ => (id.Length == 0 ? "" : char.ToUpperInvariant(id[0]) + id[1..], Long),
    };

    private static string Quick => Texts.L("En çabuk cevap.", "The quickest answers.");
    private static string Long => Texts.L("En zor işler için. Çok bekletir ve kullanım hakkını hızlı tüketir.", "For the hardest work. Much slower, and uses up your limits fast.");
}
