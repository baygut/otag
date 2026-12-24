using System.Text.Json;
using System.Text.Json.Nodes;

namespace Otag.Codex;

/// <summary>
/// The quick mind on a ChatGPT subscription: one thread of a "codex app-server" that has nothing to work with but text
/// and pictures. No commands, files, connectors or skills, and as little of the user's own Codex settings as Codex allows.
/// </summary>
public sealed class CodexBrain(Setup setup, ChatGpt owner) : IBrain
{
    public string Model { get; set; } = setup.Model;
    public string Effort { get; set; } = setup.Effort;
    public string Timing => replies.Timing;
    public string ToName => owner.ToName;
    public string Explain(string error) => owner.Explain(error);

    /// <summary>Codex takes a reply apart into messages, and goes on by itself after one that is not marked as final.</summary>
    private const string Extra = "\n\nEvery line starts with a command word, also when you only answer or describe something: write done Paris. and never Paris. alone. "
        + "Every reply is one single final message: use the final channel only, never commentary, and stop when it is written. You have no tools here; the commands above are plain text. "
        + "The next message brings the new screen. If an AGENTS.md text is shown to you, it is about programming and not for you.\n";

    private static readonly string[] Alone =
    [
        "web_search=\"disabled\"", "include_permissions_instructions=false", "include_apps_instructions=false", "include_collaboration_mode_instructions=false",
        "include_environment_context=false", "skills.include_instructions=false", "skills.bundled.enabled=false",
        .. ((string[])["apps", "shell_tool", "unified_exec", "view_image", "skill_search", "sleep_tool", "workspace_dependencies", "shell_snapshot"]).Select(f => $"features.{f}=false"),
    ];

    /// <summary>Everything below happens here.</summary>
    private readonly SerialQueue queue = new("codex brain");
    private readonly Replies replies = new();
    private CodexServer? server;
    private string? thread, turn;
    /// <summary>The reply is complete for us, though Codex may still be closing its turn.</summary>
    private bool isOver = true;
    /// <summary>Waits for the thread, or for the last turn to close.</summary>
    private JsonArray? pending;
    private (string Text, byte[]? Jpeg) last = ("", null);

    public void Start()
    {
        if (!owner.IsThere) throw new FileNotFoundException(owner.Missing);
        queue.Post(() => { pending = null; Boot(); });
    }

    /// <summary>Waits for what has already arrived, so that nothing of an old reply comes after this.</summary>
    public void Stop() => queue.Run(() => server?.Dispose());
    public void Dispose() { Stop(); queue.End(); }

    public void Restart() { Stop(); replies.Clear(); Start(); }
    public void Resend() => Send(last.Text, last.Jpeg);

