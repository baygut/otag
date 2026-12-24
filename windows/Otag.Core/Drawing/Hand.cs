namespace Otag;

/// <summary>Turns exact shapes into lines a hand would make. Places are on the screen, y grows downward.</summary>
public sealed class Hand(Random random)
{
    private double Between(double a, double b) => a + random.NextDouble() * (b - a);

    /// <summary>Slow drift along the line, not jitter: a hand wanders, it does not shake.</summary>
    public IReadOnlyList<Line> Waver(IReadOnlyList<Line> lines, double by, double aside)
    {
        List<Line> all = [];
        foreach (var line in lines)
        {
            double a = Between(0, 6.28), b = Between(0, 6.28), c = Between(0, 6.28), d = Between(0, 6.28), far = Between(70, 120), near = Between(24, 38);
            var shift = new Spot(Between(-aside, aside), Between(-aside, aside));
            var s = 0.0;
            var moved = new Spot[line.Points.Count];
            for (var i = 0; i < moved.Length; i++)
            {
                var p = line.Points[i];
                if (i > 0) s += p.To(line.Points[i - 1]);
                var x = Math.Sin(s / far * 6.28 + a) * 0.75 + Math.Sin(s / near * 6.28 + b) * 0.3;
                var y = Math.Sin(s / far * 5.7 + c) * 0.75 + Math.Sin(s / near * 6.6 + d) * 0.3;
                moved[i] = new(p.X + x * by + shift.X, p.Y + y * by + shift.Y);
            }
            all.Add(new Line(moved, false));
        }
        return all;
    }

    /// <summary>One long zigzag over a shape, for pencil shading, and how thick its line is.</summary>
    public static (Line Line, double Width) Hatch(Box box)
    {
        double gap = Math.Clamp(Math.Min(box.W, box.H) / 13, 3.2, 8), slope = 0.75;
        List<Spot> points = [];
        var down = true;
        for (var offset = -box.H * slope; offset < box.W; offset += gap, down = !down)
        {
            Spot low = new(box.X + offset, box.Bottom + 3), high = new(box.X + offset + box.H * slope, box.Y - 3);
            if (points.Count == 0) points.Add(down ? high : low);
            var from = points[^1];
            var to = down ? low : high;
            var steps = Math.Max(1, (int)(from.To(to) / 9));
            for (var i = 1; i <= steps; i++) points.Add(new(from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps));
        }
        return (new Line(points, false), gap * 0.42);
    }

    public static Box Bounds(IReadOnlyList<Line> lines)
    {
        var all = lines.SelectMany(l => l.Points).ToList();
        if (all.Count == 0) return default;
        double x = all.Min(p => p.X), y = all.Min(p => p.Y);
        return new(x, y, all.Max(p => p.X) - x, all.Max(p => p.Y) - y);
    }

    /// <summary>The lines that point at a place, and where the label goes.</summary>
    /// <param name="unit">How many pixels a unit of the windows has on that screen.</param>
    public static (IReadOnlyList<Line> Lines, Spot Label) Mark(MarkKind kind, Box box, Box screen, double unit = 1)
    {
        var label = new Spot(box.X, box.Y - 36 * unit);
        switch (kind)
        {
            case MarkKind.Highlight: return ([Round(box.Grow(6 * unit, 6 * unit), 9 * unit)], label);
            case MarkKind.Underline:
                return ([Bend(new(box.X - 3, box.Bottom + 4), new(box.Center.X, box.Bottom + 8), new(box.Right + 5, box.Bottom + 3))], label);
            case MarkKind.Circle:
                // A hand goes a little past where it started, and not quite on the same line.
                double rx = box.W / 2 + Math.Max(11 * unit, box.W * 0.1), ry = box.H / 2 + Math.Max(9 * unit, box.H * 0.25);
                var ring = Enumerable.Range(0, 65).Select(i =>
                {
                    double a = 2.2 + i / 64.0 * 2 * Math.PI * 1.09, grow = 0.96 + i / 64.0 * 0.08;
                    return new Spot(box.Center.X + Math.Cos(a) * rx * grow, box.Center.Y - Math.Sin(a) * ry * grow);
                }).ToArray();
                return ([new Line(ring, false)], label with { Y = label.Y - (ry - box.H / 2) });
            default:
                // Come from the side of the screen that has more room.
                bool left = box.Center.X > screen.Center.X, below = box.Center.Y < screen.Center.Y;
                var tip = new Spot(box.W < 80 ? box.Center.X : box.Center.X + (left ? -40 : 40), below ? box.Bottom + 5 : box.Y - 5);
                var tail = new Spot(tip.X + (left ? -86 : 86) * unit, tip.Y + (below ? 74 : -74) * unit);
                var bend = new Spot(tip.X, tail.Y);
                var angle = Math.Atan2(tip.Y - bend.Y, tip.X - bend.X);
                Line Wing(double side) => Straight(tip, new(tip.X + Math.Cos(angle + side) * 17 * unit, tip.Y + Math.Sin(angle + side) * 17 * unit));
                return ([Bend(tail, bend, tip), Wing(Math.PI * 0.82), Wing(-Math.PI * 0.82)], new(tail.X - (left ? 60 : 0) * unit, tail.Y + (below ? 6 : -34) * unit));
        }
    }

