using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Otag;

/// <summary>
/// The speech model in a process of its own, as on the Mac: a fault in native code, or in the driver of a graphics
/// card, then ends that process and not Otag. Sound goes through a pipe and is never written to disk.
/// </summary>
public sealed class WhisperProcess(Func<string, WhisperProcess.Start> start, Func<string> prompt) : IRecognizer, IDisposable
{
    /// <summary>What to run for a way of computing ("gpu" or "cpu").</summary>
    public sealed record Start(string File, IReadOnlyList<string> Arguments);

    private readonly SemaphoreSlim turn = new(1);
    private LineProcess? process;
    private TaskCompletionSource<string?> answer = new();
    private volatile bool isDisposed;
    private int failures;

    /// <summary>"gpu" or "cpu". A graphics card that failed is not tried again.</summary>
    public string Runtime { get; private set; } = "gpu";
    public Action<string> OnRuntimeFailed { get; set; } = _ => { };
    public bool IsReady { get; private set; }
    /// <summary>What it runs on and how long a short test took, for the log and the settings.</summary>
    public string About { get; private set; } = "";

    /// <summary>Starts it and waits until the model is loaded. False when speech cannot work.</summary>
    public async Task<bool> Begin(string runtime)
    {
        await turn.WaitAsync();
        try { Runtime = runtime; return await Launch(); }
        finally { turn.Release(); }
    }

    private async Task<bool> Launch()
    {
        while (!isDisposed)
        {
            IsReady = false;
            process?.Dispose();
            var waiting = answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                var (file, arguments) = start(Runtime);
                process = new LineProcess("speech", file, arguments, line => { if (line.StartsWith('{')) answer.TrySetResult(line); }, () => answer.TrySetResult(null));
                // Loading half a gigabyte from a slow disk, and a driver that builds its programs the first time, take a while.
                if (await Answer(waiting, 120) is { } ready && ready["ready"]?.GetValue<bool>() == true)
                {
                    About = ready["about"]?.GetValue<string>() ?? "";
                    Log.Write($"speech is ready: {About}");
                    return IsReady = true;
                }
            }
            catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Error("starting speech", error); }
            Log.Write($"speech did not start on the {Runtime}");
            if (Runtime == "cpu") return false;
            Runtime = "cpu";
            OnRuntimeFailed(Runtime);
        }
        return false;
    }

    public async Task<Heard?> Recognize(float[] sound)
    {
        if (sound.Length < Ear.Rate / 5) return null;
        await turn.WaitAsync();
        try
        {
            if (process is null || isDisposed) return null;
            var waiting = answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            process.Write(Convert.ToBase64String(MemoryMarshal.AsBytes(sound.AsSpan())));
            var reply = await Answer(waiting, 30);
            if (reply is null)
            {
                Log.Write("speech stopped answering; starting it again");
                if (++failures >= 3 && Runtime != "cpu") { Runtime = "cpu"; failures = 0; OnRuntimeFailed(Runtime); }
                await Launch();
                return null;
            }
            failures = 0;
            var text = reply["text"]?.GetValue<string>() ?? "";
            var sure = reply["sure"]?.GetValue<double>() ?? -9;
            var clean = SpeechText.Clean(new(text, sure), prompt());
            Log.Write(string.Create(CultureInfo.InvariantCulture, $"  speech {sound.Length / (double)Ear.Rate:0.0} s in {reply["seconds"]?.GetValue<double>() ?? 0:0.00} s, sure {sure:0.00}: {text}{(clean is null && text.Length > 0 ? " (dropped)" : "")}"));
            return clean;
        }
        finally { turn.Release(); }
    }

    private static async Task<JsonObject?> Answer(TaskCompletionSource<string?> waiting, double seconds)
    {
        var line = await Task.WhenAny(waiting.Task, Task.Delay(TimeSpan.FromSeconds(seconds))) == waiting.Task ? await waiting.Task : null;
        try { return line is null ? null : JsonNode.Parse(line) as JsonObject; } catch (JsonException) { return null; }
    }

    public void Dispose() { isDisposed = true; process?.Dispose(); }
}
