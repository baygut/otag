using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>What the camera sees, live, under the orb. Not mirrored: what they hold up is to be read.</summary>
internal sealed class CameraView : Border
{
    private readonly Image image = new() { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border ring = new() { CornerRadius = new(18), BorderThickness = new(1), BorderBrush = Theme.GlassRim, IsHitTestVisible = false };
    private readonly TextBlock note = Theme.Words("", 13, FontWeights.SemiBold, Theme.White);
    private WriteableBitmap? bitmap;
    private int waiting;

    public CameraView(Action close)
    {
        var cross = Theme.Round(Theme.Icon.Close, L("Kamerayı kapat", "Close the camera"), close, 28);
        (cross.Background, cross.HorizontalAlignment, cross.VerticalAlignment, cross.Margin) = (Theme.Brush(0, 0.5), HorizontalAlignment.Right, VerticalAlignment.Top, new(10));
        note.MaxWidth = 300;
        var pill = new Border
        {
            Child = Theme.Line(8, new Ellipse { Width = 7, Height = 7, Fill = Theme.Orange, VerticalAlignment = VerticalAlignment.Center }, note), Background = Theme.Brush(0, 0.62), CornerRadius = new(17),
            Padding = new(14, 7, 14, 7), Margin = new(12), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        };
        var picture = new Grid { Width = 392, Height = 246, Background = Brushes.Black, Clip = new RectangleGeometry(new(0, 0, 392, 246), 18, 18), Children = { image, pill, cross, ring } };
        (Child, Background, BorderBrush, BorderThickness, CornerRadius, Padding) = (picture, Theme.Glass, Theme.GlassRim, new(1), new(28), new(12));
        HorizontalAlignment = HorizontalAlignment.Center;
    }

    public void Show(CameraControl camera)
    {
        note.Text = camera.Note;
        (ring.BorderBrush, ring.BorderThickness) = camera.IsReading ? (Theme.Orange, new Thickness(2.5)) : (Theme.GlassRim, new Thickness(1));
    }

    /// <summary>A new picture, from the camera's own thread. One that comes before the last is shown is left out.</summary>
    public void Take(byte[] pixels, int width, int height)
    {
        if (Interlocked.Exchange(ref waiting, 1) == 1) return;
        Dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref waiting, 0);
            Guard.Run("showing the camera", () =>
            {
                if (bitmap is null || bitmap.PixelWidth != width || bitmap.PixelHeight != height) image.Source = bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                bitmap.WritePixels(new(0, 0, width, height), pixels, width * 4, 0);
            });
        });
    }
}
