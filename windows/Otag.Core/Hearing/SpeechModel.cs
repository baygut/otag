using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Otag;

/// <summary>
/// A speech model that can be downloaded: the open Whisper models in the form whisper.cpp reads, from its author's own
/// page. The address names one revision and the hash was taken from that page, so nothing else can slip in.
/// </summary>
public sealed record SpeechModel(string Id, string File, long Bytes, string Sha256, Func<string> Name, Func<string> About)
{
    private const string Source = "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/";
    public string Address => Source + File;
    public int Megabytes => (int)Math.Round(Bytes / 1e6);

    public static readonly SpeechModel Small = new("small", "ggml-small-q5_1.bin", 190_085_487, "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb",
        () => Texts.L("Hızlı", "Quick"), () => Texts.L("Her bilgisayarda çalışır. İngilizce terimlerde daha çok yanılır.", "Runs on any PC. Errs more on English terms inside Turkish."));
    public static readonly SpeechModel Turbo = new("turbo", "ggml-large-v3-turbo-q5_0.bin", 574_041_195, "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2",
        () => Texts.L("Doğru", "Accurate"), () => Texts.L("Türkçe içindeki İngilizce terimleri çok daha iyi anlar. Ekran kartı olmayan bilgisayarda yavaştır.", "Understands English terms inside Turkish far better. Slow on a PC without a graphics card."));

    public static readonly IReadOnlyList<SpeechModel> All = [Small, Turbo];
    public static SpeechModel? Of(string? id) => All.FirstOrDefault(m => m.Id == id);

    public string PathIn(string folder) => Path.Combine(folder, File);
    /// <summary>A finished file always has this size; a part of one has another name.</summary>
    public bool IsIn(string folder) => new FileInfo(PathIn(folder)) is { Exists: true } f && f.Length == Bytes;
}

public sealed class Downloader(HttpClient client)
{
    /// <summary>
    /// Downloads a file, goes on where an earlier try stopped, and keeps it only when its hash is right.
    /// </summary>
    /// <param name="progress">How many bytes are there.</param>
    public async Task Get(string address, string file, long bytes, string sha256, IProgress<long>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var part = file + ".part";
        for (var tries = 1; ; tries++)
        {
            try { await Fetch(address, part, bytes, progress, cancel); break; }
            catch (Exception error) when (tries < 5 && !cancel.IsCancellationRequested && error is HttpRequestException or IOException or TaskCanceledException && !cancel.IsCancellationRequested)
            {
                Log.Write($"download interrupted, trying again: {error.Message}");
                await Task.Delay(TimeSpan.FromSeconds(tries), cancel);
            }
        }
        string hash;
        await using (var stream = File.OpenRead(part)) hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancel));
        if (hash != sha256)
        {
            File.Delete(part);
            throw new InvalidDataException(Texts.L("İnen dosya bozuk çıktı. Tekrar dene.", "The downloaded file is damaged. Please try again."));
        }
        File.Move(part, file, true);
    }

    private async Task Fetch(string address, string part, long bytes, IProgress<long>? progress, CancellationToken cancel)
    {
        var there = new FileInfo(part) is { Exists: true } old ? old.Length : 0;
        if (there > bytes) { File.Delete(part); there = 0; }
        if (there == bytes) return;
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        if (there > 0) request.Headers.Range = new RangeHeaderValue(there, null);
        using var answer = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        answer.EnsureSuccessStatusCode();
        // A server that does not know ranges sends all of it again.
        if (answer.StatusCode != HttpStatusCode.PartialContent) there = 0;
        await using var from = await answer.Content.ReadAsStreamAsync(cancel);
        await using var to = new FileStream(part, there == 0 ? FileMode.Create : FileMode.Append, FileAccess.Write);
        var buffer = new byte[1 << 17];
        progress?.Report(there);
        while (true)
        {
            // A connection that is open but silent must not hang the first start.
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            patience.CancelAfter(TimeSpan.FromSeconds(30));
            var n = await from.ReadAsync(buffer, patience.Token);
            if (n == 0) break;
            await to.WriteAsync(buffer.AsMemory(0, n), cancel);
            progress?.Report(there += n);
        }
        if (there != bytes) throw new IOException($"got {there} of {bytes} bytes");
    }
}
