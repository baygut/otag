using System.Text.Json;
using System.Text.Json.Nodes;
using static Otag.Texts;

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
    /// is let through in <see cref="OnlyReads"/>.
    /// </summary>
    private static readonly string[] AskVerbs =
        ["send", "reply", "forward", "post", "share", "publish", "invite", "delete", "trash", "merge", "pay", "buy", "purchase", "transfer", "refund"];

    internal static string Settings => new JsonObject
    {
        ["permissions"] = new JsonObject { ["ask"] = new JsonArray([.. AskVerbs.SelectMany(v => new[] { $"mcp__*_{v}*", $"mcp__*{char.ToUpperInvariant(v[0])}{v[1..]}*" }).Select(r => (JsonNode)r!)]) },
    }.ToJsonString();

    private readonly LineProcess process;
    private readonly Papers papers;
    private readonly ClaudeSkills skills;
    private Action<WorkerNews> onNews = _ => { };

    public DateTime Born { get; } = DateTime.UtcNow;
    public DateTime ReadyAt => Born.AddSeconds(Connecting);
    public Action<WorkerNews> OnNews { set => onNews = value; }

    public ClaudeWorker(Setup setup, string folder, ClaudeSkills skills)
    {
        this.skills = skills;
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
        process = new LineProcess("claude job", ClaudeFinder.FindOrThrow(), arguments, Read, () => { papers.Clear(); onNews(new WorkerNews.Gone()); }, ClaudeCode.Environment);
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
                        if (block.Text("type") == "tool_use") onNews(new WorkerNews.Step(Describe(block.Text("name") ?? "")));
                    break;
                case "control_request" when all.TryGetProperty("request", out var request) && request.Text("subtype") == "can_use_tool" && all.Text("request_id") is { } id:
                    Ask(id, request.Text("tool_name") ?? "", request.TryGetProperty("input", out var input) ? input.Clone() : default);
                    break;
                case "result":
                    var failed = all.TryGetProperty("is_error", out var bad) && bad.ValueKind == JsonValueKind.True;
                    onNews(new WorkerNews.Finished((all.Text("result") ?? "").Trim(), failed));
                    break;
            }
        }
    }

    // MARK: What needs the user's yes

    private void Ask(string id, string tool, JsonElement input)
    {
        if (OnlyReads(tool) || (tool == "Read" && skills.Contains(input.Text("file_path") ?? ""))) { Answer(id, input, true); return; }
        List<(string, string)> details = [];
        if (input.ValueKind == JsonValueKind.Object)
            foreach (var field in input.EnumerateObject().OrderBy(f => f.Name, StringComparer.Ordinal))
                details.Add((field.Name, field.Value.ValueKind == JsonValueKind.String ? field.Value.GetString()! : field.Value.GetRawText()));
        onNews(new WorkerNews.Asks(new Approval(id, ServiceOf(tool), tool.Split("__")[^1].Replace('_', ' '), details, input)));
    }

    private static readonly HashSet<string> Reads = ["get", "list", "search", "read", "fetch", "find", "describe", "count", "status", "query", "show"];
    private static readonly HashSet<string> Writes =
    [
        "send", "post", "create", "update", "delete", "write", "append", "add", "remove", "move", "trash", "apply", "execute", "sql", "run", "deploy", "share",
        "reply", "forward", "label", "mark", "set", "edit", "generate", "start", "stop", "archive", "merge", "publish", "invite", "outbound", "call",
        "capture", "url", "keys", "secret", "secrets", "token", "link", "buy", "pay", "purchase", "transfer", "refund",
    ];

    /// <summary>Only names that plainly read are let through; anything unknown asks.</summary>
    public static bool OnlyReads(string tool)
    {
        if (!tool.StartsWith("mcp__", StringComparison.Ordinal)) return tool is "WebSearch" or "ToolSearch" or "Skill";
        // "getThenSend" is as much two words as "get_then_send".
        var name = System.Text.RegularExpressions.Regex.Replace(tool.Split("__")[^1], "(?<=[a-z0-9])(?=[A-Z])", "_");
        var words = name.ToLowerInvariant().Split(['_', '-'], StringSplitOptions.RemoveEmptyEntries);
        return words.Any(Reads.Contains) && !words.Any(Writes.Contains);
    }

    public static string ServiceOf(string tool)
    {
        var parts = tool.Split("__");
        if (parts.Length < 3) return tool.StartsWith("Web", StringComparison.Ordinal) ? "Web" : L("Bu bilgisayar", "This PC");
        return parts[1].Replace("claude_ai_", "").Replace('_', ' ');
    }

    private static string Describe(string tool) => tool switch
    {
        "ToolSearch" => L("Araçlara bakıyor", "Looking for tools"),
        "WebSearch" => L("Webde arıyor", "Searching the web"),
        "WebFetch" => L("Sayfa okuyor", "Reading a page"),
        "Skill" => L("Skill kullanıyor", "Using a skill"),
        "Read" => L("Dosya okuyor", "Reading a file"),
        "Write" or "Edit" => L("Dosya yazıyor", "Writing a file"),
        "Bash" or "PowerShell" => L("Komut çalıştırıyor", "Running a command"),
        _ => $"{ServiceOf(tool)}: {tool.Split("__")[^1].Replace('_', ' ')}",
    };
}
