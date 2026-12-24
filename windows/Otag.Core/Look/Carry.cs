using System.Globalization;

namespace Otag;

/// <summary>
/// Where the orb lives and how it moves. Held for a moment it lifts off and follows the hand like a drop: it
/// stretches when it is fast, drags a tail behind it, and wobbles when it comes to rest. The corners and the
/// middles of the edges pull it in gently. Places are in the units of the window, from the top left of the area.
/// </summary>
public sealed class Carry
{
    public enum Place { TopLeft, Top, TopRight, Left, Right, BottomLeft, Bottom, BottomRight }
    private const double Reach = 130;

    /// <summary>Where the orb stays, for everything that is laid out around it. Changes only when it is let go.</summary>
    public Spot Home { get; private set; }
    public bool IsCarried { get; private set; }
    public bool IsMoving { get; private set; }
    /// <summary>The magnet it is close to.</summary>
    public Place? Near { get; private set; }
    public Spot At { get; private set; }
    public Spot Tail { get; private set; }
    /// <summary>How much longer than wide it is, and in which direction.</summary>
    public double Stretch { get; private set; }
    public double Angle { get; private set; }
    /// <summary>The light inside lags behind the shell, in parts of the orb's width.</summary>
    public Spot Lean { get; private set; }
    public double Width { get; private set; } = 1512;
    public double Height { get; private set; } = 883;
    public double Size { get; private set; } = 60;
    /// <summary>To be kept: a named place, or two parts of the screen's size.</summary>
    public string Kept { get; private set; }

    private Spot hand, grip, target, speed, tailSpeed;
    private double stretchSpeed;

    public Carry(string kept) { Kept = kept; Settle(Resolve()); }

    public Spot SpotOf(Place p)
    {
        double side = 12 + Size / 2, top = 10 + Size / 2, bottom = Height - 12 - Size / 2;
        var x = p is Place.TopLeft or Place.Left or Place.BottomLeft ? side : p is Place.Top or Place.Bottom ? Width / 2 : Width - side;
        var y = p is Place.TopLeft or Place.Top or Place.TopRight ? top : p is Place.Left or Place.Right ? Height / 2 : bottom;
        return new(x, y);
    }

    /// <summary>The screen or the orb changed its size.</summary>
    public void Fit(double width, double height, double size)
    {
        if (width <= 100 || (width == Width && height == Height && size == Size)) return;
        (Width, Height, Size) = (width, height, size);
        if (!IsCarried) Settle(Resolve());
    }

    private Spot Resolve()
    {
        if (Enum.TryParse<Place>(Kept, true, out var place) && Enum.IsDefined(place)) return SpotOf(place);
        var parts = Kept.Split(',');
        return parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            ? Inside(new(x * Width, y * Height)) : SpotOf(Place.Top);
    }

    private Spot Inside(Spot p)
    {
        var edge = 6 + Size / 2;
        return new(Math.Min(Width - edge, Math.Max(edge, p.X)), Math.Min(Height - edge, Math.Max(edge, p.Y)));
    }

    private void Settle(Spot p)
    {
        At = Tail = target = Home = p;
        (Stretch, stretchSpeed, Lean, speed, tailSpeed, IsMoving) = (0, 0, default, default, default, false);
    }

    // MARK: The hand

    public void Lift(Spot at)
    {
        hand = at;
        grip = new(At.X - at.X, At.Y - at.Y);
        target = At;
        IsCarried = IsMoving = true;
    }

    public void Move(Spot to)
    {
        hand = to;
        var free = Inside(new(to.X + grip.X, to.Y + grip.Y));
        var (closest, away) = Magnet(free);
        if (away >= Reach) { (target, Near) = (free, null); return; }
        // Barely felt at the rim, firm close by, and never so firm that the hand cannot leave.
        double t = 1 - away / Reach, pull = t * t * (3 - 2 * t) * 0.9;
        var s = SpotOf(closest);
        target = new(free.X + (s.X - free.X) * pull, free.Y + (s.Y - free.Y) * pull);
        Near = closest;
    }

    public void Drop()
    {
        var free = Inside(new(hand.X + grip.X, hand.Y + grip.Y));
        var (closest, away) = Magnet(free);
        if (away < Reach) (target, Kept) = (SpotOf(closest), closest.ToString());
        else (target, Kept) = (free, string.Create(CultureInfo.InvariantCulture, $"{free.X / Width:0.0000},{free.Y / Height:0.0000}"));
        Near = null;
        Home = target; // Its answers wait where it is going, not where it was.
        IsCarried = false;
    }

    private (Place, double) Magnet(Spot p) => Enum.GetValues<Place>().Select(m => (m, SpotOf(m).To(p))).MinBy(m => m.Item2);

    // MARK: The drop

    /// <summary>Moves it by one frame. False when it has come to rest.</summary>
    public bool Step(double frame)
    {
        if (!IsMoving) return false;
        frame = Math.Clamp(frame, 0.001, 0.04);
        Spot push = default;
        // Small steps keep the springs calm whatever the screen's rate is.
        const int steps = 4;
        var dt = frame / steps;
        for (var i = 0; i < steps; i++)
        {
            // In the hand it follows closely; let go, it glides in and overshoots a little.
            var (k, c) = IsCarried ? (520.0, 36.0) : (150.0, 15.0);
            push = new(k * (target.X - At.X) - c * speed.X, k * (target.Y - At.Y) - c * speed.Y);
            speed = new(speed.X + push.X * dt, speed.Y + push.Y * dt);
            At = new(At.X + speed.X * dt, At.Y + speed.Y * dt);
            var pull = new Spot(190 * (At.X - Tail.X) - 21 * tailSpeed.X, 190 * (At.Y - Tail.Y) - 21 * tailSpeed.Y);
            tailSpeed = new(tailSpeed.X + pull.X * dt, tailSpeed.Y + pull.Y * dt);
            Tail = new(Tail.X + tailSpeed.X * dt, Tail.Y + tailSpeed.Y * dt);
            // Its own spring lets the shape swing past round and back when it stops.
            stretchSpeed += (260 * (Math.Min(0.34, speed.To(default) / 3600) - Stretch) - 11 * stretchSpeed) * dt;
            Stretch += stretchSpeed * dt;
        }
        var fast = speed.To(default);
        if (fast > 30) Angle = Math.Atan2(speed.Y, speed.X);
        double Lag(double v, double now) => now + (Math.Clamp(-v / 26_000, -0.17, 0.17) - now) * (1 - Math.Exp(-frame * 14));
        Lean = new(Lag(push.X, Lean.X), Lag(push.Y, Lean.Y));
        if (IsCarried || fast >= 3 || target.To(At) >= 0.4 || Math.Abs(Stretch) >= 0.004 || Math.Abs(stretchSpeed) >= 0.05 || Tail.To(At) >= 0.8) return true;
        Settle(target);
        return false;
    }

    /// <summary>
    /// A ball that moves: longer along its way, thinner across it, and drawn out to a tail behind. Forty points
    /// around the middle.
    /// </summary>
    public static Spot[] Shape(double radius, double stretch, double angle)
    {
        double along = 1 + stretch, taper = Math.Max(0, stretch) * 0.85, cos = Math.Cos(angle), sin = Math.Sin(angle);
        return [.. Enumerable.Range(0, 40).Select(i =>
        {
            var t = i / 40.0 * 2 * Math.PI;
            double x = radius * along * Math.Cos(t), y = radius / along * Math.Sin(t) * (1 + taper * Math.Cos(t));
            return new Spot(x * cos - y * sin, x * sin + y * cos);
        })];
    }
}
