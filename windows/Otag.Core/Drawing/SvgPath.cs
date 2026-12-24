using System.Globalization;

namespace Otag;

/// <summary>One line of a path as points close enough together to look round.</summary>
public sealed record Line(IReadOnlyList<Spot> Points, bool IsClosed)
{
    public double Length => Points.Zip(Points.Skip(1)).Sum(p => p.First.To(p.Second));
}

/// <summary>The path language of SVG, which language models already write well, turned into lines of points.</summary>
public static class SvgPath
{
    private static int Need(char c) => char.ToUpperInvariant(c) switch { 'M' or 'L' or 'T' => 2, 'H' or 'V' => 1, 'C' => 6, 'S' or 'Q' => 4, 'A' => 7, 'Z' => 0, _ => -1 };

    /// <param name="step">About how far apart the points are.</param>
    /// <returns>Null when there is nothing that can be drawn.</returns>
    public static IReadOnlyList<Line>? Parse(string text, double step = 7)
    {
        var maker = new Maker(step);
        var command = ' ';
        List<double> numbers = [];
        var token = "";
        void Run() { command = maker.Do(command, numbers); numbers.Clear(); }
        void Flush()
        {
            if (token.Length == 0) return;
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)) numbers.Add(v);
            token = "";
            if (Need(command) is > 0 and var count && numbers.Count == count) Run();
        }
        foreach (var c in text)
        {
            if (char.IsAsciiLetter(c) && c != 'e' && Need(c) >= 0)
            {
                Flush();
                command = c;
                numbers.Clear();
                if (c is 'Z' or 'z') Run();
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && !token.Contains('.')) || (c == 'e' && token.Length > 0)) token += c;
            else if (c == '-') { if (!token.EndsWith('e')) Flush(); token += c; }
            else if (c == '.') { Flush(); token = "."; }
            else Flush();
        }
        Flush();
        return maker.End();
    }

    private sealed class Maker(double step)
    {
        private readonly List<Line> lines = [];
        private List<Spot> now = [];
        private Spot at, start;
        private Spot? control;
        private char before = ' ';
        private bool found;

        /// <summary>Carries out one command and says what further numbers mean.</summary>
        public char Do(char command, List<double> n)
        {
            var kind = char.ToUpperInvariant(command);
            var relative = char.IsAsciiLetterLower(command);
            if (n.Count < Need(command) || (kind != 'M' && !found)) return command;
            Spot Point(int i) => new(n[i] + (relative ? at.X : 0), n[i + 1] + (relative ? at.Y : 0));
            Spot Mirror(string kinds) => kinds.Contains(before) && control is { } c ? new(2 * at.X - c.X, 2 * at.Y - c.Y) : at;
            var next = at;
            Spot? handle = null;
            switch (kind)
            {
                case 'M':
                    Finish(false);
                    next = start = Point(0);
                    now = [next];
                    found = true;
                    command = relative ? 'l' : 'L';
                    break;
                case 'L': next = Point(0); To(next); break;
                case 'H': next = at with { X = n[0] + (relative ? at.X : 0) }; To(next); break;
                case 'V': next = at with { Y = n[0] + (relative ? at.Y : 0) }; To(next); break;
                case 'C': next = Point(4); handle = Point(2); Curve(Point(0), handle.Value, next); break;
                case 'S': next = Point(2); handle = Point(0); Curve(Mirror("CS"), handle.Value, next); break;
                case 'Q': next = Point(2); handle = Point(0); Bend(handle.Value, next); break;
                case 'T': handle = Mirror("QT"); next = Point(0); Bend(handle.Value, next); break;
                case 'A': next = Point(5); Arc(next, n[0], n[1], n[2] * Math.PI / 180, n[3] != 0, n[4] != 0); break;
                case 'Z': To(start); Finish(true); next = start; now = [start]; break;
            }
            (at, control, before) = (next, handle, kind);
            return command;
        }

        public IReadOnlyList<Line>? End() { Finish(false); return found && lines.Count > 0 ? lines : null; }

        private void Finish(bool closed)
        {
            if (now.Count > 1) lines.Add(new Line(now, closed));
            now = [];
        }

        private void Along(double length, Func<double, Spot> where)
        {
            var steps = Math.Clamp((int)(length / step), 1, 400);
            for (var i = 1; i <= steps; i++) now.Add(where((double)i / steps));
        }

        private void To(Spot b)
        {
            var a = at;
            if (a.To(b) < 1e-6) return;
            Along(a.To(b), t => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
        }

        private void Bend(Spot c, Spot b)
        {
            var a = at;
            Along(a.To(c) + c.To(b), t => { var u = 1 - t; return new(u * u * a.X + 2 * u * t * c.X + t * t * b.X, u * u * a.Y + 2 * u * t * c.Y + t * t * b.Y); });
        }

        private void Curve(Spot c, Spot d, Spot b)
        {
            var a = at;
            Along(a.To(c) + c.To(d) + d.To(b), t =>
            {
                var u = 1 - t;
                return new(u * u * u * a.X + 3 * u * u * t * c.X + 3 * u * t * t * d.X + t * t * t * b.X, u * u * u * a.Y + 3 * u * u * t * c.Y + 3 * u * t * t * d.Y + t * t * t * b.Y);
            });
        }

        private void Arc(Spot b, double rx, double ry, double turn, bool large, bool sweep)
        {
            var a = at;
            (rx, ry) = (Math.Abs(rx), Math.Abs(ry));
            if (rx == 0 || ry == 0 || a == b) { To(b); return; }
            double dx = (a.X - b.X) / 2, dy = (a.Y - b.Y) / 2, cos = Math.Cos(turn), sin = Math.Sin(turn);
            double x = cos * dx + sin * dy, y = -sin * dx + cos * dy;
            var grow = x * x / (rx * rx) + y * y / (ry * ry);
            if (grow > 1) { rx *= Math.Sqrt(grow); ry *= Math.Sqrt(grow); }
            var under = rx * rx * y * y + ry * ry * x * x;
            var k = (large == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - under) / under));
            double cx = k * rx * y / ry, cy = -k * ry * x / rx;
            var center = new Spot(cos * cx - sin * cy + (a.X + b.X) / 2, sin * cx + cos * cy + (a.Y + b.Y) / 2);
            var from = Math.Atan2((y - cy) / ry, (x - cx) / rx);
            var angle = Math.Atan2((-y - cy) / ry, (-x - cx) / rx) - from;
            if (sweep && angle < 0) angle += 2 * Math.PI;
            if (!sweep && angle > 0) angle -= 2 * Math.PI;
            for (var i = 1; i <= 24; i++)
            {
                var t = from + angle * i / 24;
                now.Add(new(center.X + rx * Math.Cos(t) * cos - ry * Math.Sin(t) * sin, center.Y + rx * Math.Cos(t) * sin + ry * Math.Sin(t) * cos));
            }
        }
    }
}
