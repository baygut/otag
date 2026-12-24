using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace Otag.Win;

/// <summary>
/// The other end of <see cref="WhisperProcess"/>: this program, started again with --speech. Loads the model, reads one
/// line of base64 (16 kHz floats) for each request and writes one line of JSON back.
/// </summary>
internal static class SpeechServer
{
    public const string Argument = "--speech";

    public static WhisperProcess.Start Start(string model, string runtime, string language, string prompt) =>
        new(Environment.ProcessPath!, [Argument, model, runtime, language, prompt]);

    public static int Run(string[] arguments)
    {
        var (model, runtime, language, prompt) = (arguments[1], arguments[2], arguments[3], arguments[4]);
        using var reader = new StreamReader(Console.OpenStandardInput(), LineProcess.Utf8);
        using var writer = new StreamWriter(Console.OpenStandardOutput(), LineProcess.Utf8) { AutoFlush = true };
        void Say(JsonObject o) => writer.Write(o.ToJsonString() + "\n");
        try
        {
            RuntimeOptions.RuntimeLibraryOrder = runtime == "gpu" ? [RuntimeLibrary.Vulkan] : [RuntimeLibrary.Cpu, RuntimeLibrary.CpuNoAvx];
            using var factory = WhisperFactory.FromPath(model, new WhisperFactoryOptions { UseGpu = runtime == "gpu" });
            // Half the cores: the rest of the PC goes on while somebody speaks.
            using var processor = factory.CreateBuilder().WithLanguage(language).WithPrompt(prompt).WithNoContext().WithTemperature(0).WithTemperatureInc(0).WithProbabilities()
                .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 2, 8)).Build();
            // The first run is slow on a graphics card, which then builds its programs.
            Read(processor, new float[Ear.Rate]);
            var start = Stopwatch.GetTimestamp();
            Read(processor, new float[Ear.Rate]);
            var about = FormattableString.Invariant($"{Path.GetFileName(model)} on {RuntimeOptions.LoadedLibrary}, {Since.Seconds(start):0.00} s for a short sentence");
            Say(new() { ["ready"] = true, ["about"] = about });
            while (reader.ReadLine() is { } line)
            {
                try
                {
                    var bytes = Convert.FromBase64String(line);
                    start = Stopwatch.GetTimestamp();
                    var (text, sure) = Read(processor, MemoryMarshal.Cast<byte, float>(bytes).ToArray());
                    Say(new() { ["text"] = text, ["sure"] = Math.Round(sure, 2), ["seconds"] = Math.Round(Since.Seconds(start), 3) });
                }
                catch (Exception error) when (error is FormatException or InvalidOperationException) { Say(new() { ["text"] = "", ["error"] = error.Message }); }
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.ToString());
            Say(new() { ["ready"] = false, ["error"] = error.Message });
            return 1;
        }
    }

    /// <summary>The text, and the mean of the logarithms of its tokens' probabilities: 0 is certain.</summary>
    private static (string Text, double Sure) Read(WhisperProcessor processor, float[] sound)
    {
        // The model expects at least a second.
        if (sound.Length < Ear.Rate * 11 / 10) Array.Resize(ref sound, Ear.Rate * 11 / 10);
        return Task.Run(async () =>
        {
            var text = "";
            double sum = 0;
            var count = 0;
            await foreach (var segment in processor.ProcessAsync(sound))
            {
                text += segment.Text;
                foreach (var token in segment.Tokens)
                {
                    // "[_BEG_]" and its like say nothing about the words.
                    if (token.Text is not { Length: > 0 } piece || piece.StartsWith("[_", StringComparison.Ordinal) || piece.StartsWith("<|", StringComparison.Ordinal)) continue;
                    sum += Math.Log(Math.Max(token.Probability, 1e-6));
                    count++;
                }
            }
            return (text.Trim(), count == 0 ? -9 : sum / count);
        }).GetAwaiter().GetResult();
    }
}
