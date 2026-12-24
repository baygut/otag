using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using global::Windows.Graphics.Imaging;
using global::Windows.Media.Capture;
using global::Windows.Media.Capture.Frames;
using global::Windows.Media.MediaProperties;
using global::Windows.Media.Ocr;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>The camera, through Windows' own frame reader, and Windows' own text recognition to count letters. Both work on the PC.</summary>
internal sealed class CameraDevice : ICameraDevice
{
    /// <summary>The live picture for the card: BGRA, width, height. Comes on another thread, about fifteen times a second.</summary>
    public Action<byte[], int, int>? OnPicture { get; set; }

    private MediaCapture? capture;
    private MediaFrameReader? reader;
    private int run;
    private readonly SemaphoreSlim turn = new(1);

    public async Task<string?> Start(Action<CameraFrame> onFrame, Action<string> onLost)
    {
        var mine = ++run;
        await turn.WaitAsync();
        try
        {
            await Release();
            if (run != mine) return null;
            var group = (await MediaFrameSourceGroup.FindAllAsync()).FirstOrDefault(g => g.SourceInfos.Any(IsColor));
            if (group is null) return L("Kamera bulamadım.", "I found no camera.");
            capture = new MediaCapture();
            try
            {
                await capture.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    SourceGroup = group, StreamingCaptureMode = StreamingCaptureMode.Video, MemoryPreference = MediaCaptureMemoryPreference.Cpu, SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                });
            }
            catch (UnauthorizedAccessException)
            {
                await Release();
                return L("Kamera izni yok. Ayarlar > Gizlilik ve güvenlik > Kamera bölümünden masaüstü uygulamalarına izin verebilirsin.", "No permission for the camera. You can allow desktop apps in Settings > Privacy & security > Camera.");
            }
            catch (Exception error)
            {
                Log.Error("opening the camera", error);
                await Release();
                return L("Kamera açılamadı, başka bir uygulama kullanıyor olabilir.", "The camera could not be opened. Another app may be using it.");
            }
            capture.Failed += (_, why) => { if (run == mine) onLost(L($"Kamera durdu: {why.Message}", $"The camera stopped: {why.Message}")); };
            var source = capture.FrameSources.Values.Where(s => IsColor(s.Info)).OrderBy(s => s.Info.MediaStreamType == MediaStreamType.VideoRecord ? 0 : 1).First();
            // The largest picture up to full HD that still moves.
            var format = source.SupportedFormats.Where(f => f.VideoFormat.Width <= 1920 && f.VideoFormat.Height <= 1080 && f.FrameRate.Denominator > 0 && f.FrameRate.Numerator / (double)f.FrameRate.Denominator >= 14)
                .OrderByDescending(f => f.VideoFormat.Width * f.VideoFormat.Height).ThenBy(f => f.FrameRate.Numerator / (double)f.FrameRate.Denominator).FirstOrDefault();
            if (format is not null) try { await source.SetFormatAsync(format); } catch (Exception error) { Log.Write($"camera keeps its own format: {error.Message}"); }
            reader = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            var last = 0L;
            reader.FrameArrived += (from, _) =>
            {
                // Fifteen pictures a second are enough to look and to be looked at.
                if (run != mine || Since.Seconds(last) < 0.06) return;
                last = System.Diagnostics.Stopwatch.GetTimestamp();
                Guard.Run("a camera picture", () => { using var frame = from.TryAcquireLatestFrame(); if (Read(frame) is var (pixels, w, h)) { OnPicture?.Invoke(pixels, w, h); onFrame(Frame(pixels, w, h)); } });
            };
            var status = await reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success) { await Release(); return L($"Kamera başlamadı ({status}).", $"The camera did not start ({status})."); }
            // Closed while it was opening.
            if (run != mine) await Release();
            Log.Write($"camera open: {group.DisplayName}, {format?.VideoFormat.Width}x{format?.VideoFormat.Height}");
            return null;
        }
        finally { turn.Release(); }
    }

    private static bool IsColor(MediaFrameSourceInfo info) => info.SourceKind == MediaFrameSourceKind.Color && info.MediaStreamType is MediaStreamType.VideoPreview or MediaStreamType.VideoRecord;

    private static (byte[], int, int)? Read(MediaFrameReference? frame)
    {
        using var raw = frame?.VideoMediaFrame?.SoftwareBitmap;
        if (raw is null) return null;
        var bitmap = raw.BitmapPixelFormat == BitmapPixelFormat.Bgra8 ? raw : SoftwareBitmap.Convert(raw, BitmapPixelFormat.Bgra8);
        try
        {
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyToBuffer(pixels.AsBuffer());
            return (pixels, bitmap.PixelWidth, bitmap.PixelHeight);
        }
        finally { if (!ReferenceEquals(bitmap, raw)) bitmap.Dispose(); }
    }

    private sealed record Pixels(byte[] Bgra);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CameraFrame, Pixels> sources = [];

    private CameraFrame Frame(byte[] bgra, int w, int h)
    {
        // Green carries most of the light, and is a copy away.
        var light = new byte[w * h];
        for (int i = 0, p = 1; i < light.Length; i++, p += 4) light[i] = bgra[p];
        var frame = new CameraFrame(light, w, h, w, () =>
        {
            var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bgra, w * 4);
            return ScreenPicture.Jpeg(picture, Math.Min(1, 1568.0 / Math.Max(w, h)), 82);
        });
        sources.Add(frame, new(bgra));
        return frame;
    }

    private static readonly Lazy<OcrEngine?> Reader = new(() => Guard.Get<OcrEngine?>("text recognition", null, () => OcrEngine.TryCreateFromUserProfileLanguages()));

    /// <summary>How many letters there are. The text itself is neither kept nor shown.</summary>
    public async Task<int> Letters(CameraFrame frame)
    {
        if (Reader.Value is not { } engine || !sources.TryGetValue(frame, out var source)) return 0;
        // Half the size is enough to see that there is text, and four times as quick.
        int step = frame.Width > 1000 ? 2 : 1, w = frame.Width / step, h = frame.Height / step;
        var small = source.Bgra;
        if (step == 2)
        {
            small = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++) Array.Copy(source.Bgra, (y * 2 * frame.Width + x * 2) * 4, small, (y * w + x) * 4, 4);
        }
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(small.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
        return (await engine.RecognizeAsync(bitmap)).Text.Count(char.IsLetter);
    }

    public void Stop()
    {
        run++;
        Guard.Later("closing the camera", async () => { await turn.WaitAsync(); try { await Release(); } finally { turn.Release(); } });
    }

    private async Task Release()
    {
        var (r, c) = (reader, capture);
        (reader, capture) = (null, null);
        if (r is not null) { try { await r.StopAsync(); } catch (Exception error) { Log.Write($"stopping the camera: {error.Message}"); } r.Dispose(); }
        if (c is not null) { c.Dispose(); Log.Write("camera closed"); }
    }
}
