using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Otag.Win;

/// <summary>Pictures: of a window for the model, and JPEG and PNG in general. Works on any thread.</summary>
internal static class ScreenPicture
{
    private const uint Copy = 0x00CC0020, WithLayers = 0x40000000;

    /// <summary>The part of the screen a window takes, at most 1280 wide or high.</summary>
    public static Shot? Of(Box window)
    {
        int left = Native.GetSystemMetrics(76), top = Native.GetSystemMetrics(77), width = Native.GetSystemMetrics(78), height = Native.GetSystemMetrics(79);
        var box = window.And(new(left, top, width, height));
        int w = (int)box.W, h = (int)box.H;
        if (w < 2 || h < 2) return null;
        nint screen = Native.GetDC(0), memory = Native.CreateCompatibleDC(screen), bitmap = Native.CreateCompatibleBitmap(screen, w, h), old = Native.SelectObject(memory, bitmap);
        try
        {
            if (!Native.BitBlt(memory, 0, 0, w, h, screen, (int)box.X, (int)box.Y, Copy | WithLayers)) return null;
            Native.SelectObject(memory, old);
            var picture = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var scale = Math.Min(1, 1280.0 / Math.Max(w, h));
            return new Shot(Jpeg(picture, scale, 70), box, scale);
        }
        finally
        {
            Native.DeleteObject(bitmap);
            Native.DeleteDC(memory);
            Native.ReleaseDC(0, screen);
        }
    }

    public static byte[] Jpeg(BitmapSource picture, double scale, int quality)
    {
        BitmapSource small = scale >= 1 ? picture : new TransformedBitmap(picture, new ScaleTransform(scale, scale));
        var encoder = new JpegBitmapEncoder { QualityLevel = quality };
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(small, PixelFormats.Bgr24, null, 0)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static byte[] Png(BitmapSource picture)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static BitmapSource Read(byte[] picture)
    {
        using var stream = new MemoryStream(picture);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        frame.Freeze();
        return frame;
    }
}
