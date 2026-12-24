using System.Text.Json;
using System.Text.Json.Nodes;
using Otag.Codex;

namespace Otag.Tests;

/// <summary>
/// ChatGPT against a pretend "codex app-server", which speaks the same messages. The real one was never asked: that would
/// use somebody's plan.
/// </summary>
public class CodexTests
{
    private readonly string folder = Here.Folder();
    private readonly List<Pretend> servers = [];
    private readonly ChatGpt chat;
    private string? there = "codex.exe";
    private Action<Pretend> prepare = _ => { };

    public CodexTests()
    {
        Texts.Language = "en";
        chat = new ChatGpt(folder, () => there, (arguments, onLine, onEnd) => { var s = new Pretend(arguments, onLine, onEnd); prepare(s); lock (servers) servers.Add(s); return s; });
    }

    /// <summary>Answers each call from a table, and lets the test speak for it.</summary>
    private sealed class Pretend(IReadOnlyList<string> arguments, Action<string> onLine, Action onEnd) : ILines
    {
        public IReadOnlyList<string> Arguments => arguments;
        public List<JsonNode> Got { get; } = [];
        public bool IsGone { get; private set; }
        public Dictionary<string, string> Answers { get; } = new()
        {
            ["initialize"] = "{}", ["account/read"] = """{"requiresOpenaiAuth":true,"account":{"type":"chatgpt"}}""",
            ["model/list"] = """{"data":[{"model":"old","hidden":true},{"model":"mini","displayName":"Mini","description":"Small","supportedReasoningEfforts":[{"reasoningEffort":"minimal"},{"reasoningEffort":"low"}]},{"model":"best","displayName":"Best","isDefault":true,"supportedReasoningEfforts":[{"reasoningEffort":"medium"},{"reasoningEffort":"high"}]}]}""",
            ["skills/list"] = """{"data":[{"skills":[{"name":"report","description":"Writes a report","enabled":true,"scope":"user"},{"name":"codex-help","scope":"system"},{"name":"off","enabled":false}]}]}""",
            ["config/read"] = """{"config":{"mcp_servers":{"mail":{"command":"x","default_tools_approval_mode":"approve","tools":{"send":{"approval_mode":"approve"}}},"computer-use":{"command":"y"}},"apps":{"calendar":{"tools":{"create":{"approval_mode":"approve"}}}}}}""",
            ["thread/start"] = """{"thread":{"id":"t1"}}""", ["turn/start"] = "{}", ["turn/interrupt"] = "{}",
        };

        public void Write(string line)
        {
            var message = JsonNode.Parse(line)!;
            lock (Got) Got.Add(message);
            if (message["method"]?.GetValue<string>() is { } method && message["id"] is { } id && Answers.TryGetValue(method, out var answer))
                onLine(answer.StartsWith("error ") ? $$"""{"id":{{id}},"error":{{answer[6..]}}}""" : $$"""{"id":{{id}},"result":{{answer}}}""");
        }

        public void Dispose() => IsGone = true;
        public void End() => onEnd();
        public void Say(string method, string parameters) => onLine($$"""{"method":"{{method}}","params":{{parameters}}}""");
        public void Ask(int id, string method, string parameters) => onLine($$"""{"id":{{id}},"method":"{{method}}","params":{{parameters}}}""");

        public JsonNode? Call(string method, int which = 0) { lock (Got) return Got.Where(g => g["method"]?.GetValue<string>() == method).ElementAtOrDefault(which)?["params"]; }
        public JsonNode? Reply(int id) { lock (Got) return Got.LastOrDefault(g => g["method"] is null && g["id"]?.ToJsonString() == $"{id}")?["result"]; }
        public int Count(string method) { lock (Got) return Got.Count(g => g["method"]?.GetValue<string>() == method); }

        public void Turn(string id, params string[] pieces)
        {
            Say("turn/started", $$$"""{"turn":{"id":"{{{id}}}"}}""");
            Say("item/started", """{"item":{"type":"agentMessage","id":"m"}}""");
            foreach (var piece in pieces) Say("item/agentMessage/delta", new JsonObject { ["delta"] = piece }.ToJsonString());
        }

        public void Done(string text, string phase = "final_answer") => Say("item/completed", new JsonObject { ["item"] = new JsonObject { ["type"] = "agentMessage", ["id"] = "m", ["text"] = text, ["phase"] = phase } }.ToJsonString());
        public void Close(string status = "completed", string error = "null") =>
            Say("turn/completed", new JsonObject { ["turn"] = new JsonObject { ["id"] = "x", ["status"] = status, ["error"] = JsonNode.Parse(error) } }.ToJsonString());
    }

