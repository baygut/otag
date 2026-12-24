using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Otag;

/// <summary>
/// The log of this run, for finding faults from afar. It holds what was heard and done, so it stays on the PC
/// unless the user sends it.
/// </summary>
public static class Log
{
    private static readonly Lock Gate = new();
    private static StreamWriter? file;
    private const long Most = 20_000_000;
    private static long written;

    public static string? Path { get; private set; }
    /// <summary>For tests, and for a console.</summary>
    public static Action<string>? Also { get; set; }

    /// <summary>Starts a new log and keeps the one of the run before, which is the one that tells about a crash.</summary>
    public static void Open(string folder)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(folder);
            var path = System.IO.Path.Combine(folder, "otag.log");
            try { if (File.Exists(path)) File.Move(path, System.IO.Path.Combine(folder, "otag-previous.log"), true); }
            catch (IOException) { path = System.IO.Path.Combine(folder, $"otag-{Environment.ProcessId}.log"); }
            file = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
            Path = path;
        }
    }

    public static void Write(string line)
    {
        var full = DateTime.Now.ToString("HH:mm:ss.fff ", CultureInfo.InvariantCulture) + line;
        lock (Gate)
        {
            Also?.Invoke(full);
            if (file is null || (written += full.Length) > Most) return;
            try { file.WriteLine(full); } catch (IOException) { file = null; }
        }
    }

    public static void Error(string what, Exception error) => Write($"ERROR in {what}: {error}");
}

/// <summary>Keeps a fault in one feature from taking the app down.</summary>
public static class Guard
{
    /// <summary>A feature failed. The app may tell the user; the log has the details.</summary>
    public static event Action<string>? Failed;

    public static bool Run(string feature, Action action)
    {
        try { action(); return true; }
        catch (Exception error) { Report(feature, error); return false; }
    }

    public static T Get<T>(string feature, T otherwise, Func<T> action)
    {
        try { return action(); }
        catch (Exception error) { Report(feature, error); return otherwise; }
    }

    /// <summary>For work that nobody waits for.</summary>
    public static async void Later(string feature, Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) { Report(feature, error); }
    }

    private static void Report(string feature, Exception error)
    {
        Log.Error(feature, error);
        try { Failed?.Invoke(feature); } catch (Exception second) { Log.Error("telling about a fault", second); }
    }
}

public static class Since
{
    public static double Seconds(long start) => Stopwatch.GetElapsedTime(start).TotalSeconds;
}
