using System.Net;
using System.Security.Cryptography;

namespace Otag.Tests;

public class HearingTests
{
    private const int Block = 640; // 40 ms

    private static IEnumerable<float[]> Sound(double seconds, double loud, int seed = 1)
    {
        var random = new Random(seed);
        for (var i = 0; i < seconds * Ear.Rate / Block; i++) yield return [.. Enumerable.Range(0, Block).Select(_ => (float)((random.NextDouble() * 2 - 1) * loud))];
    }

    private static List<Ear.Signs> Hear(Ear ear, params (double Seconds, double Loud)[] parts) =>
        [.. parts.SelectMany(p => Sound(p.Seconds, p.Loud)).Select(s => { var sign = ear.Take(s); if (sign == Ear.Signs.Over) ear.Clear(); return sign; }).Where(s => s != Ear.Signs.None)];

    [Fact]
    public void ASentenceBeginsDipsAndEnds() =>
        Assert.Equal([Ear.Signs.Began, Ear.Signs.Dip, Ear.Signs.Over], Hear(new Ear(), (1, 0.001), (0.9, 0.2), (1.2, 0.001)));

    [Fact]
    public void AShortPauseDoesNotEndALongSentence() =>
        Assert.Equal([Ear.Signs.Began, Ear.Signs.Dip, Ear.Signs.Dip, Ear.Signs.Over], Hear(new Ear(), (1, 0.001), (2, 0.2), (1.0, 0.001), (1, 0.2), (1.6, 0.001)));

    [Fact]
    public void AClickIsNoSentence() => Assert.Equal([Ear.Signs.Began, Ear.Signs.Nothing], Hear(new Ear(), (1, 0.001), (0.04, 0.3), (2, 0.001)));

    [Fact]
    public void ALoneDurIsKnownQuicklyWhileThePageFlows()
    {
        var ear = new Ear { IsHurried = true };
        Hear(ear, (1, 0.001));
        foreach (var s in Sound(0.25, 0.2)) ear.Take(s);
        var after = Sound(1, 0.001).TakeWhile(s => ear.Take(s) != Ear.Signs.Over).Count() * 0.04;
        Assert.InRange(after, 0.2, 0.4);
    }

    [Fact]
    public void ASteadyFanIsNotAVoice()
    {
        var ear = new Ear();
        Hear(ear, (40, 0.02));
        ear.Clear();
        Assert.DoesNotContain(Ear.Signs.Began, Hear(ear, (5, 0.02)));
        Assert.Contains(Ear.Signs.Began, Hear(ear, (0.5, 0.3)));
    }

    [Fact]
    public void LongSpeechIsLookedAtOnTheWay() => Assert.Equal(2, Hear(new Ear(), (1, 0.001), (10, 0.2)).Count(s => s == Ear.Signs.Long));

    [Fact]
    public void TheSentenceHoldsItsBeginning()
    {
        var ear = new Ear();
        foreach (var s in Sound(2, 0.001).Concat(Sound(1, 0.2))) ear.Take(s);
        Assert.InRange(ear.Sentence().Length / (double)Ear.Rate, 1.3, 1.5);
        ear.Clear();
        Assert.Empty(ear.Sentence());
    }

    [Theory, InlineData(48000, 2), InlineData(44100, 1), InlineData(16000, 1), InlineData(8000, 1)]
    public void EveryRateBecomesTheSameTone(int rate, int channels)
    {
        var maker = new Resampler(rate, channels);
        List<float> all = [];
        var n = 0;
        for (var block = 0; block < 100; block++)
        {
            var part = new float[rate / 100 * channels];
            for (var i = 0; i < part.Length / channels; i++, n++) for (var c = 0; c < channels; c++) part[i * channels + c] = MathF.Sin(2 * MathF.PI * 440 * n / rate);
            all.AddRange(maker.Convert(part));
        }
        Assert.InRange(all.Count, 15900, 16001);
        var crossings = all.Zip(all.Skip(1)).Count(p => p.First < 0 && p.Second >= 0);
        Assert.InRange(crossings, 435, 441);
        Assert.InRange(all.Max(), 0.9, 1.01);
    }

