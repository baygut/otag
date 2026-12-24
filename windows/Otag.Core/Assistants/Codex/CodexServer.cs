using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Otag.Codex;

/// <summary>Things that happen one after the other, away from the thread that asks for them.</summary>
internal sealed class SerialQueue
{
    private readonly BlockingCollection<Action> actions = [];
    private readonly Thread thread;

    public SerialQueue(string name)
    {
        thread = new Thread(() => { foreach (var action in actions.GetConsumingEnumerable()) Guard.Run(name, action); }) { IsBackground = true, Name = name };
        thread.Start();
    }

    public void Post(Action action) { try { actions.Add(action); } catch (InvalidOperationException) { /* It has ended. */ } }

    /// <summary>Waits for everything that came before.</summary>
    public void Run(Action action)
    {
        if (Thread.CurrentThread == thread) { action(); return; }
        using var done = new ManualResetEventSlim();
        Post(() => { try { action(); } finally { done.Set(); } });
        done.Wait(TimeSpan.FromSeconds(5));
    }

    public void After(double seconds, Action action) => Task.Delay(TimeSpan.FromSeconds(seconds)).ContinueWith(_ => Post(action), TaskScheduler.Default);
    public void End() => actions.CompleteAdding();
}

/// <summary>Starts the program with its settings and gives its two ends. In tests a pretend one takes its place.</summary>
public interface ILines : IDisposable { void Write(string line); }
public delegate ILines OpenCodex(IReadOnlyList<string> arguments, Action<string> onLine, Action onEnd);

/// <summary>
/// One "codex app-server" that stays open: the official Codex CLI, driven by JSON messages, one per line. It uses the
/// user's own "Sign in with ChatGPT"; Otag never sees that sign-in. Everything happens on one queue, in order.
/// </summary>
internal sealed class CodexServer : IDisposable
{
    /// <summary>Something happened: the method and its details.</summary>
    public Action<string, JsonElement> OnEvent { get; set; } = (_, _) => { };
    /// <summary>Codex waits for an answer to this, given with <see cref="Answer"/>.</summary>
    public Action<JsonElement, string, JsonElement> OnAsk { get; set; } = (_, _, _) => { };
    public Action OnGone { get; set; } = () => { };

    private readonly ILines lines;
    private readonly Dictionary<int, Action<JsonElement>> waiting = [];
    private int count;
    private bool isOver;

    /// <summary>
    /// Parts of Codex that a voice assistant has no use for, or that would drive the screen next to it. Set as values
    /// and not with --disable, which stops at a name that this version does not know.
    /// </summary>
    private static readonly string[] Off =
    [
        .. ((string[])["hooks", "plugins", "computer_use", "browser_use", "browser_use_external", "in_app_browser", "image_generation", "goals", "worktrees", "tool_suggest", "memories", "multi_agent", "multi_agent_v2"]).Select(f => $"features.{f}=false"),
        "agents.enabled=false", "tools.experimental_request_user_input.enabled=false", "notify=[]", "developer_instructions=\"\"", "project_doc_max_bytes=0",
    ];

    public CodexServer(OpenCodex open, SerialQueue queue, params IEnumerable<string> settings)
    {
        lines = open(["app-server", .. Off.Concat(settings).SelectMany(s => (string[])["-c", s])],
            line => queue.Post(() => { if (!isOver) Receive(line); }), () => queue.Post(() => { if (!isOver) OnGone(); }));
        Call("initialize", new() { ["clientInfo"] = new JsonObject { ["name"] = "otag", ["title"] = "Otag", ["version"] = "1.0" }, ["capabilities"] = new JsonObject { ["experimentalApi"] = true } });
        lines.Write("""{"method":"initialized"}""");
    }

    public void Dispose() { isOver = true; lines.Dispose(); }

    /// <summary>Gives back the result, or an object with "error" in it.</summary>
    public void Call(string method, JsonObject? parameters = null, Action<JsonElement>? then = null)
    {
        waiting[++count] = then ?? (_ => { });
        lines.Write(new JsonObject { ["id"] = count, ["method"] = method, ["params"] = parameters ?? [] }.ToJsonString());
    }

    public void Answer(JsonElement id, JsonObject result) => lines.Write(new JsonObject { ["id"] = JsonNode.Parse(id.GetRawText()), ["result"] = result }.ToJsonString());

    private void Receive(string line)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(line); } catch (JsonException) { return; }
        using (document)
        {
            // What is kept lives longer than this line.
            var all = document.RootElement.Clone();
            var parameters = all.Get("params") ?? default;
            if (all.Text("method") is { } method)
            {
                if (all.Get("id") is { } asked) OnAsk(asked, method, parameters); else OnEvent(method, parameters);
            }
            else if (all.Get("id") is { ValueKind: JsonValueKind.Number } id && waiting.Remove(id.GetInt32(), out var then)) then(all.Get("result") ?? all);
        }
    }

    // MARK: What the answers mean

    /// <summary>What a failed turn or call says, with a word in front that tells a lost connection from the rest.</summary>
    public static string Problem(JsonElement? error)
    {
        if (error is not { ValueKind: JsonValueKind.Object } e) return "request failed";
        string text = e.Text("message") ?? "request failed", kind = e.Get("codexErrorInfo")?.GetRawText() ?? "";
        if (kind.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)) return $"unauthorized: {text}";
        return ((string[])["Connection", "Disconnected", "TooManyFailed", "Overloaded"]).Any(k => kind.Contains(k, StringComparison.OrdinalIgnoreCase)) ? $"unable to connect: {text}" : text;
    }

    /// <summary>The MCP servers in the user's Codex settings, from the answer to "config/read".</summary>
    public static IEnumerable<JsonProperty> Servers(JsonElement answer) => (answer.Get("config") ?? default).Fields("mcp_servers").Where(s => s.Value.ValueKind == JsonValueKind.Object);

    /// <summary>The ChatGPT app puts these into the settings. They would move the mouse of the user, who goes on working.</summary>
    public static bool DrivesScreen(string server) => server is "node_repl" or "computer-use";

    /// <summary>Whether "account/read" found nobody signed in.</summary>
    public static bool IsSignedOut(JsonElement account) => account.Get("error") is null && account.Is("requiresOpenaiAuth") && account.Get("account") is not { ValueKind: JsonValueKind.Object };
}
