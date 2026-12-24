using System.Text.Json;
using System.Text.Json.Nodes;
using static Otag.Texts;

namespace Otag.Codex;

/// <summary>ChatGPT, through the official Codex CLI and the user's own sign-in there.</summary>
public sealed class ChatGpt : IAssistant
{
    public string Id => "chatgpt";
    public string Name => "ChatGPT";
    public string ToName => L("ChatGPT'ye", "ChatGPT");
    public string Program => "Codex";
    public string InstallPage => "https://learn.chatgpt.com/docs/codex/cli";
    public string SignInCommand => "codex login";
    public string ServicesPage => "https://chatgpt.com";

    public string About => L(
        "Codex girişinle çalışır, kullanım hakkı ChatGPT planından düşer. Claude'daki bağlantıların burada yoktur; görevler Codex'teki MCP sunucularını ve skill'leri, bir de ChatGPT'ye bağladığın uygulamaları kullanır. Daha çok onay ister: Windows'ta her komut ve her dosya değişikliği için sorar. İnternet gereken bir komutta sormak yerine vazgeçebilir.",
        "Runs on your Codex sign-in and counts toward your ChatGPT plan. Your Claude connectors are not there: jobs use the MCP servers and skills of Codex and the apps connected in ChatGPT. It asks more often: on Windows before every command and every change of a file. When a command needs the internet, a job may give up instead of asking.");
    public string Missing => L("Codex bulunamadı. ChatGPT aboneliğin onunla çalışır: learn.chatgpt.com/docs/codex/cli adresinden kur ve giriş yap, ya da Ayarlar'da Claude'u seç.", "Codex was not found. Your ChatGPT subscription works through it: install it from learn.chatgpt.com/docs/codex/cli and sign in, or choose Claude in Settings.");
    public string SignedOut => L("ChatGPT'ye giriş yapılmamış. PowerShell'de codex login yaz ve ChatGPT hesabınla giriş yap.", "You are not signed in to ChatGPT. Run codex login in PowerShell and sign in with your ChatGPT account.");
    public string ServicesNote => L("Codex'te kurduğun MCP sunucuları ve ChatGPT hesabına bağladığın uygulamalar. Claude'daki bağlantılar ve Codex eklentileri burada çalışmaz.", "The MCP servers set up in Codex and the apps connected to your ChatGPT account. Claude connectors and Codex plugins do not work here.");
    public string SkillsNote(int count) => L($"Codex'in gördüğü {count} skill. Birini adıyla söylemen yeterli.", $"{Some(count, "skill")} that Codex can see. Just say one by name.");

    public event Action? Changed;

    private readonly string folder;
    private readonly OpenCodex open;
    private readonly Func<string?> find;
    private readonly string kept;
    private volatile IReadOnlyList<Choice> models;
    private volatile IReadOnlyList<Skill> skills = [];

    public ChatGpt(string folder) : this(folder, CodexFinder.Find, null) { }

    internal ChatGpt(string folder, Func<string?> find, OpenCodex? open)
    {
        (this.folder, this.find, kept) = (folder, find, Path.Combine(folder, "chatgpt-models.json"));
        this.open = open ?? ((arguments, onLine, onEnd) => new Lines(new LineProcess("codex", find() ?? throw new FileNotFoundException(Missing), arguments, onLine, onEnd)));
        models = Guard.Get<IReadOnlyList<Choice>>("reading the last list of models", [], () => File.Exists(kept) ? ReadModels(JsonDocument.Parse(File.ReadAllText(kept)).RootElement) : []);
    }

    private sealed class Lines(LineProcess process) : ILines { public void Write(string line) => process.Write(line); public void Dispose() => process.Dispose(); }

    /// <summary>The models of the user's plan, as Codex lists them. The last list is kept, so that there is something to show before it has answered.</summary>
    public IReadOnlyList<Choice> Models => models;
    public IReadOnlyList<Skill> Skills => skills;
    internal bool IsThere => find() is not null;
    internal string Folder => folder;

    internal CodexServer Open(SerialQueue queue, params IEnumerable<string> settings) => IsThere ? new CodexServer(open, queue, settings) : throw new FileNotFoundException(Missing);

    internal void KeepModels(JsonElement answer)
    {
        var all = ReadModels(answer);
        if (all.Count == 0 || all.Select(m => (m.Id, m.Name)).SequenceEqual(models.Select(m => (m.Id, m.Name)))) return;
        models = all;
        Guard.Run("keeping the list of models", () => SafeFile.Write(kept, answer.GetRawText()));
        Changed?.Invoke();
    }

    /// <summary>Codex's own default first.</summary>
    private static List<Choice> ReadModels(JsonElement answer) =>
    [
        .. answer.All("data").Where(m => !m.Is("hidden") && m.Text("model") is not null).OrderBy(m => m.Is("isDefault") ? 0 : 1).Select(m =>
        {
            // Codex describes its models in English only.
            var about = m.Text("description") ?? "";
            return new Choice(m.Text("model")!, m.Text("displayName") ?? m.Text("model")!, () => about, m.Is("isDefault"), [.. m.All("supportedReasoningEfforts").Select(e => e.Text("reasoningEffort")).OfType<string>()]);
        }),
    ];

