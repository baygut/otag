using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Otag.Win;

/// <summary>
/// One sheet of a drawing: a window that lets the mouse through, a little larger than what is drawn on it. Lines
/// waver, are gone over twice, and appear stroke by stroke.
/// </summary>
internal sealed class SheetWindow : Overlay
{
    private readonly Canvas canvas = new();
    private readonly Hand hand = new(Random.Shared);
    private readonly PenTurn turn = new();
    /// <summary>The place it covers, in real pixels, and how many of them a unit has.</summary>
    private readonly Box area;
    private readonly double scale;
    /// <summary>The same drawing at rest, for a picture of it: on the screen some lines may still be on their way.</summary>
    private readonly DrawingGroup finished = new();

    public SheetWindow(Box area, double scale) : base(clicks: false)
    {
        (this.area, this.scale) = (area, scale);
        (Width, Height, Content) = (area.W / scale, area.H / scale, canvas);
        PutAt(area.X, area.Y);
    }

    public bool IsEmpty => finished.Children.Count == 0;

    private static double Now => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
    /// <summary>From the screen to this window.</summary>
    private Spot Here(Spot p) => new((p.X - area.X) / scale, (p.Y - area.Y) / scale);
    private IReadOnlyList<Line> Here(IReadOnlyList<Line> lines) => [.. lines.Select(l => new Line([.. l.Points.Select(Here)], l.IsClosed))];

