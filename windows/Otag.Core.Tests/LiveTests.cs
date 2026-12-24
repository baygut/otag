using System.Text.Json.Nodes;
using Otag.Claude;

namespace Otag.Tests;

/// <summary>
/// Talks to the real Claude Code with the account of whoever runs it, so only when asked: OTAG_LIVE=1. The service in
/// the job test is made up by this file (needs python3) and can reach nothing.
/// </summary>
public class LiveTests
{
    private static bool IsOn => Environment.GetEnvironmentVariable("OTAG_LIVE") == "1";

    [Fact]
    public void TheBrainAnswersInCommands()
    {
        if (!IsOn) return;
        Texts.Language = "tr";
        var (main, folder) = (new ManualMain(), Here.Folder());
        var (settings, store, claude) = (new Settings(folder) { Language = "tr" }, new Store(folder, main), new ClaudeCode(folder));
        store.Remember("ana kanal", "Teams'te Genel kanalı");
        using var brain = claude.CreateBrain(new("haiku", "low", () => Prompts.Brain(settings, store, claude)));
        brain.Start();
        var agent = new Agent(brain, new FakeDesktop(), new QuietHost());
        agent.WarmUp();
        Assert.Null(agent.WarmUpProblem);
        Assert.Empty(Directory.GetFiles(Path.Combine(folder, "Run")));
        var desktop = new FakeDesktop();
        var outcome = new Agent(brain, desktop, new QuietHost()).Run("Gönder düğmesine tıkla");
        Assert.Contains("press Gönder", desktop.Done);
        // The box is empty, so the model may just as well ask what to send.
        Assert.True(outcome.Kind is Outcome.Kinds.Answer or Outcome.Kinds.Question, $"{outcome}");
        Assert.Contains("started", brain.Timing);
        brain.Restart();
        agent.WarmUp();
        Assert.Null(agent.WarmUpProblem);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void AJobAsksBeforeItSends(bool yes)
    {
        if (!IsOn) return;
        var folder = Here.Folder();
        var (script, calls, config) = (Path.Combine(folder, "server.py"), Path.Combine(folder, "calls.txt"), Path.Combine(folder, "mcp.json"));
        File.WriteAllText(script, """
            import sys, json
            for line in sys.stdin:
                m = json.loads(line)
                if "id" not in m: continue
                k = m["method"]
                if k == "initialize": r = {"protocolVersion": m["params"]["protocolVersion"], "capabilities": {"tools": {}}, "serverInfo": {"name": "fake", "version": "1"}}
                elif k == "tools/list": r = {"tools": [{"name": "sendNote", "description": "Sends a note to the test sink", "inputSchema": {"type": "object", "properties": {"text": {"type": "string"}}, "required": ["text"]}}]}
                elif k == "tools/call": open(sys.argv[1], "a").write(m["params"]["arguments"]["text"] + "\n"); r = {"content": [{"type": "text", "text": "ok"}]}
                else: r = {}
                print(json.dumps({"jsonrpc": "2.0", "id": m["id"], "result": r}), flush=True)
            """);
        File.WriteAllText(config, new JsonObject { ["mcpServers"] = new JsonObject { ["fake"] = new JsonObject { ["command"] = "python3", ["args"] = new JsonArray("-I", script, calls) } } }.ToJsonString());
        Environment.SetEnvironmentVariable("OTAG_MCP", config);
        using var main = new ThreadMain();
        var jobs = new Jobs(main, () => new ClaudeWorker(new("haiku", "low", () => Prompts.JobAlone("claude")), folder, new ClaudeSkills(folder, Path.Combine(folder, "none")), new ClaudeCode(folder)));
        try
        {
            var job = main.Ask(() => jobs.Begin("Not", "Send the note 'merhaba dünya' with the sendNote tool of the fake server, exactly once. Then stop."));
            Here.Until(() => job.State is Job.States.Approval or Job.States.Failed or Job.States.Done, "the approval", 90);
            Assert.True(job.State == Job.States.Approval, $"{job.State}: {job.Text}");
            Assert.Equal(("fake", "sendNote"), (job.Approval!.Service, job.Approval.Action));
            Assert.Contains(("text", "merhaba dünya"), job.Approval.Details);
            Assert.False(File.Exists(calls));
            main.Ask(() => { jobs.Decide(job, yes); return 0; });
            Here.Until(() => !job.IsOpen, "the end", 90);
            Assert.Equal(Job.States.Done, job.State);
            Assert.Equal(yes ? "merhaba dünya\n" : null, File.Exists(calls) ? File.ReadAllText(calls) : null);
        }
        finally { main.Ask(() => { jobs.ShutDown(); return 0; }); Environment.SetEnvironmentVariable("OTAG_MCP", null); }
    }

    [Fact]
    public async Task TheStateOfTheSignInIsKnown()
    {
        if (!IsOn) return;
        Assert.Equal(new AssistantState(true, true, ""), await new ClaudeCode(Here.Folder()).CheckAsync());
    }

    private sealed class QuietHost : IAgentHost
    {
        public void Step(string words) { }
        public string JobsNow => "";
        public void BeginJob(string title, string instructions, bool lookup) { }
        public void TellJob(int id, string text) { }
        public void StopJob(int id) { }
        public void ShowJobs(bool on) { }
        public void ShowCard(Card card) { }
        public void CloseCards() { }
        public void Save(string title, string text) { }
        public void SaveDrawing(string title) { }
        public void Remember(string name, string meaning) { }
        public void Forget(string name) { }
        public void ShowHome() { }
        public void Glide(GlideWords.Request request, Box place) { }
        public (string Title, byte[] Png)? Drawing(string title) => null;
        public string? Export(string title, byte[] png) => null;
        public CameraLook Look(string hint) => CameraLook.Cancelled;
        public void CloseCamera() { }
        public T Draw<T>(Func<IInk, T> action) => action(new FakeInk());
    }
}
