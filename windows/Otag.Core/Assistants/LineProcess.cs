using System.Diagnostics;
using System.Text;

namespace Otag;

/// <summary>A program that is talked to in lines of JSON, in both directions.</summary>
public sealed class LineProcess : IDisposable
{
    // Without a byte order mark: the program would take it for a part of the first line.
    public static readonly UTF8Encoding Utf8 = new(false);
    private readonly Process process = new();
    private readonly Lock gate = new();
    private readonly string name;
    private volatile bool stopped;

    /// <param name="onLine">Each line it writes, on a thread of its own.</param>
    /// <param name="onEnd">It ended by itself. Not called after <see cref="Stop"/>.</param>
    public LineProcess(string name, string file, IEnumerable<string> arguments, Action<string> onLine, Action onEnd, IEnumerable<(string, string)>? environment = null)
    {
        this.name = name;
        var start = Quiet(file, arguments);
        start.RedirectStandardInput = true;
        start.StandardInputEncoding = Utf8;
        foreach (var (key, value) in environment ?? []) start.Environment[key] = value;
        process.StartInfo = start;
        process.Start();
        new Thread(() =>
        {
            try
            {
                while (process.StandardOutput.ReadLine() is { } line)
                    if (!stopped) Guard.Run(name, () => onLine(line));
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
            if (!stopped) Guard.Run(name, onEnd);
        }) { IsBackground = true, Name = name }.Start();
        new Thread(() =>
        {
            try { while (process.StandardError.ReadLine() is { } line) Log.Write($"{name} says: {line.Cut(400)}"); }
            catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
        }) { IsBackground = true, Name = name + " errors" }.Start();
    }

    /// <summary>A program without a window, read as UTF-8, in a folder that belongs to no project.</summary>
    public static ProcessStartInfo Quiet(string file, IEnumerable<string> arguments)
    {
        // Each argument on its own: quoting a command line by hand goes wrong with empty ones and quotes.
        var start = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Utf8, StandardErrorEncoding = Utf8, WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    public void Write(string line)
    {
        lock (gate)
        {
            try { process.StandardInput.Write(line + "\n"); process.StandardInput.Flush(); }
            catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { Log.Write($"{name} takes no input: {error.Message}"); }
        }
    }

    public void Stop()
    {
        if (stopped) return;
        stopped = true;
        try { process.Kill(entireProcessTree: true); }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or AggregateException) { }
    }

    public void Dispose() { Stop(); process.Dispose(); }

    /// <summary>Runs a program to its end and gives back what it wrote, or null when it could not run or took too long.</summary>
    public static async Task<string?> Output(string file, IEnumerable<string> arguments, TimeSpan patience, CancellationToken cancel = default)
    {
        using var process = new Process { StartInfo = Quiet(file, arguments) };
        try
        {
            if (!process.Start()) return null;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(patience);
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            var text = await process.StandardOutput.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            await errors;
            return text;
        }
        catch (Exception error) when (error is OperationCanceledException or System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Log.Write($"{Path.GetFileName(file)} did not answer: {error.Message}");
            try { process.Kill(true); } catch (Exception) { /* It never ran, or has ended. */ }
            return null;
        }
    }
}