    [Fact]
    public void TonesTellLowFromHigh()
    {
        static float[] Tone(double hz) => [.. Enumerable.Range(0, Block).Select(i => (float)(0.3 * Math.Sin(2 * Math.PI * hz * i / Ear.Rate)))];
        var tones = new Tones();
        var (level, low) = tones.Measure(Tone(150));
        Assert.InRange(level, 0.8, 1);
        Assert.Equal(0, Array.IndexOf(low, low.Max()));
        Assert.Equal(3, Array.IndexOf(tones.Measure(Tone(2000)).Bands, tones.Measure(Tone(2000)).Bands.Max()));
        Assert.Equal(0, tones.Measure(new float[Block]).Level);
    }

    [Theory]
    [InlineData("Teams'i aç", -0.2, "Teams'i aç")]
    [InlineData("İzlediğiniz için teşekkür ederim.", -0.1, null)]
    [InlineData("[Müzik]", -0.1, null)]
    [InlineData("Спасибо", -0.1, null)]
    [InlineData("...", -0.1, null)]
    [InlineData("mırıltı", -1.4, null)]
    [InlineData("evet evet evet evet evet evet evet evet evet evet evet evet", -0.1, null)]
    [InlineData("Claude'u aç. Biraz aşağı in, yukarı çık. Yeni bir tab'da aç.", -0.1, null)]
    [InlineData("Claude'u aç", -0.1, "Claude'u aç")]
    public void InventedTextIsDropped(string text, double sure, string? expected) =>
        Assert.Equal(expected, SpeechText.Clean(new(text, sure), SpeechText.Prompt("tr", ["Otag"]))?.Text);

    // MARK: The listener

    private sealed class Mic : IMicrophone
    {
        public Action<float[]>? Say { get; private set; }
        public bool IsOpen { get; private set; }
        public Action<string>? Lost { get; private set; }
        public Task Open(Action<float[]> onSound, Action<string> onLost, CancellationToken cancel) { (Say, Lost, IsOpen) = (onSound, onLost, true); return Task.CompletedTask; }
        public Task Close() { (IsOpen, Say) = (false, null); return Task.CompletedTask; }
    }

    private sealed class Script(params string?[] texts) : IRecognizer
    {
        private int next;
        public int Asked => next;
        public Task<Heard?> Recognize(float[] sound) { var i = Interlocked.Increment(ref next) - 1; return Task.FromResult(i < texts.Length && texts[i] is { } t ? new Heard(t, -0.1) : null); }
    }

    private static void Play(Mic mic, params (double Seconds, double Loud)[] parts) { foreach (var s in parts.SelectMany(p => Sound(p.Seconds, p.Loud))) mic.Say?.Invoke(s); }

    [Fact]
    public async Task HandsOverASentenceOnceAndUsesTheEarlyResult()
    {
        var (mic, script, heard, partly) = (new Mic(), new Script("Teams'i aç"), new List<Listener.Utterance>(), new List<string>());
        using var listener = new Listener(mic, script) { OnUtterance = heard.Add, OnPartial = partly.Add };
        await listener.SetMuted(false);
        Play(mic, (0.5, 0.001), (1, 0.2), (0.6, 0.001));
        Here.Until(() => partly.Count == 1, "the early text");
        Play(mic, (1, 0.001));
        Here.Until(() => heard.Count == 1, "the sentence");
        Assert.Equal("Teams'i aç", heard[0].Text);
        Assert.Equal(1, script.Asked);
        Assert.InRange(heard[0].Seconds, 0.9, 1.1);
    }

    [Fact]
    public async Task PausingClosesTheMicrophone()
    {
        var mic = new Mic();
        using var listener = new Listener(mic, new Script());
        Assert.True(listener.IsMuted);
        await listener.SetMuted(false);
        Assert.True(mic.IsOpen);
        await listener.SetMuted(true);
        Assert.False(mic.IsOpen);
        await listener.SetMuted(false);
        Assert.True(mic.IsOpen);
    }