    /// <summary>The answer to "skills/list", without the ones that Codex brings itself, which are about Codex.</summary>
    internal void KeepSkills(JsonElement answer)
    {
        List<Skill> found = [.. answer.All("data").SelectMany(d => d.All("skills")).Where(s => s.Text("name") is not null && s.Get("enabled") is not { ValueKind: JsonValueKind.False } && s.Text("scope") != "system")
            .Select(s => new Skill(s.Text("name")!, (s.Text("description") ?? "").Trim(' ', '"', '\'', '>', '|').Cut(110))).DistinctBy(s => s.Name)];
        if (found.SequenceEqual(skills)) return;
        skills = found;
        Changed?.Invoke();
    }

    public async Task<AssistantState> CheckAsync(CancellationToken cancel = default)
    {
        if (!IsThere) return new(false, null, Missing);
        Log.Write($"Codex is at {find()}");
        var answer = await Ask("account/read", null, 20, cancel);
        // Only whether somebody is signed in is read, not who.
        bool? signedIn = answer is not { } a || a.Get("error") is not null ? null : !CodexServer.IsSignedOut(a);
        return new(true, signedIn, signedIn == false ? SignedOut : "");
    }

    /// <summary>Asks one thing of a Codex that is opened only for it.</summary>
    private async Task<JsonElement?> Ask(string method, JsonObject? parameters, double seconds, CancellationToken cancel)
    {
        var queue = new SerialQueue("codex question");
        var done = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        CodexServer? server = null;
        queue.Post(() =>
        {
            try { server = Open(queue); server.OnGone = () => done.TrySetResult(null); server.Call(method, parameters, a => done.TrySetResult(a)); }
            catch (Exception error) { Log.Error("asking Codex", error); done.TrySetResult(null); }
        });
        try { return await done.Task.WaitAsync(TimeSpan.FromSeconds(seconds), cancel); }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException) { return null; }
        finally { queue.Post(() => { server?.Dispose(); queue.End(); }); }
    }

    /// <summary>The user's own MCP servers, and the apps connected in ChatGPT.</summary>
    public async Task<IReadOnlyList<Service>> ServicesAsync(CancellationToken cancel = default)
    {
        if (!IsThere) return [];
        var queue = new SerialQueue("codex services");
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var found = new System.Collections.Concurrent.ConcurrentQueue<Service>();
        CodexServer? server = null;
        queue.Post(() =>
        {
            try { server = Open(queue); } catch (Exception error) { Log.Error("asking Codex for services", error); done.TrySetResult(); return; }
            server.OnGone = () => done.TrySetResult();
            server.Call("skills/list", null, KeepSkills);
            server.Call("app/installed", new() { ["forceRefresh"] = true }, apps =>
            {
                // Codex brings a few of its own, which are no services.
                foreach (var app in apps.All("apps"))
                    if (app.Text("id") is { } id && !id.StartsWith("connector_openai_", StringComparison.Ordinal) && app.Text("runtimeName") is { } name) found.Enqueue(new(name, app.Is("callable")));
                server.Call("config/read", null, config =>
                {
                    var names = new Queue<string>(CodexServer.Servers(config).Where(s => !CodexServer.DrivesScreen(s.Name) && s.Value.Get("enabled") is not { ValueKind: JsonValueKind.False }).Select(s => s.Name));
                    // Asked one by one, so that the others are not started for this.
                    void Next()
                    {
                        if (!names.TryDequeue(out var name)) { done.TrySetResult(); return; }
                        server.Call("mcpServerStatus/list", new() { ["serverName"] = name, ["detail"] = "toolsAndAuthOnly" }, answer =>
                        {
                            var state = answer.All("data").Cast<JsonElement?>().FirstOrDefault(s => s!.Value.Text("name") == name);
                            found.Enqueue(new(name, state is { } it && it.Text("authStatus") != "notLoggedIn" && it.Text("toolsError") is null));
                            Next();
                        });
                    }
                    Next();
                });
            });
        });
        try { await done.Task.WaitAsync(TimeSpan.FromSeconds(40), cancel); } catch (Exception error) when (error is TimeoutException or OperationCanceledException) { }
        queue.Post(() => { server?.Dispose(); queue.End(); });
        return [.. found.OrderBy(s => s.IsReady ? 0 : 1).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public IBrain CreateBrain(Setup setup) => new CodexBrain(setup, this);
    public IWorker StartWorker(Setup setup) => IsThere ? new CodexWorker(setup, this) : throw new FileNotFoundException(Missing);

    /// <summary>The choice as this plan can run it. A model that is gone, or a level that it does not have, would only give an error.</summary>
    internal (string Model, string Effort) Fit(string model, string effort)
    {
        if ((models.FirstOrDefault(m => m.Id == model) ?? models.FirstOrDefault()) is not { } found) return (model, effort);
        return (found.Id, found.Efforts is { Count: > 0 } levels && !levels.Contains(effort) ? levels[0] : effort);
    }
}
