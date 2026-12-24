using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace Otag.Win;

/// <summary>The clipboard. Main thread only. Another program may hold it for a moment, so each access is tried a few times.</summary>
internal static class Clip
{
    private static T? Try<T>(Func<T> action)
    {
        for (var tries = 1; ; tries++)
        {
            try { return action(); }
            catch (Exception error) when (error is COMException or ExternalException && tries < 6) { Thread.Sleep(40 * tries); }
            catch (Exception error) when (error is COMException or ExternalException) { Log.Write($"the clipboard is busy: {error.Message}"); return default; }
        }
    }

    public static bool Copy(string text) => Try(() => { Clipboard.SetDataObject(text, true); return true; });

    /// <summary>As PNG, which chats prefer, and as a bitmap for everything else.</summary>
    public static bool CopyPicture(byte[] png) => Try(() =>
    {
        var data = new DataObject();
        data.SetData("PNG", new MemoryStream(png), false);
        data.SetImage(ScreenPicture.Read(png));
        Clipboard.SetDataObject(data, true);
        return true;
    });

    /// <summary>What the user had copied, to give it back later: texts, pictures and lists of files.</summary>
    public static DataObject? Keep() => Try(() =>
    {
        var kept = new DataObject();
        var any = false;
        foreach (var format in (string[])[DataFormats.UnicodeText, DataFormats.Html, DataFormats.Rtf, DataFormats.FileDrop, DataFormats.Bitmap, "PNG"])
        {
            if (!Clipboard.ContainsData(format) || Clipboard.GetData(format) is not { } value) continue;
            // A stream belongs to the clipboard and ends with it.
            if (value is MemoryStream stream) value = new MemoryStream(stream.ToArray());
            kept.SetData(format, value);
            any = true;
        }
        return any ? kept : null;
    });

    public static void Restore(DataObject? kept) => Try(() => { if (kept is null) Clipboard.Clear(); else Clipboard.SetDataObject(kept, true); return true; });
}