    public void Send(string text, byte[]? jpeg = null)
    {
        last = (text, jpeg);
        replies.Begin();
        queue.Post(() =>
        {
            pending = [];
            if (jpeg is not null) pending.Add(new JsonObject { ["type"] = "image", ["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(jpeg) });
            pending.Add(new JsonObject { ["type"] = "text", ["text"] = text });
            // Also after a failure, as the user may have installed Codex or signed in meanwhile.
            if (server is null) Boot(); else Go();
        });
    }

    public void Interrupt() => queue.Post(InterruptNow);
    public Reply Next(TimeSpan timeout) => replies.Next(timeout);

    private void InterruptNow() { if (thread is not null && turn is { Length: > 0 }) server?.Call("turn/interrupt", new() { ["threadId"] = thread, ["turnId"] = turn }); }

    private void Boot()
    {
        server?.Dispose();
        (server, thread, turn, isOver) = (null, null, null, true);
        CodexServer mine;
        try { mine = server = owner.Open(queue, Alone); }
        catch (Exception error) { Log.Error("starting Codex", error); Fail(owner.IsThere ? error.Message : owner.Missing); return; }
        mine.OnEvent = Take;
        // It has nothing to ask for. An open question would only hold up the reply.
        mine.OnAsk = (id, _, _) => mine.Answer(id, new() { ["decision"] = "decline", ["action"] = "decline", ["permissions"] = new JsonObject(), ["answers"] = new JsonObject() });
        mine.OnGone = () => Fail("codex exited");
        // Known only after a look on the network, so nothing waits for it.
        mine.Call("account/read", null, account => { if (CodexServer.IsSignedOut(account)) Fail(owner.SignedOut); });
        mine.Call("model/list", null, models =>
        {
            owner.KeepModels(models);
            mine.Call("skills/list", null, skills =>
            {
                owner.KeepSkills(skills);
                mine.Call("config/read", null, config => Open(mine, config));
            });
        });
    }

    private void Open(CodexServer mine, JsonElement config)
    {
        // The user's MCP servers would start with the thread. Each has to be named to be left out.
        var own = new JsonObject();
        foreach (var name in CodexServer.Servers(config).Select(s => s.Name)) own[name] = new JsonObject { ["enabled"] = false };
        var (model, effort) = owner.Fit(Model, Effort);
        mine.Call("thread/start", new()
        {
            ["model"] = model, ["modelProvider"] = "openai", ["ephemeral"] = true, ["environments"] = new JsonArray(), ["cwd"] = Path.GetTempPath(), ["approvalPolicy"] = "never", ["sandbox"] = "read-only",
            ["baseInstructions"] = setup.Instructions() + Extra,
            ["config"] = new JsonObject { ["model_reasoning_effort"] = effort, ["model_reasoning_summary"] = "none", ["mcp_servers"] = own },
        }, answer =>
        {
            if (answer.Get("thread")?.Text("id") is not { } id) { Fail(CodexServer.Problem(answer.Get("error"))); return; }
            thread = id;
            Go();
        });
    }

    private void Go()
    {
        // A message sent into a turn that is still open would be added to it instead of answered.
        if (thread is null || turn is not null || pending is not { } input) return;
        (pending, isOver, turn) = (null, false, "");
        replies.Alive();
        server?.Call("turn/start", new() { ["threadId"] = thread, ["input"] = input }, answer =>
        {
            if (answer.Get("error") is { } error) { turn = null; Finish(CodexServer.Problem(error)); }
        });
    }

    private void Fail(string error)
    {
        var isWaiting = pending is not null || !isOver;
        server?.Dispose();
        (server, thread, turn, pending, isOver) = (null, null, null, null, true);
        replies.Drop();
        replies.Patience = default;
        if (isWaiting) replies.End(error);
    }

    private void Finish(string? error = null)
    {
        if (isOver) return;
        isOver = true;
        replies.Patience = default;
        if (error is null) replies.EndLine(); else replies.Drop();
        replies.End(error);
    }

    private void Take(string method, JsonElement details)
    {
        replies.Alive();
        var item = details.Get("item") ?? default;
        var kind = item.Text("type");
        switch (method)
        {
            case "turn/started": turn = details.Get("turn")?.Text("id") ?? turn; break;
            case "item/started":
                if (kind == "reasoning") replies.Patience = TimeSpan.FromSeconds(180);
                if (kind is "reasoning" or "agentMessage") replies.Mark(kind == "reasoning" ? "thinking" : "text");
                break;
            case "item/agentMessage/delta": if (!isOver) replies.Write(details.Text("delta") ?? ""); break;
            case "item/completed":
                if (kind == "reasoning") replies.Patience = default;
                if (kind != "agentMessage" || isOver) return;
                // Each message ends its own line, or the next one would be glued to it.
                replies.EndLine();
                var lines = (item.Text("text") ?? "").Split('\n');
                var hasCommands = lines.Any(Agent.IsCommand);
                if (item.Text("phase") != "commentary")
                {
                    // Now and then it answers in plain words. Those are the answer.
                    if (!hasCommands) replies.Line("done " + string.Join("\\n", lines.Select(l => l.Trim()).Where(l => l.Length > 0)));
                    Finish();
                }
                else if (hasCommands)
                {
                    // Codex would now ask the model to go on without the new screen, and it would make up the rest.
                    Finish();
                    InterruptNow();
                }
                break;
            case "turn/completed":
                turn = null;
                var ended = details.Get("turn") ?? default;
                Finish(ended.Text("status") == "failed" ? CodexServer.Problem(ended.Get("error")) : null);
                Go();
                break;
        }
    }
}
