namespace Otag;

/// <summary>The thread that owns the windows and everything that is not said to run elsewhere.</summary>
public interface IMain
{
    void Post(Action action);
    /// <summary>Runs later on that thread, unless it is disposed before.</summary>
    IDisposable After(double seconds, Action action);
    /// <summary>Asks something on that thread and waits for the answer.</summary>
    T Ask<T>(Func<T> question);
    DateTime Now { get; }
}

public readonly record struct Spot(double X, double Y)
{
    public double To(Spot other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));
}

/// <summary>A place on the screen in real pixels, from the top left of the main screen.</summary>
public readonly record struct Box(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double Area => W * H;
    public Spot Center => new(X + W / 2, Y + H / 2);
    public bool IsEmpty => W <= 0 || H <= 0;
    public bool Contains(Spot p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;
    public bool Touches(Box o) => o.X < Right && X < o.Right && o.Y < Bottom && Y < o.Bottom;
    public Box Grow(double dx, double dy) => new(X - dx, Y - dy, W + 2 * dx, H + 2 * dy);
    public Box And(Box o)
    {
        double x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
        return new Box(x, y, Math.Max(0, Math.Min(Right, o.Right) - x), Math.Max(0, Math.Min(Bottom, o.Bottom) - y));
    }
    /// <summary>How far a point is from the edge; 0 inside.</summary>
    public double Away(Spot p) => new Spot(Math.Max(Math.Max(X - p.X, 0), p.X - Right), Math.Max(Math.Max(Y - p.Y, 0), p.Y - Bottom)).To(new Spot(0, 0));
}
