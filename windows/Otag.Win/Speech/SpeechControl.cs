using System.IO;
using System.Net.Http;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>
/// Everything between "no speech model yet" and "listening": the choice of a model, its download, and the process
/// that runs it. Main thread, except for <see cref="Recognize"/>.
/// </summary>
internal sealed class SpeechControl(IMain main, Settings settings, string folder) : IRecognizer, IDisposable
{
    private enum Stages { None, Downloading, Starting, Ready, Failed }

    private readonly string models = Path.Combine(folder, "Models");
    private readonly HttpClient client = new() { Timeout = Timeout.InfiniteTimeSpan };
    private Stages stage;
    private string problem = "";
    private CancellationTokenSource? download;
    private WhisperProcess? process;
    private int run;

    public event Action? Changed;
    /// <summary>Speech can be recognized from now on.</summary>
    public Action OnReady { get; set; } = () => { };
    public bool IsReady => stage == Stages.Ready;
    public bool IsDownloading => stage == Stages.Downloading;
    /// <summary>What was downloaded so far, 0 to 1.</summary>
    public double Progress { get; private set; }
    public string About => process is { IsReady: true } p ? p.About : "";

    public string State => stage switch
    {
        Stages.Downloading => L($"İniyor: %{(int)(Progress * 100)}", $"Downloading: {(int)(Progress * 100)}%"),
        Stages.Starting => L("Model yükleniyor", "Loading the model"),
        Stages.Ready => L("Hazır", "Ready"),
        Stages.Failed => problem,
        _ => L("Henüz model yok, bu yüzden Otag duyamıyor.", "There is no model yet, so Otag cannot hear."),
    };

    /// <summary>The model that was chosen and is there.</summary>
    private SpeechModel? Present => SpeechModel.Of(settings.Speech) is { } m && m.IsIn(models) ? m : null;
    public bool NeedsModel => Present is null;

    /// <summary>What whisper.cpp was built with. Windows itself does not have it.</summary>
    public static bool HasRuntime
    {
        get
        {
            var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            return ((string[])["msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll", "vcomp140.dll"]).All(f => File.Exists(Path.Combine(system, f)));
        }
    }

    public const string RuntimePage = "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist";

    /// <summary>Takes a model, and downloads it when it is not there. The official address and its size are shown before.</summary>
    public void Choose(SpeechModel model)
    {
        settings.Speech = model.Id;
        download?.Cancel();
        if (model.IsIn(models)) { Begin(); return; }
        var cancel = download = new CancellationTokenSource();
        Set(Stages.Downloading);
        Progress = 0;
        var last = -1;
        var progress = new Teller(bytes =>
        {
            var part = (int)(bytes * 1000 / model.Bytes);
            if (Interlocked.Exchange(ref last, part) != part) main.Post(() => { if (download == cancel) { Progress = part / 1000.0; Changed?.Invoke(); } });
        });
        Guard.Later("the download", async () =>
        {
            try
            {
                Log.Write($"downloading {model.Address}");
                // A full disk says so late and unclearly.
                if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace < model.Bytes * 1.2) throw new IOException(L("Diskte yeterli yer yok.", "There is not enough room on the disk."));
                await Task.Run(() => new Downloader(client).Get(model.Address, model.PathIn(models), model.Bytes, model.Sha256, progress, cancel.Token));
                main.Post(() => { if (download == cancel) { download = null; Begin(); } });
            }
            catch (Exception error)
            {
                if (cancel.IsCancellationRequested) return;
                Log.Error("the download", error);
                main.Post(() => { if (download == cancel) { download = null; Fail(L($"Model indirilemedi: {error.Message}", $"The model could not be downloaded: {error.Message}")); } });
            }
        });
    }

    private sealed class Teller(Action<long> report) : IProgress<long> { public void Report(long value) => report(value); }

    public void CancelDownload() { download?.Cancel(); download = null; if (IsDownloading) Set(Stages.None); }

    /// <summary>Loads the model for the language of now. Also when either has changed.</summary>
    public void Begin()
    {
        if (Present is not { } model) { if (!IsDownloading) Set(Stages.None); return; }
        var mine = ++run;
        process?.Dispose();
        Set(Stages.Starting);
        var language = settings.Language;
        var prompt = SpeechText.Prompt(language, OwnWords());
        var now = process = new WhisperProcess(runtime => SpeechServer.Start(model.PathIn(models), runtime, language, prompt), () => prompt)
        {
            OnRuntimeFailed = runtime => main.Post(() => settings.SpeechRuntime = runtime),
        };
        Guard.Later("starting speech", async () =>
        {
            var isReady = await now.Begin(settings.SpeechRuntime);
            main.Post(() =>
            {
                if (run != mine) return;
                if (isReady) { Set(Stages.Ready); OnReady(); }
                else Fail(HasRuntime ? L("Konuşma modeli başlamadı. Ayrıntı kayıt dosyasında.", "The speech model did not start. The log file has the details.")
                    : L("Microsoft Visual C++ çalışma dosyaları eksik. Kurduktan sonra Otag'ı yeniden aç.", "The Microsoft Visual C++ runtime is missing. Install it, then open Otag again."));
            });
        });
    }

    /// <summary>Names and terms it should spell right, one per line, in words.txt next to the memory.</summary>
    private string[] OwnWords() => Guard.Get<string[]>("reading words.txt", [], () => File.Exists(Path.Combine(folder, "words.txt")) ? File.ReadAllLines(Path.Combine(folder, "words.txt")) : []);

    private void Set(Stages to) { stage = to; Changed?.Invoke(); }
    private void Fail(string why) { problem = why; Set(Stages.Failed); }

    public Task<Heard?> Recognize(float[] sound) => process is { } p ? p.Recognize(sound) : Task.FromResult<Heard?>(null);

    public void Dispose() { run++; download?.Cancel(); process?.Dispose(); client.Dispose(); }
}
