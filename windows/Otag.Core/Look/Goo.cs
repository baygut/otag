namespace Otag;

/// <summary>The skin between two drops that are about to part, as liquids have it.</summary>
public static class Goo
{
    /// <summary>
    /// Two curves, each as start, two handles and end, that join two circles. Null when they are too far apart or one
    /// lies inside the other.
    /// </summary>
    public static (Spot A, Spot AB1, Spot AB2, Spot B, Spot C, Spot CD1, Spot CD2, Spot D)? Neck(Spot one, double r1, Spot two, double r2, double reach)
    {
        var d = one.To(two);
        if (r1 <= 0 || r2 <= 0 || d > reach || d <= Math.Abs(r1 - r2)) return null;
        double u1 = 0, u2 = 0;
        if (d < r1 + r2)
        {
            u1 = Math.Acos((r1 * r1 + d * d - r2 * r2) / (2 * r1 * d));
            u2 = Math.Acos((r2 * r2 + d * d - r1 * r1) / (2 * r2 * d));
        }
        double between = Math.Atan2(two.Y - one.Y, two.X - one.X), spread = Math.Acos(Math.Clamp((r1 - r2) / d, -1, 1));
        const double v = 0.5;
        double a1 = between + u1 + (spread - u1) * v, a2 = between - u1 - (spread - u1) * v;
        double b1 = between + Math.PI - u2 - (Math.PI - u2 - spread) * v, b2 = between - Math.PI + u2 + (Math.PI - u2 - spread) * v;
        static Spot On(Spot c, double angle, double r) => new(c.X + r * Math.Cos(angle), c.Y + r * Math.Sin(angle));
        Spot p1 = On(one, a1, r1), p2 = On(one, a2, r1), p3 = On(two, b1, r2), p4 = On(two, b2, r2);
        var pull = Math.Min(v * 2.4, p1.To(p3) / (r1 + r2)) * Math.Min(1, d * 2 / (r1 + r2));
        double h1 = r1 * pull, h2 = r2 * pull;
        return (p1, On(p1, a1 - Math.PI / 2, h1), On(p3, b1 + Math.PI / 2, h2), p3, p4, On(p4, b2 - Math.PI / 2, h2), On(p2, a2 + Math.PI / 2, h1), p2);
    }
}