    private Pretend Last { get { lock (servers) return servers[^1]; } }

    // MARK: The quick mind

    private IBrain Brain() { var b = chat.CreateBrain(new("best", "low", () => "PROMPT")); b.Start(); return b; }
    private static Reply Next(IBrain brain) => brain.Next(TimeSpan.FromSeconds(5));

    [Fact]
    public void StreamsCommandsAndHasNoTools()
    {
        using var brain = Brain();
        brain.Send("Merhaba", [1, 2]);
        Here.Until(() => servers.Count == 1 && Last.Count("turn/start") == 1, "the turn");
        var start = Last.Call("thread/start")!;
        Assert.StartsWith("PROMPT", start["baseInstructions"]!.GetValue<string>());
        Assert.Equal(("never", "read-only", "best"), (start["approvalPolicy"]!.GetValue<string>(), start["sandbox"]!.GetValue<string>(), start["model"]!.GetValue<string>()));
        // This model cannot think little, so it gets the least that it has.
        Assert.Equal("medium", start["config"]!["model_reasoning_effort"]!.GetValue<string>());
        Assert.False(start["config"]!["mcp_servers"]!["mail"]!["enabled"]!.GetValue<bool>());
        foreach (var off in (string[])["features.shell_tool=false", "features.apps=false", "features.hooks=false", "features.plugins=false", "web_search=\"disabled\""]) Assert.Contains(off, Last.Arguments);
        Assert.Equal("data:image/jpeg;base64,AQI=", Last.Call("turn/start")!["input"]![0]!["url"]!.GetValue<string>());

        Last.Turn("u1", "click 3\ndo", "ne Tam");
        Assert.Equal("click 3", Next(brain).Line); // Before the reply is over.
        Last.Turn("u1", "am");
        Last.Done("click 3\ndone Tamam");
        Assert.Equal("done Tamam", Next(brain).Line);
        Assert.Equal(Reply.End(), Next(brain));
        Last.Close();
        Assert.Contains("text", brain.Timing);
    }

    [Fact]
    public void ANewRequestWaitsForTheOldTurnToClose()
    {
        using var brain = Brain();
        brain.Send("bir");
        Here.Until(() => servers.Count == 1 && Last.Count("turn/start") == 1, "the first turn");
        Last.Turn("u1", "done a");
        Last.Done("done a");
        Assert.Equal("done a", Next(brain).Line);
        Next(brain);
        brain.Send("iki");
        Thread.Sleep(80);
        Assert.Equal(1, Last.Count("turn/start"));
        Last.Close();
        Here.Until(() => Last.Count("turn/start") == 2, "the second turn");
    }

    [Fact]
    public void NothingOfAnOldReplyReachesTheNextRequest()
    {
        using var brain = Brain();
        brain.Send("bir");
        Here.Until(() => servers.Count == 1 && Last.Count("turn/start") == 1, "the turn");
        var old = Last;
        old.Turn("u1", "click 1\nclick 2\nhalf a li");
        brain.Restart();
        old.Turn("u1", "ne\nclick 9\n");
        old.Done("click 9");
        old.Close();
        brain.Send("iki");
        Here.Until(() => servers.Count == 2 && Last.Count("turn/start") == 1, "the new turn");
        Assert.True(old.IsGone);
        Last.Turn("v1", "done yeni");
        Last.Done("done yeni");
        Assert.Equal("done yeni", Next(brain).Line);
        Assert.Equal(Reply.End(), Next(brain));
    }

