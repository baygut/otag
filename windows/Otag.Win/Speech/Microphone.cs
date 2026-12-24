using System.Runtime.InteropServices;
using global::Windows.Foundation;
using global::Windows.Media;
using global::Windows.Media.Audio;
using global::Windows.Media.Capture;
using global::Windows.Media.Devices;
using global::Windows.Media.MediaProperties;
using global::Windows.Media.Render;
using WinRT;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>
/// The microphone, through Windows' audio graph. Opened as a call ("communications"), so that Windows and the driver
/// take the speakers' sound out of it where they can. Closing it disposes of everything: Windows then shows no
/// microphone in use, and other sounds are as before.
/// </summary>
internal sealed class Microphone(Func<bool> cancelsEcho) : IMicrophone
{
    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IMemoryBufferByteAccess { void GetBuffer(out byte* buffer, out uint capacity); }

    /// <summary>40 ms: long enough to tell a voice from a rustle.</summary>
    private const int Block = 640;

    private AudioGraph? graph;
    private AudioDeviceInputNode? input;
    private AudioFrameOutputNode? output;
    private Action<string>? lost;
    private TypedEventHandler<object, DefaultAudioCaptureDeviceChangedEventArgs>? changed;
    private int run;

    public async Task Open(Action<float[]> onSound, Action<string> onLost, CancellationToken cancel)
    {
        await Close();
        var mine = ++run;
        lost = onLost;
        var format = AudioEncodingProperties.CreatePcm(48000, 1, 32);
        format.Subtype = MediaEncodingSubtypes.Float;
        var made = await AudioGraph.CreateAsync(new AudioGraphSettings(AudioRenderCategory.Speech) { EncodingProperties = format });
        if (made.Status != AudioGraphCreationStatus.Success) throw new InvalidOperationException(L($"ses sistemi açılamadı ({made.Status})", $"the sound system could not be opened ({made.Status})"));
        graph = made.Graph;
        var device = await graph.CreateDeviceInputNodeAsync(cancelsEcho() ? MediaCategory.Communications : MediaCategory.Speech);
        if (device.Status != AudioDeviceNodeCreationStatus.Success)
        {
            await Close();
            throw new InvalidOperationException(device.Status switch
            {
                AudioDeviceNodeCreationStatus.AccessDenied => L("mikrofon izni yok (Ayarlar > Gizlilik ve güvenlik > Mikrofon > Masaüstü uygulamalarının erişimi)", "no permission for the microphone (Settings > Privacy & security > Microphone > Let desktop apps access)"),
                AudioDeviceNodeCreationStatus.DeviceNotAvailable => L("mikrofon bulunamadı", "no microphone found"),
                _ => L($"mikrofon açılamadı ({device.Status})", $"the microphone could not be opened ({device.Status})"),
            });
        }
        cancel.ThrowIfCancellationRequested();
        input = device.DeviceInputNode;
        output = graph.CreateFrameOutputNode(format);
        input.AddOutgoingConnection(output);
        var properties = output.EncodingProperties;
        var maker = new Resampler((int)properties.SampleRate, (int)properties.ChannelCount);
        List<float> waiting = [];
        var isBroken = false;
        graph.QuantumStarted += (_, _) =>
        {
            // On a thread of Windows' own, a hundred times a second.
            if (run != mine || isBroken) return;
            if (!Guard.Run("reading the microphone", () =>
            {
                waiting.AddRange(Read(maker));
                while (waiting.Count >= Block) { onSound([.. waiting[..Block]]); waiting.RemoveRange(0, Block); }
            })) isBroken = true;
        };
        graph.UnrecoverableErrorOccurred += (_, why) => { if (run == mine) lost?.Invoke($"{why.Error}"); };
        changed = (_, why) => { if (run == mine && why.Role == AudioDeviceRole.Default) lost?.Invoke("another microphone was chosen"); };
        MediaDevice.DefaultAudioCaptureDeviceChanged += changed;
        graph.Start();
        Log.Write($"microphone open: {input.Device?.Name}, {properties.SampleRate} Hz, {properties.ChannelCount} channel(s), {(cancelsEcho() ? "as a call" : "for speech")}");
    }

    private unsafe float[] Read(Resampler maker)
    {
        using var frame = output!.GetFrame();
        using var buffer = frame.LockBuffer(AudioBufferAccessMode.Read);
        using var reference = buffer.CreateReference();
        reference.As<IMemoryBufferByteAccess>().GetBuffer(out var bytes, out _);
        // The capacity may be more than what was filled.
        return maker.Convert(new ReadOnlySpan<float>(bytes, (int)(buffer.Length / sizeof(float))));
    }

    public Task Close()
    {
        run++;
        if (changed is not null) MediaDevice.DefaultAudioCaptureDeviceChanged -= changed;
        changed = null;
        var (g, i, o) = (graph, input, output);
        (graph, input, output) = (null, null, null);
        if (g is null) return Task.CompletedTask;
        // Taking a graph apart from its own thread would wait for itself.
        return Task.Run(() => Guard.Run("closing the microphone", () => { g.Stop(); i?.Dispose(); o?.Dispose(); g.Dispose(); Log.Write("microphone closed"); }));
    }
}
