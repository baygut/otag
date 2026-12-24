using System.Text.Json;
using System.Text.Json.Nodes;

namespace Otag.Claude;

/// <summary>A Claude Code process that can reach the user's connectors and tools, for one background job.</summary>
public sealed class ClaudeWorker : IWorker
{
    /// <summary>Connectors are ready about this long after the process starts.</summary>
    private const double Connecting = 11;

    /// <summary>
    /// Claude Code's auto mode judges each step: harmless ones run, risky ones do not. It would also send a message
    /// when the job says so, but a job begins with words heard by a microphone. So whatever a service sends to other
    /// people, deletes or pays is shown to the user first. The Mac app does this with a hook, which needs a shell;
    /// "ask" rules need none and hold in auto mode too. They match a little more than the hook, and what only reads
    /// is let through in <see cref="ToolNames.OnlyReads"/>.
    /// </summary>
    private static readonly string[] AskVerbs =
        ["send", "reply", "forward", "post", "share", "publish", "invite", "delete", "trash", "merge", "pay", "buy", "purchase", "transfer", "refund"];

    internal static string Settings => new JsonObject
    {
        ["permissions"] = new JsonObject { ["ask"] = new JsonArray([.. AskVerbs.SelectMany(v => new[] { $"mcp__*_{v}*", $"mcp__*{char.ToUpperInvariant(v[0])}{v[1..]}*" }).Select(r => (JsonNode)r!)]) },
    }.ToJsonString();

    private readonly IAssistant owner;
    private readonly LineProcess process;
    private readonly Papers papers;
    private readonly ClaudeSkills skills;
    private Action<WorkerNews> onNews = _ => { };

    public DateTime Born { get; } = DateTime.UtcNow;
    public DateTime ReadyAt => Born.AddSeconds(Connecting);
    public Action<WorkerNews> OnNews { set => onNews = value; }

    public ClaudeWorker(Setup setup, string folder, ClaudeSkills skills, IAssistant owner)
    {
        (this.skills, this.owner) = (skills, owner);
        papers = new Papers(folder);
        List<string> arguments =
        [
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--model", setup.Model, "--effort", setup.Effort,
            // Without Git for Windows there is no Bash; PowerShell is there then.
            "--tools", "WebSearch,WebFetch,ToolSearch,Skill,Read,Write,Edit,Bash" + (OperatingSystem.IsWindows() ? ",PowerShell" : ""),
            "--permission-prompt-tool", "stdio", "--permission-mode", "auto", "--settings", papers.Add(Settings, "json"), "--setting-sources", "",
            "--no-session-persistence", "--system-prompt-file", papers.Add(setup.Instructions(), "txt"),
        ];
        if (skills.Plugin() is { } plugin) arguments.AddRange(["--plugin-dir", plugin]);
        // The servers set up on this PC; the connectors of the account come by themselves.
        var own = Environment.GetEnvironmentVariable("OTAG_MCP") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude.json");
        if (File.Exists(own)) arguments.AddRange(["--mcp-config", own]);
        process = new LineProcess("claude job", ClaudeFinder.Find() ?? throw new FileNotFoundException(owner.Missing), arguments, Read, () => { papers.Clear(); onNews(new WorkerNews.Gone()); }, ClaudeCode.Environment);
    }

    public void Say(string text) => Send(new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = text } });

    public void Decide(Approval approval, bool yes) => Answer(approval.Request, approval.Input, yes);

    public void Stop() { onNews = _ => { }; process.Dispose(); papers.Clear(); }

    private void Send(JsonObject o) => process.Write(o.ToJsonString());

    private void Answer(string request, JsonElement input, bool yes) => Send(new JsonObject
    {
        ["type"] = "control_response",
        ["response"] = new JsonObject
        {
            ["subtype"] = "success", ["request_id"] = request,
            ["response"] = yes ? new JsonObject { ["behavior"] = "allow", ["updatedInput"] = input.ValueKind == JsonValueKind.Object ? JsonObject.Create(input) : new JsonObject() }
                : new JsonObject { ["behavior"] = "deny", ["message"] = "The user declined this action." },
        },
    });

    private void Read(string line)
    {
        papers.Clear();
        JsonDocument document;
        try { document = JsonDocument.Parse(line); } catch (JsonException) { return; }
        using (document)
        {
            var all = document.RootElement;
            switch (all.Text("type"))
            {
                case "assistant" when all.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array:
                    foreach (var block in blocks.EnumerateArray())
                        if (block.Text("type") == "tool_use") onNews(new WorkerNews.Step(ToolNames.Describe(block.Text("name") ?? "")));
                    break;
                case "control_request" when all.TryGetProperty("request", out var request) && request.Text("subtype") == "can_use_tool" && all.Text("request_id") is { } id:
                    Ask(id, request.Text("tool_name") ?? "", request.TryGetProperty("input", out var input) ? input.Clone() : default);
                    break;
                case "result":
                    var failed = all.TryGetProperty("is_error", out var bad) && bad.ValueKind == JsonValueKind.True;
                    var said = (all.Text("result") ?? "").Trim();
                    onNews(new WorkerNews.Finished(failed ? owner.Explain(said) : said, failed));
                    break;
            }
        }
    }

    /// <summary>What plainly only reads goes through; anything else is for the user to decide.</summary>
    private void Ask(string id, string tool, JsonElement input)
    {
        if (ToolNames.OnlyReads(tool) || (tool == "Read" && skills.Contains(input.Text("file_path") ?? ""))) { Answer(id, input, true); return; }
        onNews(new WorkerNews.Asks(ToolNames.Approval(id, tool, input)));
    }
}