    private static Line Straight(Spot a, Spot b) => new([.. Enumerable.Range(0, 5).Select(i => new Spot(a.X + (b.X - a.X) * i / 4, a.Y + (b.Y - a.Y) * i / 4))], false);

    private static Line Bend(Spot a, Spot c, Spot b)
    {
        var steps = Math.Max(4, (int)((a.To(c) + c.To(b)) / 7));
        return new([.. Enumerable.Range(0, steps + 1).Select(i => { double t = (double)i / steps, u = 1 - t; return new Spot(u * u * a.X + 2 * u * t * c.X + t * t * b.X, u * u * a.Y + 2 * u * t * c.Y + t * t * b.Y); })], false);
    }

    public static Line Round(Box box, double r)
    {
        r = Math.Min(r, Math.Min(box.W, box.H) / 2);
        List<Spot> points = [];
        void Side(Spot a, Spot b) { var n = Math.Max(1, (int)(a.To(b) / 7)); for (var i = 0; i <= n; i++) points.Add(new(a.X + (b.X - a.X) * i / n, a.Y + (b.Y - a.Y) * i / n)); }
        void Corner(double cx, double cy, double from) { for (var i = 1; i < 5; i++) { var t = from + Math.PI / 2 * i / 5; points.Add(new(cx + Math.Cos(t) * r, cy + Math.Sin(t) * r)); } }
        Side(new(box.X + r, box.Y), new(box.Right - r, box.Y));
        Corner(box.Right - r, box.Y + r, -Math.PI / 2);
        Side(new(box.Right, box.Y + r), new(box.Right, box.Bottom - r));
        Corner(box.Right - r, box.Bottom - r, 0);
        Side(new(box.Right - r, box.Bottom), new(box.X + r, box.Bottom));
        Corner(box.X + r, box.Bottom - r, Math.PI / 2);
        Side(new(box.X, box.Bottom - r), new(box.X, box.Y + r));
        Corner(box.X + r, box.Y + r, Math.PI);
        points.Add(points[0]);
        return new(points, true);
    }
}

/// <summary>Where a free drawing goes: a square sheet of 1000 by 1000 somewhere on the screen.</summary>
public readonly record struct Sheet(Box Frame)
{
    public double Scale => Frame.W / 1000;
    public Spot ToScreen(Spot p) => new(Frame.X + p.X * Scale, Frame.Y + p.Y * Scale);

    public static Sheet Place(string place, string size, Box screen, Box? over)
    {
        if (over is { } c)
        {
            var s = Math.Max(80, Math.Min(c.W, c.H));
            return new(new(c.Center.X - s / 2, c.Center.Y - s / 2, s, s));
        }
        var area = screen.Grow(-24, -20);
        var share = size switch { "small" => 0.36, "medium" => 0.62, "big" => 0.85, "full" => 1, _ => 0.7 };
        var side = Math.Min(area.W, area.H) * share;
        double x = area.Center.X, y = area.Center.Y;
        if (place.Contains("left", StringComparison.Ordinal)) x = area.X + side / 2;
        if (place.Contains("right", StringComparison.Ordinal)) x = area.Right - side / 2;
        if (place.Contains("top", StringComparison.Ordinal)) y = area.Y + side / 2;
        if (place.Contains("bottom", StringComparison.Ordinal)) y = area.Bottom - side / 2;
        return new(new(x - side / 2, y - side / 2, side, side));
    }
}

/// <summary>Strokes wait for the one before, as one hand can only draw one at a time. A long queue is drawn faster.</summary>
public sealed class PenTurn
{
    private double free;

    public (double Start, double Length) Take(double now, double length)
    {
        var start = Math.Max(now, free);
        var quick = start - now > 2.5 ? length * 0.45 : length;
        free = start + quick * 0.85;
        return (start, quick);
    }

    public void Reset() => free = 0;
}
