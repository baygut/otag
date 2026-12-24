using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Otag.Win;

/// <summary>
/// The orb: warm light in a dark ball, drawn frame by frame. It asks for the voice and its place at each frame. When
/// nothing moves it is not drawn at all; slow drifting gets few frames, a voice or a hand all of them.
/// </summary>
internal sealed class OrbView : FrameworkElement
{
    public Func<Mood> Mood { get; init; } = () => Otag.Mood.Idle;
    public Func<(double Level, double[] Tones)> Voice { get; init; } = () => (0, []);
    /// <summary>Only for the orb that can be carried.</summary>
    public Carry? Carry { get; init; }
    public Func<int> Running { get; init; } = () => 0;
    /// <summary>After each step of a moving orb, so that its window can follow.</summary>
    public Action OnMoved { get; init; } = () => { };

    private double size = 60;
    public double Size { get => size; set { size = value; InvalidateMeasure(); InvalidateVisual(); Wake(); } }

    private readonly OrbMotion motion = new();
    private readonly DispatcherTimer slow = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(42) };
    private bool isQuick, isAwake;
    private long last;

    public OrbView()
    {
        slow.Tick += (_, _) => Frame();
        IsVisibleChanged += (_, _) => { if (IsVisible) Wake(); else Sleep(); };
        Unloaded += (_, _) => Sleep();
    }

    public void Wake() { if (!isAwake && IsVisible) { isAwake = true; last = 0; slow.Start(); } }

    private void Sleep() { isAwake = false; slow.Stop(); Pace(false); }

    private void Pace(bool quick)
    {
        if (quick == isQuick) return;
        isQuick = quick;
        if (quick) { slow.Stop(); CompositionTarget.Rendering += OnRendering; }
        else { CompositionTarget.Rendering -= OnRendering; if (isAwake) slow.Start(); }
    }

    private void OnRendering(object? sender, EventArgs e) => Frame();

    private void Frame()
    {
        // WPF may ask twice for one picture.
        var passed = last == 0 ? 0.016 : Since.Seconds(last);
        if (passed < 0.004) return;
        last = Stopwatch.GetTimestamp();
        var mood = Mood();
        var (level, tones) = Voice();
        motion.Step(last / (double)Stopwatch.Frequency, mood, level, tones, !SystemParameters.ClientAreaAnimation);
        var moves = Carry is { IsMoving: true };
        if (moves) { Carry!.Step(passed); OnMoved(); }
        InvalidateVisual();
        Pace(moves || mood is Otag.Mood.Working or Otag.Mood.Question || level > 0.05 || motion.IsChanging);
        if (motion.IsAsleep && !moves) Sleep();
    }

    /// <summary>For pictures: how it looks after it has been in its mood for a while.</summary>
    internal OrbView Settled(double seconds)
    {
        var (level, tones) = Voice();
        for (var t = 0.0; t < seconds; t += 1 / 60.0) motion.Step(1000 + t, Mood(), level, tones, false);
        InvalidateVisual();
        return this;
    }

    protected override Size MeasureOverride(Size available) => new(Math.Min(available.Width, Size * 1.7), Math.Min(available.Height, Size * 1.7));

    private static readonly Brush Shell = MakeShell(), Skin = Theme.Brush(0x2A211B, 0.72);
    private static readonly Pen Rim = MakePen(Theme.Brush(0xFFFFFF, 0.22), 1.1), SkinRim = MakePen(Theme.Brush(0xFFFFFF, 0.12), 1), Glint = MakePen(Theme.Brush(0xFFFFFF, 0.35), 1.6);

    private static Brush MakeShell()
    {
        var brush = new RadialGradientBrush { GradientOrigin = new(0.42, 0.34), GradientStops = { new(Theme.Hex(0x2B221C, 0.62), 0), new(Theme.Hex(0x1C1613, 0.78), 0.72), new(Theme.Hex(0x3A2A20, 0.9), 1) } };
        brush.Freeze();
        return brush;
    }

    private static Pen MakePen(Brush brush, double width)
    {
        var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    protected override void OnRender(DrawingContext c)
    {
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = Size / 2;
        var (stretch, angle, lean) = Carry is { } carry ? (carry.Stretch, carry.Angle, carry.Lean) : (0, 0, default);
        if (Carry is { IsMoving: true } moving) DrawTail(c, moving, middle, r);
        var isRound = Math.Abs(stretch) < 0.012;
        Geometry shape = isRound ? new EllipseGeometry(middle, r, r) : Skein(Carry.Shape(r, stretch, angle), middle);
        shape.Freeze();
        c.DrawGeometry(Shell, null, shape);

        // The light stays inside the shell and gets its shape.
        c.PushClip(shape);
        var degrees = angle * 180 / Math.PI;
        c.PushTransform(isRound ? Transform.Identity : new TransformGroup
        {
            Children = { new RotateTransform(-degrees, middle.X, middle.Y), new ScaleTransform(1 + stretch, 1 / (1 + stretch), middle.X, middle.Y), new RotateTransform(degrees, middle.X, middle.Y) },
        });
        foreach (var light in motion.Lights)
        {
            if (light.Shine <= 0.01 || light.W <= 0.01) continue;
            var brush = new RadialGradientBrush();
            foreach (var (offset, red, green, blue, alpha) in motion.Stops(light.Shine)) brush.GradientStops.Add(new(Color.FromArgb((byte)(alpha * 255), (byte)(red * 255), (byte)(green * 255), (byte)(blue * 255)), offset));
            brush.Freeze();
            c.DrawEllipse(brush, null, new(middle.X + (light.X + lean.X) * Size * 0.94, middle.Y + (light.Y + lean.Y) * Size * 0.94), Math.Max(0, light.W * Size * 0.47), Math.Max(0, light.H * Size * 0.47));
        }
        c.Pop();
        c.Pop();
        c.DrawGeometry(null, Rim, shape);
        if (isRound) DrawGlint(c, middle, r);
        DrawCount(c, middle, r);
    }

    /// <summary>A little light on the upper left, as on anything round.</summary>
    private static void DrawGlint(DrawingContext c, Point middle, double r)
    {
        var glint = new StreamGeometry();
        using (var g = glint.Open())
        {
            g.BeginFigure(new(middle.X - r * 0.72, middle.Y - r * 0.38), false, false);
            g.ArcTo(new(middle.X + r * 0.02, middle.Y - r * 0.82), new(r * 0.83, r * 0.83), 0, false, SweepDirection.Clockwise, true, false);
        }
        glint.Freeze();
        c.DrawGeometry(null, Glint, glint);
    }

    /// <summary>The drop that lags behind, and the skin that still holds them together.</summary>
    private void DrawTail(DrawingContext c, Carry carry, Point middle, double r)
    {
        var tail = new Point(middle.X + carry.Tail.X - carry.At.X, middle.Y + carry.Tail.Y - carry.At.Y);
        var away = carry.At.To(carry.Tail);
        var small = r * 0.52 * Math.Clamp(1.25 - away / (Size * 4), 0.35, 1);
        c.DrawEllipse(Skin, null, middle, r * 1.12, r * 1.12);
        if (away < 2) return;
        c.DrawEllipse(Skin, SkinRim, tail, small, small);
        if (Goo.Neck(new(middle.X, middle.Y), r * 1.06, new(tail.X, tail.Y), small, Size * 2.6) is not { } n) return;
        static Point P(Spot s) => new(s.X, s.Y);
        var neck = new StreamGeometry();
        using (var g = neck.Open())
        {
            g.BeginFigure(P(n.A), true, true);
            g.BezierTo(P(n.AB1), P(n.AB2), P(n.B), false, true);
            g.LineTo(P(n.C), false, true);
            g.BezierTo(P(n.CD1), P(n.CD2), P(n.D), false, true);
        }
        neck.Freeze();
        c.DrawGeometry(Skin, null, neck);
    }

    /// <summary>A round line through the middles between points.</summary>
    private static StreamGeometry Skein(Spot[] points, Point middle)
    {
        Point At(int i) => new(middle.X + points[i % points.Length].X, middle.Y + points[i % points.Length].Y);
        Point Between(int i) { var (a, b) = (At(i), At(i + 1)); return new((a.X + b.X) / 2, (a.Y + b.Y) / 2); }
        var shape = new StreamGeometry();
        using var g = shape.Open();
        g.BeginFigure(Between(points.Length - 1), true, true);
        for (var i = 0; i < points.Length; i++) g.QuadraticBezierTo(At(i), Between(i), true, true);
        return shape;
    }

    /// <summary>How many jobs are running.</summary>
    private void DrawCount(DrawingContext c, Point middle, double r)
    {
        var n = Running();
        if (n <= 0) return;
        var at = new Point(middle.X + r * 0.74, middle.Y + r * 0.74);
        c.DrawEllipse(Theme.Peach, null, at, 8.5, 8.5);
        var text = new FormattedText($"{n}", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Inter, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 10, Theme.Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        c.DrawText(text, new(at.X - text.Width / 2, at.Y - text.Height / 2));
    }
}
