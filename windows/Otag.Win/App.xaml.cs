using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
namespace Otag.Win;
public partial class App : Application
{
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    public static async Task Try()
    {
        var e = AutomationElement.FromHandle(GetForegroundWindow());
        var m = await global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        var o = global::Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        using var f = Whisper.net.WhisperFactory.FromPath("x");
        _ = (e, m, o, f.CreateBuilder());
        var c = new global::Windows.Media.Capture.MediaCapture();
    }
}
