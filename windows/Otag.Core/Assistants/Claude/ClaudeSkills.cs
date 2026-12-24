using System.Diagnostics;

namespace Otag.Claude;

/// <summary>
/// The skills in the user's Claude folder. They are linked, not copied, so a skill added or changed there is there
/// for the next job too. Only the skills come along: no settings, hooks or permissions.
/// </summary>
public sealed class ClaudeSkills(string folder, string? source = null)
{
    private readonly string source = source ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "skills");

    /// <summary>A plugin folder for Claude Code whose skills are a link to the real folder.</summary>
    public string? Plugin()
    {
        if (!Directory.Exists(source)) return null;
        var place = Path.Combine(folder, "Skills");
        var link = Path.Combine(place, "skills");
        try
        {
            Directory.CreateDirectory(Path.Combine(place, ".claude-plugin"));
            File.WriteAllText(Path.Combine(place, ".claude-plugin", "plugin.json"), """{"name":"my","version":"1.0.0","description":"The user's own skills"}""");
            var now = new DirectoryInfo(link);
            // Comparing the place as well: the user's folder may have moved.
            if (now.Exists && now.LinkTarget?.TrimEnd('\\', '/') != source) now.Delete();
            if (!Directory.Exists(link)) Link(link, source);
            return Directory.Exists(link) ? place : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Log.Error("linking the skills", error); return null; }
    }

    private static void Link(string link, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(link, target); return; }
        // A symbolic link needs special rights on Windows, a junction does not. .NET has no call for one.
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /s /c \"mklink /J \"{link}\" \"{target}\"\"") { UseShellExecute = false, CreateNoWindow = true });
        process?.WaitForExit(5000);
    }

    public IReadOnlyList<Skill> All()
    {
        if (!Directory.Exists(source)) return [];
        var all = new List<Skill>();
        foreach (var file in Directory.EnumerateDirectories(source).Order(StringComparer.Ordinal).Select(d => Path.Combine(d, "SKILL.md")).Where(File.Exists))
        {
            try
            {
                var line = File.ReadLines(file).Take(60).FirstOrDefault(l => l.StartsWith("description:", StringComparison.Ordinal)) ?? "";
                all.Add(new(Path.GetFileName(Path.GetDirectoryName(file))!, line.Length > 12 ? line[12..].Trim(' ', '"', '\'', '>', '|').Cut(110) : ""));
            }
            catch (IOException) { }
        }
        return all;
    }

    /// <summary>Whether a file belongs to one of the skills, which a job may read without asking.</summary>
    public bool Contains(string path)
    {
        if (path.Length == 0) return false;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var linked = Path.Combine(folder, "Skills", "skills");
        var full = Path.GetFullPath(path);
        return full.StartsWith(source + Path.DirectorySeparatorChar, comparison) || full.StartsWith(linked + Path.DirectorySeparatorChar, comparison);
    }
}