    private static readonly DropShadowEffect Shadow = MakeShadow();
    private static DropShadowEffect MakeShadow() { var s = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Direction = 270, Opacity = 0.28 }; s.Freeze(); return s; }

    private static StreamGeometry Shape(IReadOnlyList<Line> lines, bool filled, bool smooth)
    {
        static Point P(Spot s) => new(s.X, s.Y);
        var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var g = shape.Open())
            foreach (var line in lines)
            {
                var p = line.Points;
                g.BeginFigure(P(p[0]), filled, filled || line.IsClosed);
                if (!smooth || p.Count < 3) { for (var i = 1; i < p.Count; i++) g.LineTo(P(p[i]), true, true); continue; }
                // Through the middle of each pair, so that corners soften slightly.
                for (var i = 1; i < p.Count - 1; i++) g.QuadraticBezierTo(P(p[i]), new((p[i].X + p[i + 1].X) / 2, (p[i].Y + p[i + 1].Y) / 2), true, true);
                g.LineTo(P(p[^1]), true, true);
            }
        shape.Freeze();
        return shape;
    }

    /// <param name="lines">In real pixels on the screen.</param>
    public void Stroke(IReadOnlyList<Line> lines, uint color, double width)
    {
        lines = Here(lines);
        var total = lines.Sum(l => l.Length);
        if (total <= 0.5) return;
        var (start, length) = turn.Take(Now, Math.Clamp(total / 1500, 0.09, 0.9));
        // The first pass is the line, the second a lighter one just beside it.
        foreach (var (pass, strength) in ((int, double)[])[(0, 1), (1, 0.55)])
            foreach (var line in hand.Waver(lines, Math.Min(2.6, 0.7 + total / 700), pass == 0 ? 0 : 0.9))
                Add(line, Theme.Brush(color, strength), pass == 0 ? width : width * 0.7, start + pass * 0.03, length, canvas, pass == 0 && total > 40);
    }

    private void Add(Line line, Brush brush, double width, double start, double length, Canvas on, bool hasShadow)
    {
        var shape = Shape([line], false, true);
        var pen = new System.Windows.Media.Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        if (on == canvas) finished.Children.Add(new GeometryDrawing(null, pen, shape));
        // A dash as long as the line, pulled in from its end: the pen draws it.
        var units = line.Length * 1.06 / width + 1;
        var path = new Path { Data = shape, Stroke = brush, StrokeThickness = width, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeDashCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, StrokeDashArray = [units, units], StrokeDashOffset = units };
        if (hasShadow) path.Effect = Shadow;
        on.Children.Add(path);
        var wait = Wait(start);
        path.BeginAnimation(Shape_StrokeDashOffset, new DoubleAnimation(units, 0, Seconds(length)) { BeginTime = wait, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        // A round cap would show as a dot before the pen gets there.
        Appear(path, wait, 0.01);
    }

    private static readonly DependencyProperty Shape_StrokeDashOffset = System.Windows.Shapes.Shape.StrokeDashOffsetProperty;
    private static TimeSpan Wait(double start) => TimeSpan.FromSeconds(Math.Max(0, start - Now));
    private static Duration Seconds(double s) => new(TimeSpan.FromSeconds(Math.Max(0.01, s)));

    private static void Appear(UIElement thing, TimeSpan wait, double seconds)
    {
        thing.Opacity = 0;
        thing.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Seconds(seconds)) { BeginTime = wait });
    }

    /// <summary>Pencil shading: one long zigzag inside the shape, over a solid lighter wash of the same colour.</summary>
    public void Shade(IReadOnlyList<Line> lines, uint color)
    {
        lines = Here(lines);
        var box = Hand.Bounds(lines);
        if (box.W <= 2 || box.H <= 2) return;
        var (start, length) = turn.Take(Now, Math.Clamp(box.Area / 60000, 0.2, 1));
        // Solid, so that what is behind a shape does not show through it.
        var full = Theme.Hex(color);
        byte Lighter(byte c) => (byte)(c + (255 - c) * 0.42);
        var wash = new SolidColorBrush(Color.FromRgb(Lighter(full.R), Lighter(full.G), Lighter(full.B)));
        wash.Freeze();
        var shape = Shape(lines, true, false);
        finished.Children.Add(new GeometryDrawing(wash, null, shape));
        var under = new Path { Data = shape, Fill = wash };
        canvas.Children.Add(under);
        Appear(under, Wait(start), length);

        var (zigzag, width) = Hand.Hatch(box);
        var wavy = hand.Waver([zigzag], 1.3, 0)[0];
        var inside = new Canvas { Clip = Shape([.. hand.Waver(lines, 1.2, 0)], true, true) };
        canvas.Children.Add(inside);
        Add(wavy, Theme.Brush(color, 0.9), width, start, length, inside, false);
        var pen = new System.Windows.Media.Pen(Theme.Brush(color, 0.9), width) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        finished.Children.Add(new DrawingGroup { ClipGeometry = inside.Clip, Children = { new GeometryDrawing(null, pen, Shape([wavy], false, true)) } });
    }

    /// <param name="at">For a drawing the left middle of the words, for a label their upper left corner; real pixels.</param>
    /// <param name="onPaper">On top of an app, words need paper behind them.</param>
    public void Write(string text, Spot at, double size, uint color, bool onPaper)
    {
        var words = new FormattedText(text, Texts.Culture, FlowDirection.LeftToRight, new Typeface(Theme.Handwriting, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size, Theme.Brush(color), scale) { MaxTextWidth = Math.Max(60, Width - 12) };
        var (start, length) = turn.Take(Now, Math.Min(0.8, text.Length * 0.04));
        var place = Here(at);
        double w = words.WidthIncludingTrailingWhitespace, h = words.Height;
        var corner = new Point(Math.Clamp(place.X, 6, Math.Max(6, Width - w - 14)), Math.Clamp(place.Y - (onPaper ? 0 : h / 2), 6, Math.Max(6, Height - h - 8)));
        var group = new DrawingGroup();
        if (onPaper)
        {
            var sheet = hand.Waver([Hand.Round(new Box(corner.X - 9, corner.Y - 2, w + 18, h + 4), 9)], 1, 0);
            group.Children.Add(new GeometryDrawing(Theme.Brush(0xFFFBF2, 0.97), null, Shape(sheet, true, true)));
        }
        var letters = words.BuildGeometry(corner);
        letters.Freeze();
        group.Children.Add(new GeometryDrawing(Theme.Brush(color), null, letters));
        // A hand does not write quite level.
        group.Transform = new RotateTransform((Random.Shared.NextDouble() - 0.5) * 2.8, corner.X + w / 2, corner.Y + h / 2);
        group.Freeze();
        finished.Children.Add(group);
        var view = new DrawingView(group) { Effect = Shadow };
        canvas.Children.Add(view);
        Appear(view, Wait(start), Math.Max(0.15, length));
    }

    private sealed class DrawingView(Drawing drawing) : FrameworkElement { protected override void OnRender(DrawingContext c) => c.DrawDrawing(drawing); }

    /// <summary>The finished drawing with a clear background, cut to a place on the screen.</summary>
    public byte[] Picture(Box cut)
    {
        var corner = Here(new Spot(cut.X, cut.Y));
        double w = cut.W / scale, h = cut.H / scale;
        const double sharp = 2;
        var visual = new DrawingVisual();
        using (var c = visual.RenderOpen())
        {
            c.PushTransform(new TranslateTransform(-corner.X, -corner.Y));
            c.DrawDrawing(finished);
            c.Pop();
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * sharp), (int)Math.Ceiling(h * sharp), 96 * sharp, 96 * sharp, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return ScreenPicture.Png(bitmap);
    }
}
