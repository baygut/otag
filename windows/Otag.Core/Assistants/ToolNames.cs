using System.Text.Json;
using System.Text.RegularExpressions;
using static Otag.Texts;

namespace Otag;

/// <summary>
/// The names of tools, as Claude Code writes them: "Bash", or "mcp__Gmail__send_message" for a tool of a service. The
/// rule for what only reads, the approval card and the list of steps go by them, whichever assistant does the work.
/// </summary>
public static partial class ToolNames
{
    private static readonly HashSet<string> Reads = ["get", "list", "search", "read", "fetch", "find", "describe", "count", "status", "query", "show"];
    private static readonly HashSet<string> Writes =
    [
        "send", "post", "create", "update", "delete", "write", "append", "add", "remove", "move", "trash", "apply", "execute", "sql", "run", "deploy", "share",
        "reply", "forward", "label", "mark", "set", "edit", "generate", "start", "stop", "archive", "merge", "publish", "invite", "outbound", "call",
        "capture", "url", "keys", "secret", "secrets", "token", "link", "buy", "pay", "purchase", "transfer", "refund",
    ];

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")] private static partial Regex Hump();

    /// <summary>Only names that plainly read are let through; anything unknown asks.</summary>
    public static bool OnlyReads(string tool)
    {
        if (!tool.StartsWith("mcp__", StringComparison.Ordinal)) return tool is "WebSearch" or "ToolSearch" or "Skill";
        // "getThenSend" is as much three words as "get_then_send".
        var words = Hump().Replace(tool.Split("__")[^1], "_").ToLowerInvariant().Split(['_', '-', '.'], StringSplitOptions.RemoveEmptyEntries);
        return words.Any(Reads.Contains) && !words.Any(Writes.Contains);
    }

    public static string ServiceOf(string tool)
    {
        var parts = tool.Split("__");
        if (parts.Length < 3) return tool.StartsWith("Web", StringComparison.Ordinal) ? "Web" : L("Bu bilgisayar", "This PC");
        return parts[1].Replace("claude_ai_", "").Replace('_', ' ');
    }

    public static Approval Approval(string request, string tool, JsonElement input)
    {
        List<(string, string)> details = [];
        if (input.ValueKind == JsonValueKind.Object)
            foreach (var field in input.EnumerateObject().OrderBy(f => f.Name, StringComparer.Ordinal))
                details.Add((field.Name, field.Value.ValueKind == JsonValueKind.String ? field.Value.GetString()! : field.Value.GetRawText()));
        // A command is shown as what it is, not as the name of a tool.
        var action = tool switch { "Bash" or "PowerShell" => "command", "Edit" or "Write" => "change files", _ => tool.Split("__")[^1].Replace('_', ' ') };
        return new(request, ServiceOf(tool), action, details, input);
    }

    /// <summary>What it does now, in the user's words.</summary>
    public static string Describe(string tool) => tool switch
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
