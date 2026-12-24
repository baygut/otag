using System.Text.Json;
using static Otag.Texts;

namespace Otag.Claude;

/// <summary>Claude, through Claude Code and the user's own sign-in there.</summary>
public sealed class ClaudeCode(string folder) : IAssistant
{
    public string Id => "claude";
    public string Name => "Claude";
    public string Program => "Claude Code";
    public string InstallPage => "https://code.claude.com/docs/en/setup";
    public string SignInCommand => "claude auth login";
    public string ServicesPage => "https://claude.ai/settings/connectors";

    public IReadOnlyList<Choice> Models { get; } =
    [
        new("haiku", "Haiku", () => L("En hızlısı. Kısa komutlar için iyi, çok adımlı işlerde daha çok yanılır.", "The fastest. Good for short commands, errs more on work with many steps.")),
        new("sonnet", "Sonnet", () => L("Hız ve doğruluk dengeli. Önerilen.", "Balances speed and accuracy. Recommended."), true),
        new("opus", "Opus", () => L("Daha dikkatli. Claude kullanım hakkını Sonnet'ten hızlı tüketir.", "More careful. Uses up your Claude limits faster than Sonnet.")),
        new("fable", "Fable", () => L("En yeteneklisi, ama en geç başlayan ve kullanım hakkını en hızlı tüketen.", "The most capable, but the slowest to start and the fastest to use up your limits.")),
    ];

    public IReadOnlyList<Choice> Efforts { get; } =
    [
        new("low", "Low", () => L("En çabuk cevap.", "The quickest answers."), true),
        new("medium", "Medium", () => L("Biraz bekletir, daha az yanılır.", "Takes a little longer, errs less.")),
        new("high", "High", () => L("Zor işler için. Belirgin şekilde bekletir.", "For hard work. Noticeably slower.")),
    ];

    private readonly ClaudeSkills skills = new(folder);
    public IReadOnlyList<Skill> Skills => skills.All();

    /// <summary>The user's own Claude Code settings may turn on the advisor, which adds 10 s or more to a reply.</summary>
    internal static readonly (string, string)[] Environment = [("CLAUDE_CODE_DISABLE_ADVISOR_TOOL", "1")];

    public async Task<AssistantState> CheckAsync(CancellationToken cancel = default)
    {
        if (ClaudeFinder.Find() is not { } file) return new(false, null, L("Claude Code bu bilgisayarda bulunamadı.", "Claude Code was not found on this PC."));
        Log.Write($"Claude Code is at {file}");
        var text = await LineProcess.Output(file, ["auth", "status"], TimeSpan.FromSeconds(20), cancel);
        // Only the yes or no is read; the rest of the answer is about the account.
        bool? signedIn = null;
        try
        {
            using var answer = JsonDocument.Parse(text ?? "");
            if (answer.RootElement.TryGetProperty("loggedIn", out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False) signedIn = value.GetBoolean();
        }
        catch (JsonException) { Log.Write("Claude Code did not say whether it is signed in"); }
        return new(true, signedIn, signedIn == false ? L("Claude Code kurulu ama giriş yapılmamış.", "Claude Code is installed but not signed in.") : "");
    }

    public async Task<IReadOnlyList<Service>> ServicesAsync(CancellationToken cancel = default)
    {
        if (ClaudeFinder.Find() is not { } file) return [];
        return ReadServices(await LineProcess.Output(file, ["mcp", "list"], TimeSpan.FromSeconds(60), cancel) ?? "");
    }

    /// <summary>"claude.ai Gmail: https://... - ✔ Connected". Only the name and the state are kept.</summary>
    internal static IReadOnlyList<Service> ReadServices(string text)
    {
        var found = new List<Service>();
        foreach (var line in text.Split('\n'))
        {
            int colon = line.IndexOf(": ", StringComparison.Ordinal), dash = line.LastIndexOf(" - ", StringComparison.Ordinal);
            if (colon < 0 || dash < colon || line.StartsWith("plugin:", StringComparison.Ordinal)) continue;
            found.Add(new(line[..colon].Replace("claude.ai ", ""), line[dash..].Contains("Connected", StringComparison.Ordinal)));
        }
        return [.. found.OrderBy(s => s.IsReady ? 0 : 1).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public IBrain CreateBrain(Setup setup) => new ClaudeBrain(setup, folder);
    public IWorker StartWorker(Setup setup) => new ClaudeWorker(setup, folder, skills);
}

/// <summary>Finds the program. An app started from the Start menu may not know a PATH that was changed a minute ago.</summary>
public static class ClaudeFinder
{
    public static string? Find() => Places().FirstOrDefault(File.Exists);

    public static string FindOrThrow() => Find() ?? throw new FileNotFoundException(L("Claude Code bulunamadı.", "Claude Code was not found."));

    private static IEnumerable<string> Places()
    {
        // For tests, and for an unusual place.
        if (System.Environment.GetEnvironmentVariable("OTAG_CLAUDE") is { Length: > 0 } own) yield return own;
        var name = OperatingSystem.IsWindows() ? "claude.exe" : "claude";
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(home, ".local", "bin", name);
        foreach (var folder in (System.Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            yield return Path.Combine(folder.Trim('"'), name);
        if (!OperatingSystem.IsWindows()) yield break;
        yield return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", name);
        // npm puts a script on the PATH, which cannot be started without a shell; the program itself lies deeper.
        var npm = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@anthropic-ai");
        if (Directory.Exists(npm))
            foreach (var file in Directory.EnumerateFiles(npm, name, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6 })) yield return file;
    }
}

/// <summary>
/// Texts for a process, handed over as files: instructions with everything Otag knows can be longer than a
/// command line on Windows may be. Each is deleted as soon as the process has read it.
/// </summary>
internal sealed class Papers(string folder)
{
    private readonly List<string> files = [];
    private readonly string place = Path.Combine(folder, "Run");

    public string Add(string text, string ending)
    {
        Directory.CreateDirectory(place);
        var file = Path.Combine(place, $"{Guid.NewGuid():N}.{ending}");
        File.WriteAllText(file, text, LineProcess.Utf8);
        lock (files) files.Add(file);
        return file;
    }

    public void Clear()
    {
        lock (files)
        {
            foreach (var file in files) try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            files.Clear();
        }
    }
}
