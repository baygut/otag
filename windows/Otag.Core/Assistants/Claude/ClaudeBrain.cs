using System.Text.Json;
using System.Text.Json.Nodes;

namespace Otag.Claude;

/// <summary>A Claude Code process that stays open for the conversation and may use no tools.</summary>
public sealed class ClaudeBrain(Setup setup, string folder, IAssistant owner) : IBrain
{
    public string Model { get; set; } = setup.Model;
    public string Effort { get; set; } = setup.Effort;
    public string Timing => replies.Timing;
    public string ToName => owner.ToName;
    public string Explain(string error) => owner.Explain(error);

    private readonly Papers papers = new(folder);
    private readonly Replies replies = new();
    private LineProcess? process;
    private string stopReason = "";
    private bool ended;
    private (string Text, byte[]? Jpeg) last = ("", null);
    /// <summary>Counts the processes, so that a reply from one that was given up cannot reach a later task.</summary>
    private volatile int generation;

    public void Start()
    {
        var mine = Interlocked.Increment(ref generation);
        var file = ClaudeFinder.Find() ?? throw new FileNotFoundException(owner.Missing);
        string[] arguments =
        [
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages", "--verbose",
            "--model", Model, "--effort", Effort, "--tools", "", "--system-prompt-file", papers.Add(setup.Instructions(), "txt"),
            "--safe-mode", "--strict-mcp-config", "--no-session-persistence",
        ];
        process = new LineProcess("claude", file, arguments, line => { if (generation == mine) Read(line); },
            () => { if (generation == mine) replies.End("claude exited"); }, ClaudeCode.Environment);
    }

    public void Stop() { process?.Stop(); papers.Clear(); }
    public void Dispose() { Interlocked.Increment(ref generation); process?.Dispose(); papers.Clear(); }

    public void Restart()
    {
        Interlocked.Increment(ref generation);
        process?.Dispose();
        replies.Clear();
        (stopReason, ended) = ("", false);
        Start();
    }

    public void Resend() => Send(last.Text, last.Jpeg);

    public void Send(string text, byte[]? jpeg = null)
    {
        last = (text, jpeg);
        replies.Begin();
        var content = new JsonArray();
        if (jpeg is not null)
            content.Add(new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/jpeg", ["data"] = Convert.ToBase64String(jpeg) } });
        content.Add(new JsonObject { ["type"] = "text", ["text"] = text });
        process?.Write(new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = content } }.ToJsonString());
    }

    public void Interrupt() => process?.Write(new JsonObject
    {
        ["type"] = "control_request", ["request_id"] = Guid.NewGuid().ToString(), ["request"] = new JsonObject { ["subtype"] = "interrupt" },
    }.ToJsonString());

    public Reply Next(TimeSpan timeout) => replies.Next(timeout);

    /// <summary>One line of the process's own protocol.</summary>
    internal void Read(string line)
    {
        replies.Alive();
        papers.Clear();
        JsonDocument document;
        try { document = JsonDocument.Parse(line); } catch (JsonException) { return; }
        using (document)
        {
            var all = document.RootElement;
            switch (all.Text("type"))
            {
                case "stream_event" when all.TryGetProperty("event", out var e): ReadEvent(e); break;
                case "result":
                    if (!ended)
                    {
                        replies.Drop();
                        var failed = all.TryGetProperty("is_error", out var bad) && bad.ValueKind == JsonValueKind.True;
                        replies.End(failed ? all.Text("result") ?? "request failed" : null);
                    }
                    ended = false;
                    break;
            }
        }
    }

    private void ReadEvent(JsonElement e)
    {
        var kind = e.Text("type");
        if (kind == "message_start") replies.Mark("started");
        if (kind == "content_block_start" && e.TryGetProperty("content_block", out var block)) replies.Mark(block.Text("type") ?? "block");
        if (e.TryGetProperty("delta", out var delta))
        {
            if (delta.Text("type") == "text_delta") replies.Write(delta.Text("text") ?? "");
            else if (delta.Text("stop_reason") is { } reason) stopReason = reason;
        }
        // After "tool_use" the CLI goes on with another message, so the reply is not over yet.
        else if (kind == "message_stop" && stopReason != "tool_use")
        {
            // The CLI's own "result" comes later; the reply is already complete here.
            replies.EndLine();
            ended = true;
            replies.End();
        }
    }
}
