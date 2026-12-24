using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Otag.Codex;

/// <summary>
/// A "codex app-server" for one job. It has the MCP servers and skills of the user's Codex and the apps connected in
/// ChatGPT. On the Mac, commands may run without asking inside Codex's sandbox. On Windows that sandbox comes in
/// several strengths, needs a set-up that the user may never have done, and can be missing altogether. So here every
/// command and every change of a file asks, whatever the sandbox is, and so does every tool of a service that does more
/// than read.
/// </summary>
public sealed partial class CodexWorker : IWorker
{
    /// <summary>Codex then asks before each command and each change, unless one of the user's own rules allows it; see <see cref="Place"/>.</summary>
    internal const string AsksForAll = "untrusted";

    public DateTime Born { get; } = DateTime.UtcNow;
    /// <summary>It takes a job at once and begins by itself when its services are there.</summary>
    public DateTime ReadyAt => Born;
    public Action<WorkerNews> OnNews { set { lock (gate) onNews = value; } }

    private readonly Lock gate = new();
    private Action<WorkerNews> onNews = _ => { };
    private readonly Setup setup;
    private readonly ChatGpt owner;
    /// <summary>Everything but <see cref="OnNews"/> happens here.</summary>
    private readonly SerialQueue queue = new("codex job");
    private CodexServer? server;
    private string? thread, failure;
    private readonly List<string> pending = [];
    /// <summary>Servers that are still starting. A job that begins without them would say that they are not there.</summary>
    private readonly HashSet<string> starting = [];
    private bool mayGo;
    /// <summary>What Codex waits for. The card shows one thing at a time, so the next is told after the first is decided.</summary>
    private readonly List<(Approval Approval, JsonElement Id, string Method)> questions = [];
    private readonly Dictionary<string, JsonElement> changes = [];
    private string answer = "";

    internal CodexWorker(Setup setup, ChatGpt owner)
    {
        (this.setup, this.owner) = (setup, owner);
        queue.Post(Boot);
    }

    public void Say(string text) => queue.Post(() => { pending.Add(text); Go(); });

    public void Decide(Approval approval, bool yes) => queue.Post(() =>
    {
        var i = questions.FindIndex(q => q.Approval.Request == approval.Request);
        if (i < 0) return;
        var (_, id, method) = questions[i];
        questions.RemoveAt(i);
        // Only this once. Codex could also remember a yes, but that would be in the user's own settings.
        server?.Answer(id, new() { [method.StartsWith("mcpServer", StringComparison.Ordinal) ? "action" : "decision"] = yes ? "accept" : "decline" });
        if (questions.Count > 0) Tell(new WorkerNews.Asks(questions[0].Approval));
    });

    public void Stop() { OnNews = _ => { }; queue.Post(() => { server?.Dispose(); queue.End(); }); }

    private void Tell(WorkerNews news) { Action<WorkerNews> to; lock (gate) to = onNews; to(news); }

    private void Boot()
    {
        CodexServer mine;
        try { mine = server = owner.Open(queue, "web_search=\"live\"", "sandbox_workspace_write.exclude_slash_tmp=true", "sandbox_workspace_write.exclude_tmpdir_env_var=true", "apps._default.default_tools_approval_mode=\"prompt\""); }
        catch (Exception error) { Log.Error("starting Codex", error); Fail(owner.IsThere ? error.Message : owner.Missing); return; }
        mine.OnEvent = Take;
        mine.OnAsk = Ask;
        mine.OnGone = () => { server = null; Fail(null); };
        mine.Call("account/read", null, account => { if (CodexServer.IsSignedOut(account)) Fail(owner.SignedOut); });
        mine.Call("model/list", null, models => { owner.KeepModels(models); mine.Call("config/read", null, config => Open(mine, config)); });
    }