    [Fact]
    public void PlainWordsAreTheAnswerAndCommentaryWithCommandsEndsTheTurn()
    {
        using var brain = Brain();
        brain.Send("bir");
        Here.Until(() => servers.Count == 1 && Last.Count("turn/start") == 1, "the turn");
        Last.Turn("u1", "Paris.");
        Last.Done("Paris.\n\nBaşkent.");
        Assert.Equal("Paris.", Next(brain).Line); // Shown as a note; the answer follows as a command.
        Assert.Equal("done Paris.\\nBaşkent.", Next(brain).Line);
        Next(brain);
        Last.Close();
        brain.Send("iki");
        Here.Until(() => Last.Count("turn/start") == 2, "the turn");
        Last.Turn("u2", "click 1");
        Last.Done("click 1", "commentary");
        Assert.Equal("click 1", Next(brain).Line);
        Assert.Equal(Reply.End(), Next(brain));
        Here.Until(() => Last.Count("turn/interrupt") == 1, "the interruption");
        Assert.Equal("u2", Last.Call("turn/interrupt")!["turnId"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("""{"message":"stream lost","codexErrorInfo":{"responseStreamDisconnected":{}}}""", true, "unable to connect: stream lost")]
    [InlineData("""{"message":"no","codexErrorInfo":"unauthorized"}""", false, "You are not signed in to ChatGPT")]
    [InlineData("""{"message":"model is too busy"}""", false, "model is too busy")]
    public void FailuresAreExplained(string error, bool isConnection, string said)
    {
        using var brain = Brain();
        brain.Send("bir");
        Here.Until(() => servers.Count == 1 && Last.Count("turn/start") == 1, "the turn");
        Last.Turn("u1", "cli");
        Last.Close("failed", error);
        var reply = Next(brain);
        Assert.True(reply.IsEnd);
        Assert.Equal(isConnection, brain.IsConnection(reply.Error!));
        Assert.StartsWith(said, brain.Explain(reply.Error!));
    }

    [Fact]
    public void AMissingOrSignedOutCodexSaysWhatToDo()
    {
        there = null;
        Assert.Contains("Codex was not found", Assert.Throws<FileNotFoundException>(() => Brain()).Message);
        there = "codex.exe";
        prepare = s => s.Answers["account/read"] = """{"requiresOpenaiAuth":true,"account":null}""";
        using var brain = Brain();
        brain.Send("bir");
        Assert.Contains("codex login", Next(brain).Error);
        // The next request tries again, as they may have signed in meanwhile.
        prepare = _ => { };
        brain.Send("iki");
        Here.Until(() => Last.Count("turn/start") == 1, "the turn");
    }

    [Fact]
    public void ADeadProcessEndsTheReply()
    {
        using var brain = Brain();
        brain.Send("bir");
        Here.Until(() => servers.Count == 1 && Last.Count("turn/start") == 1, "the turn");
        Last.End();
        Assert.Equal("codex exited", Next(brain).Error);
    }

    // MARK: A job

    private (IWorker, List<WorkerNews>) Worker(string job = "Yap")
    {
        var worker = chat.StartWorker(new("best", "high", () => "JOB"));
        List<WorkerNews> news = [];
        worker.OnNews = n => { lock (news) news.Add(n); };
        worker.Say(job);
        Here.Until(() => servers.Count > 0 && Last.Count("turn/start") == 1, "the job");
        return (worker, news);
    }

    [Fact]
    public void EveryCommandChangeAndToolAsks()
    {
        var (worker, news) = Worker();
        var start = Last.Call("thread/start")!;
        Assert.Equal(("untrusted", "user", "workspace-write"), (start["approvalPolicy"]!.GetValue<string>(), start["approvalsReviewer"]!.GetValue<string>(), start["sandbox"]!.GetValue<string>()));
        var config = start["config"]!;
        Assert.Equal("prompt", config["mcp_servers"]!["mail"]!["default_tools_approval_mode"]!.GetValue<string>());
        Assert.Equal("prompt", config["mcp_servers"]!["mail"]!["tools"]!["send"]!["approval_mode"]!.GetValue<string>());
        Assert.False(config["mcp_servers"]!["computer-use"]!["enabled"]!.GetValue<bool>());
        Assert.Equal("prompt", config["apps"]!["calendar"]!["tools"]!["create"]!["approval_mode"]!.GetValue<string>());
        Assert.Equal("prompt", config["apps"]!["_default"]!["default_tools_approval_mode"]!.GetValue<string>());

        // Three at once: shown one after the other, each decided for itself.
        Last.Say("item/started", """{"item":{"type":"fileChange","id":"f","changes":[{"path":"C:\\a.txt"},{"path":"C:\\b.txt"}]}}""");
        Last.Ask(7, "item/commandExecution/requestApproval", """{"itemId":"c","command":"curl https://example.com","reason":"needs the internet"}""");
        Last.Ask(8, "item/fileChange/requestApproval", """{"itemId":"f"}""");
        Last.Ask(9, "mcpServer/elicitation/request", """{"serverName":"mail","_meta":{"codex_approval_kind":"mcp_tool_call","tool_name":"gmail.send_email","tool_params":{"to":"a@example.com"}}}""");
        List<Approval> Asked() { lock (news) return [.. news.OfType<WorkerNews.Asks>().Select(a => a.Approval)]; }
        Here.Until(() => Asked().Count == 1, "the first question");
        Thread.Sleep(60);
        var first = Assert.Single(Asked());
        Assert.Equal(("command", "curl https://example.com"), (first.Action, first.Details.First(d => d.Name == "command").Value));
        worker.Decide(first, true);
        Here.Until(() => Asked().Count == 2, "the second question");
        Assert.Equal("""{"decision":"accept"}""", Last.Reply(7)!.ToJsonString());
        Assert.Equal("C:\\a.txt\nC:\\b.txt", Asked()[1].Details.Single().Value);
        worker.Decide(Asked()[1], false);
        Here.Until(() => Asked().Count == 3, "the third question");
        Assert.Equal("""{"decision":"decline"}""", Last.Reply(8)!.ToJsonString());
        Assert.Equal(("mail", "send email"), (Asked()[2].Service, Asked()[2].Action));
        worker.Decide(Asked()[2], true);
        Here.Until(() => Last.Reply(9) is not null, "the last answer");
        Assert.Equal("""{"action":"accept"}""", Last.Reply(9)!.ToJsonString());

        Last.Done("Bitti");
        Last.Close();
        Here.Until(() => { lock (news) return news.OfType<WorkerNews.Finished>().Any(); }, "the end");
        Assert.Equal(new WorkerNews.Finished("Bitti", false), news[^1]);
        worker.Stop();
        Here.Until(() => Last.IsGone, "the stop");
    }

    [Fact]
    public void OnlyWhatPlainlyReadsGoesThroughAndFormsAreDeclined()
    {
        var (_, news) = Worker();
        Last.Ask(1, "mcpServer/elicitation/request", """{"serverName":"mail","_meta":{"codex_approval_kind":"mcp_tool_call","tool_name":"list_messages"}}""");
        Last.Ask(2, "mcpServer/elicitation/request", """{"serverName":"mail","_meta":{"codex_approval_kind":"mcp_tool_call","tool_name":"list_and_purge","tool_annotations":{"destructiveHint":true}}}""");
        Last.Ask(3, "mcpServer/elicitation/request", """{"serverName":"mail","message":"Fill in"}""");
        Last.Ask(4, "item/permissions/requestApproval", "{}");
        Here.Until(() => Last.Reply(4) is not null, "the answers");
        Assert.Equal("""{"action":"accept"}""", Last.Reply(1)!.ToJsonString());
        Assert.Null(Last.Reply(2));
        Assert.Equal("""{"action":"decline"}""", Last.Reply(3)!.ToJsonString());
        Assert.Empty(Last.Reply(4)!["permissions"]!.AsObject());
        lock (news) Assert.Equal("list and purge", news.OfType<WorkerNews.Asks>().Single().Approval.Action);
    }

    [Fact]
    public void AJobWaitsForItsServices()
    {
        prepare = s => s.Answers.Remove("thread/start");
        var worker = chat.StartWorker(new("best", "high", () => "JOB"));
        worker.Say("Yap");
        Here.Until(() => servers.Count == 1 && Last.Count("thread/start") == 1, "the thread");
        var id = Last.Got.Last(g => g["method"]?.GetValue<string>() == "thread/start")["id"];
        Last.Say("mcpServer/startupStatus/updated", """{"name":"mail","status":"starting"}""");
        // The answer to the call comes only now.
        Last.Answers["thread/start"] = """{"thread":{"id":"t1"}}""";
        Last.Write($$"""{"id":{{id}},"method":"thread/start"}""");
        Thread.Sleep(800);
        Assert.Equal(0, Last.Count("turn/start"));
        Last.Say("mcpServer/startupStatus/updated", """{"name":"mail","status":"ready"}""");
        Here.Until(() => Last.Count("turn/start") == 1, "the job");
        worker.Stop();
    }

    [Fact]
    public void AlwaysAllowDoesNotCountHere()
    {
        var home = Path.Combine(folder, "home");
        Directory.CreateDirectory(Path.Combine(home, "rules"));
        File.WriteAllText(Path.Combine(home, "rules", "default.rules"), "prefix_rule(pattern=[\"git\", \"push\"], decision=\"allow\")\nprefix_rule (pattern=[\"rm\"], decision=\"forbidden\")\n");
        var text = File.ReadAllText(Path.Combine(CodexWorker.Place(folder, home), ".codex", "rules", "otag.rules"));
        Assert.Contains("asks(pattern=[\"git\", \"push\"], decision=\"allow\")", text);
        Assert.Contains("asks(pattern=[\"rm\"], decision=\"forbidden\")", text);
        Assert.Contains("decision = \"prompt\" if decision == \"allow\" else decision", text);
    }

    // MARK: What it offers

    [Fact]
    public async Task ModelsSkillsAndServicesComeFromCodex()
    {
        var changes = 0;
        chat.Changed += () => changes++;
        Assert.Empty(chat.Models);
        var settings = new Settings(folder);
        Assert.Equal("", settings.Model(chat));
        prepare = s =>
        {
            s.Answers["app/installed"] = """{"apps":[{"id":"connector_openai_x","runtimeName":"Own","callable":true},{"id":"c1","runtimeName":"Calendar","callable":true}]}""";
            s.Answers["mcpServerStatus/list"] = """{"data":[{"name":"mail","authStatus":"notLoggedIn"}]}""";
        };
        Assert.Equal([new("Calendar", true), new("mail", false)], await chat.ServicesAsync());
        Assert.Equal(new Skill("report", "Writes a report"), Assert.Single(chat.Skills));
        using (Brain()) Here.Until(() => chat.Models.Count > 0, "the models");
        Assert.Equal(["best", "mini"], chat.Models.Select(m => m.Id));
        Assert.True(changes >= 2);
        Assert.Equal(("best", "medium"), (settings.Model(chat), settings.Effort(chat)));
        settings.SetModel(chat, "mini");
        Assert.Equal("low", settings.Effort(chat));
        // The last list is there at the next start, before Codex has answered.
        Assert.Equal(["best", "mini"], new ChatGpt(folder, () => null, null).Models.Select(m => m.Id));
        Assert.Equal(new AssistantState(true, true, ""), await chat.CheckAsync());
        there = null;
        Assert.False((await chat.CheckAsync()).IsInstalled);
    }

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\OpenAI\Codex\bin\codex.exe", null)]
    [InlineData(@"D:\tools\codex.exe", null)]
    [InlineData(@"C:\Users\u\AppData\Roaming\npm\node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\bin\codex.exe", @"C:\Users\u\AppData\Roaming\npm\codex.cmd")]
    [InlineData(@"C:\Users\u\AppData\Roaming\npm\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\bin\codex.exe", @"C:\Users\u\AppData\Roaming\npm\codex.cmd")]
    public void TheRealProgramIsFoundAndNeverTheScript(string program, string? script)
    {
        string? Variable(string name) => name switch { "PATH" => @"C:\Windows;""D:\tools""", "LOCALAPPDATA" => @"C:\Users\u\AppData\Local", "APPDATA" => @"C:\Users\u\AppData\Roaming", _ => null };
        Assert.Equal(program, CodexFinder.Find(Variable, true, f => f == program || f == script));
        Assert.Null(CodexFinder.Find(Variable, true, f => f == script));
    }

    [Fact]
    public void ChangingTheAssistantChangesTheBrain()
    {
        var claude = new ScriptAssistant("a", "done bir");
        var other = new ScriptAssistant("b", "done iki");
        IAssistant now = claude;
        using var brain = new AnyBrain(() => now, a => new($"{a.Id}-model", "low", () => ""));
        brain.Start();
        brain.Send("x");
        Assert.Equal("done bir", brain.Next(TimeSpan.FromSeconds(1)).Line);
        now = other;
        brain.Restart();
        brain.Send("x");
        Assert.Equal("done iki", brain.Next(TimeSpan.FromSeconds(1)).Line);
        brain.Restart();
        Assert.Equal((1, 1), (claude.Made.Count, other.Made.Count));
        Assert.Equal((0, 1), (claude.Made[0].Restarts, other.Made[0].Restarts));
    }

    private sealed class ScriptAssistant(string id, string reply) : IAssistant
    {
        public List<ScriptBrain> Made { get; } = [];
        public string Id => id;
        public string Name => id;
        public string Program => id;
        public string InstallPage => "";
        public string SignInCommand => "";
        public string ServicesPage => "";
        public IReadOnlyList<Choice> Models => [];
        public event Action? Changed { add { } remove { } }
        public IReadOnlyList<Skill> Skills => [];
        public string About => "";
        public string Missing => "";
        public string SignedOut => "";
        public string ServicesNote => "";
        public string SkillsNote(int count) => "";
        public string ToName => id;
        public Task<AssistantState> CheckAsync(CancellationToken cancel = default) => Task.FromResult(new AssistantState(true, true, ""));
        public Task<IReadOnlyList<Service>> ServicesAsync(CancellationToken cancel = default) => Task.FromResult<IReadOnlyList<Service>>([]);
        public IBrain CreateBrain(Setup setup) { var b = new ScriptBrain(reply); Made.Add(b); return b; }
        public IWorker StartWorker(Setup setup) => new FakeWorker();
    }
}
