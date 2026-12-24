namespace Otag.Codex;

/// <summary>
/// Finds the real program of Codex. The npm package puts a script (codex.cmd) on the PATH, which starts Node, which
/// starts the program. Otag starts the program itself: a script needs a shell, and Node may not be on Otag's PATH.
/// </summary>
public static class CodexFinder
{
    public static string? Find() => Find(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows(), File.Exists);

    internal static string? Find(Func<string, string?> variable, bool isWindows, Func<string, bool> exists)
    {
        // For tests, and for an unusual place.
        if (variable("OTAG_CODEX") is { Length: > 0 } own) return exists(own) ? own : null;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = (variable("PATH") ?? "").Split(isWindows ? ';' : ':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(f => f.Trim('"')).ToList();
        if (isWindows)
        {
            // A PATH that was changed a minute ago is not known to an app that Windows has started.
            if (variable("LOCALAPPDATA") is { } local) folders.InsertRange(0, [Join(local, "Programs", "OpenAI", "Codex", "bin"), Join(local, "Microsoft", "WinGet", "Links")]);
            if (variable("APPDATA") is { } roaming) folders.Add(Join(roaming, "npm"));
        }
        else folders.Insert(0, Path.Combine(home, ".local", "bin"));
        string Join(params string[] parts) => string.Join(isWindows ? '\\' : '/', parts);
        foreach (var folder in folders)
        {
            var program = Join(folder, isWindows ? "codex.exe" : "codex");
            if (exists(program)) return program;
            if (isWindows && exists(Join(folder, "codex.cmd")) && Inside(Join(folder, "node_modules")).FirstOrDefault(exists) is { } real) return real;
        }
        return null;

        // npm keeps the program for each kind of PC in a package of its own, inside the main one or next to it.
        IEnumerable<string> Inside(string modules)
        {
            foreach (var (package, triple) in ((string, string)[])[("codex-win32-x64", "x86_64-pc-windows-msvc"), ("codex-win32-arm64", "aarch64-pc-windows-msvc")])
            {
                yield return Join(modules, "@openai", "codex", "node_modules", "@openai", package, "vendor", triple, "bin", "codex.exe");
                yield return Join(modules, "@openai", package, "vendor", triple, "bin", "codex.exe");
                yield return Join(modules, "@openai", "codex", "vendor", triple, "bin", "codex.exe");
            }
        }
    }
}