    private void Open(CodexServer mine, JsonElement config)
    {
        var (model, effort) = owner.Fit(setup.Model, setup.Effort);
        // Each server asks before each tool, also where the user once told Codex never to ask again.
        JsonObject servers = [], apps = [];
        foreach (var own in CodexServer.Servers(config)) servers[own.Name] = CodexServer.DrivesScreen(own.Name) ? new JsonObject { ["enabled"] = false } : Asking(own.Value);
        foreach (var app in (config.Get("config") ?? default).Fields("apps")) if (app.Value.ValueKind == JsonValueKind.Object) apps[app.Name] = Asking(app.Value);
        apps["_default"] = new JsonObject { ["default_tools_approval_mode"] = "prompt" };
        var place = Place(owner.Folder);
        mine.Call("thread/start", new()
        {
            ["model"] = model, ["modelProvider"] = "openai", ["ephemeral"] = true, ["cwd"] = place, ["approvalPolicy"] = AsksForAll, ["approvalsReviewer"] = "user", ["sandbox"] = "workspace-write",
            ["baseInstructions"] = setup.Instructions(),
            // Said to be trusted for this thread. Codex would otherwise write that into the user's settings by itself.
            ["config"] = new JsonObject { ["model_reasoning_effort"] = effort, ["mcp_servers"] = servers, ["apps"] = apps, ["projects"] = new JsonObject { [place] = new JsonObject { ["trust_level"] = "trusted" } } },
        }, reply =>
        {
            if (reply.Get("thread")?.Text("id") is not { } id) { Fail(CodexServer.Problem(reply.Get("error"))); return; }
            thread = id;
            // The servers report right after this. A slow one is not waited for longer than Claude's are.
            queue.After(0.5, () => { mayGo = true; Go(); });
            queue.After(11, () => { starting.Clear(); Go(); });
        });
    }

    private static JsonObject Asking(JsonElement settings)
    {
        var tools = new JsonObject();
        foreach (var tool in settings.Fields("tools")) tools[tool.Name] = new JsonObject { ["approval_mode"] = "prompt" };
        return new() { ["default_tools_approval_mode"] = "prompt", ["tools"] = tools };
    }

    [GeneratedRegex(@"\bprefix_rule\s*\(")] private static partial Regex RuleCall();

    /// <summary>
    /// The folder a job works in. The user's "always allow" rules for commands count in Codex itself, where they see each
    /// step. Here a job begins with words heard by a microphone, so the same commands ask: of two rules, Codex follows the
    /// stricter one, and it reads those in this folder too.
    /// </summary>
    internal static string Place(string folder, string? home = null)
    {
        var place = Path.Combine(folder, "ChatGPT");
        var rules = Path.Combine(place, ".codex", "rules");
        home ??= Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        var text = "def asks(pattern, decision = \"allow\", **rule):\n    prefix_rule(pattern = pattern, decision = \"prompt\" if decision == \"allow\" else decision, **rule)\n\n";
        var own = Path.Combine(home, "rules");
        if (Directory.Exists(own))
            foreach (var file in Directory.EnumerateFiles(own, "*.rules").Order(StringComparer.Ordinal)) text += RuleCall().Replace(File.ReadAllText(file), "asks(") + "\n";
        Directory.CreateDirectory(rules);
        File.WriteAllText(Path.Combine(rules, "otag.rules"), text, LineProcess.Utf8);
        return place;
    }

