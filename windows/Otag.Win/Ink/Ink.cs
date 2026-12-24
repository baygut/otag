using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Otag.Win;

/// <summary>
/// A pen for the screen. It points things out in the user's apps, and it draws whatever they ask for. Clicks go
/// through, and no app is changed. Marks go away by themselves or when things move; drawings stay until removed.
/// </summary>
internal sealed class Ink : IInk
{
    /// <summary>Something was drawn or is gone: Otag's own words must stay above it, and Escape must be heard.</summary>
    public Action OnChanged { get; set; } = () => { };

    private readonly List<SheetWindow> marks = [];
    private readonly DispatcherTimer fade = new();
    private (Sheet Sheet, SheetWindow Window)? art;
    private double width = 1;

    public Ink() => fade.Tick += (_, _) => ClearMarks();

    public bool IsShowing => marks.Count > 0 || HasArt;
    public bool HasArt => art is { Window.IsEmpty: false };

    private static Native.Screen ScreenAt(Spot p)
    {
        var screens = Native.Screens();
        return screens.Find(s => s.All.Contains(p)) ?? screens.FirstOrDefault() ?? new(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true, 1);
    }

    private SheetWindow Show(Box area, double scale)
    {
        var window = new SheetWindow(area, scale);
        window.Show();
        return window;
    }

    private static void Remove(SheetWindow window) => window.FadeOut(window.Close, 0.3);

    // MARK: Pointing things out

    public void Mark(MarkKind kind, Box around, string label, double seconds = 15)
    {
        var screen = ScreenAt(around.Center);
        var (lines, at) = Hand.Mark(kind, around, screen.All, screen.Scale);
        // Only as large as the mark and its words: a window over the whole screen would cost far more.
        var bounds = Hand.Bounds(lines);
        var room = label.Length == 0 ? bounds : new Box(Math.Min(bounds.X, at.X), Math.Min(bounds.Y, at.Y), 0, 0) is var c
            ? new Box(c.X, c.Y, Math.Max(bounds.Right, at.X + Math.Min(70, label.Length) * 13 * screen.Scale + 40) - c.X, Math.Max(bounds.Bottom, at.Y + 50 * screen.Scale) - c.Y) : bounds;
        // A label at the edge moves inwards, so there must be room on that side.
        if (room.Right > screen.All.Right) room = room with { X = room.X - (room.Right - screen.All.Right) };
        var window = Show(room.Grow(24, 24).And(screen.All), screen.Scale);
        marks.Add(window);
        window.Stroke(lines, Colors.Orange, 3.2);
        if (label.Length > 0) window.Write(label.Cut(70), at, 17, Colors.Orange, true);
        fade.Stop();
        fade.Interval = TimeSpan.FromSeconds(seconds);
        fade.Start();
        OnChanged();
    }

    public void ClearMarks()
    {
        fade.Stop();
        if (marks.Count == 0) return;
        foreach (var window in marks) Remove(window);
        marks.Clear();
        OnChanged();
    }

    // MARK: Drawing on request

    public void Open(string place, string size, Box? over)
    {
        var screen = over is { } control ? ScreenAt(control.Center) : Native.Screens().FirstOrDefault() ?? ScreenAt(default);
        var sheet = Sheet.Place(place, size, screen.Work, over);
        // A new sheet beside an old one: the old drawing stays, as on the Mac, but only the new one can be saved.
        if (art is { } old) { if (old.Window.IsEmpty) old.Window.Close(); else earlier.Add(old.Window); }
        // Lines may go a little past the sheet.
        var margin = sheet.Frame.W * 0.1;
        art = (sheet, Show(sheet.Frame.Grow(margin, margin).And(screen.All), screen.Scale));
        width = sheet.Scale / screen.Scale;
        OnChanged();
    }

    private readonly List<SheetWindow> earlier = [];

    public bool Pen(string path, uint color, double width, bool shade)
    {
        if (SvgPath.Parse(path, 9) is not { } lines) return false;
        if (art is null) Open("center", "medium", null);
        var (sheet, window) = art!.Value;
        IReadOnlyList<Line> real = [.. lines.Select(l => new Line([.. l.Points.Select(sheet.ToScreen)], l.IsClosed))];
        if (shade) window.Shade(real, color); else window.Stroke(real, color, Math.Max(1.6, width * this.width * 1.4));
        OnChanged();
        return true;
    }

    public void Letters(string text, double x, double y, double size, uint color)
    {
        if (art is null) Open("center", "medium", null);
        var (sheet, window) = art!.Value;
        window.Write(text, sheet.ToScreen(new(x, y)), Math.Max(12, size * width), color, false);
        OnChanged();
    }

    public void Clear()
    {
        ClearMarks();
        foreach (var window in earlier) Remove(window);
        earlier.Clear();
        if (art is { } a) Remove(a.Window);
        art = null;
        OnChanged();
    }

    public byte[]? Picture() => HasArt ? art!.Value.Window.Picture(art.Value.Sheet.Frame.Grow(14, 14)) : null;

    public byte[]? OnPaper(byte[] png)
    {
        var drawing = ScreenPicture.Read(png);
        double edge = Math.Max(drawing.PixelWidth, drawing.PixelHeight) / 16.0;
        int w = (int)(drawing.PixelWidth + 2 * edge), h = (int)(drawing.PixelHeight + 2 * edge);
        var visual = new DrawingVisual();
        using (var c = visual.RenderOpen())
        {
            c.DrawRectangle(Theme.Paper, null, new(0, 0, w, h));
            c.DrawImage(drawing, new(edge, edge, drawing.PixelWidth, drawing.PixelHeight));
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return ScreenPicture.Png(bitmap);
    }
}