    [Fact]
    public async Task AnUrgentWordDoesNotWaitForThePause()
    {
        var (mic, heard) = (new Mic(), new List<Listener.Utterance>());
        using var listener = new Listener(mic, new Script("dur", "dur")) { OnUtterance = heard.Add, Urgent = w => Spoken.IsStop(w) ? w : null };
        await listener.SetMuted(false);
        Play(mic, (0.5, 0.001), (0.3, 0.2), (0.4, 0.001));
        Here.Until(() => heard.Count == 1, "the stop");
        Play(mic, (1.5, 0.001));
        await Task.Delay(100);
        Assert.Single(heard);
    }

    [Fact]
    public async Task ALostMicrophoneIsOpenedAgain()
    {
        var mic = new Mic();
        using var listener = new Listener(mic, new Script());
        await listener.SetMuted(false);
        mic.Lost!("unplugged");
        Here.Until(() => !mic.IsOpen, "closing");
        Here.Until(() => mic.IsOpen, "opening again");
    }

    // MARK: The process that runs the model

    /// <summary>Stands in for the speech process: talks nonsense first, dies on the graphics card, and answers on the CPU.</summary>
    private const string Server = """
        import sys, json, base64, struct
        if sys.argv[1] == "gpu": sys.exit(3)
        print("ggml: some library talks here", flush=True)
        print(json.dumps({"ready": True, "about": "test"}), flush=True)
        for n, line in enumerate(sys.stdin):
            if n == 1: sys.exit(1)
            sound = base64.b64decode(line)
            print(json.dumps({"text": "Işığı aç %d" % (len(sound) // 4), "sure": -0.1, "seconds": 0.01}, ensure_ascii=False).encode().decode("utf-8"), flush=True)
        """;

    [Fact]
    public async Task SpeechFallsBackToTheCpuAndComesBackAfterAFault()
    {
        var script = Path.Combine(Here.Folder(), "server.py");
        File.WriteAllText(script, Server);
        if (await LineProcess.Output("python3", ["-c", "print(1)"], TimeSpan.FromSeconds(20)) is not { Length: > 0 }) return; // No Python here.
        List<string> failed = [];
        using var speech = new WhisperProcess(runtime => new("python3", ["-I", "-X", "utf8", script, runtime]), () => "") { OnRuntimeFailed = failed.Add };
        Assert.True(await speech.Begin("gpu"));
        Assert.Equal(["cpu"], failed);
        Assert.Equal("test", speech.About);
        Assert.Equal("Işığı aç 16000", (await speech.Recognize(new float[16000]))!.Text);
        Assert.Null(await speech.Recognize(new float[16000])); // It died; it is started again meanwhile.
        Assert.Equal("Işığı aç 8000", (await speech.Recognize(new float[8000]))!.Text);
        Assert.Null(await speech.Recognize(new float[100]));
    }

    // MARK: The model

    [Fact]
    public async Task DownloadsGoOnAndAreChecked()
    {
        var data = new byte[300_000];
        new Random(3).NextBytes(data);
        var sha = Convert.ToHexStringLower(SHA256.HashData(data));
        var calls = new List<string?>();
        using var client = new HttpClient(new Handler(request =>
        {
            calls.Add(request.Headers.Range?.ToString());
            var from = (int)(request.Headers.Range?.Ranges.First().From ?? 0);
            // The first answer breaks off in the middle.
            var part = calls.Count == 1 ? data[..100_000] : data[from..];
            return new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(part) };
        }));
        var file = Path.Combine(Here.Folder(), "Models", "m.bin");
        await new Downloader(client).Get("https://example.com/m", file, data.Length, sha, null, default);
        Assert.Equal(data, File.ReadAllBytes(file));
        Assert.Equal([null, "bytes=100000-"], calls);
        await Assert.ThrowsAsync<InvalidDataException>(() => new Downloader(client).Get("https://example.com/m", file + "2", data.Length, new string('0', 64), null, default));
        Assert.False(File.Exists(file + "2"));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(answer(request));
    }
}