    private void Go()
    {
        if (failure is not null && pending.Count > 0) { pending.Clear(); Tell(new WorkerNews.Finished(owner.Explain(failure), true)); return; }
        if (thread is null || !mayGo || starting.Count > 0) return;
        foreach (var text in pending)
            server?.Call("turn/start", new() { ["threadId"] = thread, ["input"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }) }, reply =>
            {
                if (reply.Get("error") is { } error) Tell(new WorkerNews.Finished(owner.Explain(CodexServer.Problem(error)), true));
            });
        pending.Clear();
    }

    /// <summary>Without words the process has just ended, and a running job is over.</summary>
    private void Fail(string? error)
    {
        var wasWaiting = pending.Count > 0;
        failure = error ?? failure ?? "codex exited";
        Go();
        if (!wasWaiting) Tell(error is null ? new WorkerNews.Gone() : new WorkerNews.Finished(owner.Explain(error), true));
    }

    private void Take(string method, JsonElement details)
    {
        var item = details.Get("item") ?? default;
        var id = item.Text("id") ?? "";
        void Step(string tool) => Tell(new WorkerNews.Step(ToolNames.Describe(tool)));
        switch (method)
        {
            case "mcpServer/startupStatus/updated":
                if (details.Text("name") is not { } name) return;
                if (details.Text("status") == "starting") starting.Add(name); else { starting.Remove(name); Go(); }
                break;
            case "item/started":
                switch (item.Text("type"))
                {
                    case "commandExecution": Step("Bash"); break;
                    case "webSearch": Step("WebSearch"); break;
                    case "fileChange": if (item.Get("changes") is { } all) changes[id] = all; Step("Edit"); break;
                    case "mcpToolCall": Step(NameOf(item.Get("appContext")?.Text("appName") ?? item.Text("server"), item.Text("tool"))); break;
                }
                break;
            case "item/completed":
                if (item.Text("type") == "agentMessage") answer = item.Text("text") ?? answer;
                changes.Remove(id);
                break;
            case "turn/completed":
                var turn = details.Get("turn") ?? default;
                var failed = turn.Text("status") == "failed";
                Tell(new WorkerNews.Finished(failed ? owner.Explain(CodexServer.Problem(turn.Get("error"))) : answer.Trim(), failed));
                answer = "";
                break;
        }
    }

    /// <summary>As Claude names tools, which the approval card and the rule for what only reads go by. The tools of an app come with its name: "gmail.send_email".</summary>
    private static string NameOf(string? service, string? tool) => $"mcp__{service ?? "MCP"}__{(tool ?? "").Split('.')[^1]}";

    private void Ask(JsonElement id, string method, JsonElement details)
    {
        string tool;
        var isRisky = true;
        JsonObject input = [];
        switch (method)
        {
            case "item/commandExecution/requestApproval":
                (tool, input["command"]) = ("Bash", details.Text("command") ?? "");
                // A command that wants to reach a certain address says so apart from its text.
                if (details.Get("networkApprovalContext") is { } network) input["internet"] = network.Text("host") ?? network.GetRawText();
                break;
            case "item/fileChange/requestApproval":
                var files = changes.TryGetValue(details.Text("itemId") ?? "", out var all) && all.ValueKind == JsonValueKind.Array ? all.EnumerateArray().Select(c => c.Text("path")).OfType<string>() : [];
                (tool, input["files"]) = ("Edit", string.Join('\n', files));
                break;
            case "mcpServer/elicitation/request":
                var about = details.Get("_meta") ?? default;
                // A server may also ask for a form to be filled in. There is no card for that.
                if (about.Text("codex_approval_kind") != "mcp_tool_call") { server?.Answer(id, new() { ["action"] = "decline" }); return; }
                tool = NameOf(about.Text("connector_name") ?? details.Text("serverName"), about.Text("tool_name"));
                isRisky = about.Get("tool_annotations") is { } notes && notes.Is("destructiveHint");
                if (about.Get("tool_params") is { ValueKind: JsonValueKind.Object } given) input = JsonObject.Create(given)!;
                break;
            default:
                // Nothing else can be answered here, and Codex must not wait for it.
                server?.Answer(id, new() { ["decision"] = "denied", ["permissions"] = new JsonObject(), ["answers"] = new JsonObject(), ["contentItems"] = new JsonArray(), ["success"] = false });
                return;
        }
        if (method.StartsWith("item/", StringComparison.Ordinal) && details.Text("reason") is { Length: > 0 } reason) input["reason"] = reason;
        var approval = ToolNames.Approval(id.GetRawText(), tool, JsonSerializer.SerializeToElement(input));
        // What plainly only reads goes through at once, unless the tool itself warns.
        if (!isRisky && ToolNames.OnlyReads(tool)) { server?.Answer(id, new() { ["action"] = "accept" }); return; }
        questions.Add((approval, id, method));
        if (questions.Count == 1) Tell(new WorkerNews.Asks(approval));
    }
}
