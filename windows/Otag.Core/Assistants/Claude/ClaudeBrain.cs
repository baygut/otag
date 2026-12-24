using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Otag.Claude;

/// <summary>A Claude Code process that stays open for the conversation and may use no tools.</summary>
public sealed class ClaudeBrain(Setup setup, string folder) : IBrain
{
    public string Model { get; set; } = setup.Model;
    public string Effort { get; set; } = setup.Effort;
    public string Timing { get; private set; } = "";

    private readonly Papers papers = new(folder);
    private readonly Lock gate = new();
    private readonly SemaphoreSlim arrived = new(0);
    private readonly Queue<Reply> replies = [];
    private LineProcess? process;
    private string partial = "", stopReason = "";
    private bool ended;
    private long lastSign = Stopwatch.GetTimestamp(), sent = Stopwatch.GetTimestamp();
    private (string Text, byte[]? Jpeg) last = ("", null);
    /// <summary>Counts the processes, so that a reply from one that was given up cannot reach a later task.</summary>
    private int generation;

    public void Start()
    {
        var mine = ++generation;
        var file = ClaudeFinder.FindOrThrow();
        string[] arguments =
        [
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages", "--verbose",
            "--model", Model, "--effort", Effort, "--tools", "", "--system-prompt-file", papers.Add(setup.Instructions(), "txt"),
            "--safe-mode", "--strict-mcp-config", "--no-session-persistence",
        ];
        process = new LineProcess("claude", file, arguments, line => { if (generation == mine) Read(line); },
            () => { if (generation == mine) Add(Reply.End("claude exited")); }, ClaudeCode.Environment);
    }

    public void Stop() { process?.Stop(); papers.Clear(); }
    public void Dispose() { generation++; process?.Dispose(); papers.Clear(); }

    public void Restart()
    {
        generation++;
        process?.Dispose();
        lock (gate) replies.Clear();
        (partial, stopReason, ended) = ("", "", false);
        Start();
    }

    public void Resend() => Send(last.Text, last.Jpeg);

    public bool IsConnection(string error)
    {
        string[] signs = ["unable to connect", "certificate", "econn", "enotfound", "etimedout", "timed out", "socket", "network", "overloaded", "529", "503", "502"];
        return signs.Any(s => error.Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    public void Send(string text, byte[]? jpeg = null)
    {
        last = (text, jpeg);
        sent = lastSign = Stopwatch.GetTimestamp();
        Timing = "reply";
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

    public Reply Next(TimeSpan timeout)
    {
        while (true)
        {
            lock (gate) if (replies.TryDequeue(out var reply)) return reply;
            if (Stopwatch.GetElapsedTime(Interlocked.Read(ref lastSign)) > timeout) return Reply.End(Reply.Silent);
            arrived.Wait(500);
        }
    }

    private void Add(Reply reply) { lock (gate) replies.Enqueue(reply); arrived.Release(); }

    /// <summary>One line of the process's own protocol.</summary>
    internal void Read(string line)
    {
        Interlocked.Exchange(ref lastSign, Stopwatch.GetTimestamp());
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
                        partial = "";
                        var failed = all.TryGetProperty("is_error", out var bad) && bad.ValueKind == JsonValueKind.True;
                        Add(Reply.End(failed ? all.Text("result") ?? "request failed" : null));
                    }
                    ended = false;
                    break;
            }
        }
    }

    private void ReadEvent(JsonElement e)
    {
        var kind = e.Text("type");
        string At() => Since.Seconds(sent).ToString("0.00", CultureInfo.InvariantCulture) + "s";
        if (kind == "message_start") Timing += " started " + At();
        if (kind == "content_block_start" && e.TryGetProperty("content_block", out var block)) Timing += $", {block.Text("type")} {At()}";
        if (e.TryGetProperty("delta", out var delta))
        {
            if (delta.Text("type") == "text_delta")
            {
                partial += delta.Text("text");
                while (partial.IndexOf('\n') is var end and >= 0) { Flush(partial[..end]); partial = partial[(end + 1)..]; }
            }
            else if (delta.Text("stop_reason") is { } reason) stopReason = reason;
        }
        // After "tool_use" the CLI goes on with another message, so the reply is not over yet.
        else if (kind == "message_stop" && stopReason != "tool_use")
        {
            // The CLI's own "result" comes later; the reply is already complete here.
            Flush(partial);
            partial = "";
            ended = true;
            Add(Reply.End());
        }
    }

    private void Flush(string line)
    {
        var clean = line.Trim(' ', '\t', '\r');
        if (clean.Length > 0 && !clean.StartsWith("```", StringComparison.Ordinal)) Add(Reply.Of(clean));
    }
}

internal static class JsonReading
{
    public static string? Text(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
