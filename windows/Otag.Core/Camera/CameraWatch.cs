namespace Otag;

/// <summary>One picture from the camera: its light, for watching, and a way to make a JPEG of it when it is wanted.</summary>
public sealed record CameraFrame(byte[] Light, int Width, int Height, int Stride, Func<byte[]?> Jpeg);

/// <summary>
/// Decides when a look is worth taking: when something is steady and sharp, sooner when there is text. Not safe for
/// several threads at once. Time is in seconds, from any start.
/// </summary>
public sealed class CameraWatch
{
    private bool wanted;
    private double opened, since, steadyFrom, sharpest;
    private byte[] small = [];
    private (byte[] Small, int Letters, double Sharp)? sent;

    /// <summary>How many letters the picture holds. Found out by Windows' own text recognition; nothing of it is shown or kept.</summary>
    public int Letters { get; set; }

    public void Open(double now) => (wanted, opened, since, steadyFrom, sharpest, small, sent, Letters) = (false, now, now, now, 0, [], null, 0);

    public void Want(double now, bool again)
    {
        (wanted, since) = (true, now);
        if (again) (steadyFrom, sharpest) = (now, 0);
    }

    public void Rest() => wanted = false;

    /// <summary>Whether this picture is the one to look at. True only once for each <see cref="Want"/>.</summary>
    public bool Look(CameraFrame frame, double now)
    {
        var (next, sharp) = Measure(frame);
        // A camera needs a moment to find its light.
        if (now - opened <= 0.6) { (small, steadyFrom) = (next, now); return false; }
        if (Changed(next, small) > 45) (steadyFrom, sharpest) = (now, 0);
        small = next;
        // The best of the last second or so; what was there before must not set the bar.
        sharpest = Math.Max(sharp, sharpest * 0.96);
        if (!wanted) return false;
        double steady = now - steadyFrom, waited = now - since;
        if (sent is { } s)
        {
            // The same picture again would only get the same answer.
            var isNew = Changed(next, s.Small) > 14 || Letters > s.Letters * 13 / 10 + 8 || sharp > s.Sharp * 1.35;
            if (!isNew && waited <= 7) return false;
        }
        // Text is what most looks are for, so it counts at once; a thing or an empty desk has to stay longer.
        var ready = steady > (Letters >= 12 ? 0.35 : 1.0) && sharp > sharpest * 0.9;
        if (!ready && waited <= 8) return false;
        (wanted, sent) = (false, (next, Letters, sharp));
        Log.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"  camera look after {waited:0.0} s: {Letters} letters, steady {steady:0.0} s"));
        return true;
    }

    /// <summary>A small grey copy, to notice movement, and how strongly neighbouring points differ: blur evens them out.</summary>
    internal static (byte[] Small, double Sharp) Measure(CameraFrame f)
    {
        var (p, w, h, row) = (f.Light, f.Width, f.Height, f.Stride);
        if (w < 96 || h < 54 || p.Length < row * (h - 1) + w) return ([], 0);
        var small = new byte[32 * 18];
        for (var y = 0; y < 18; y++)
            for (var x = 0; x < 32; x++)
            {
                var sum = 0;
                for (var dy = 0; dy < 3; dy++)
                    for (var dx = 0; dx < 3; dx++) sum += p[(y * 3 + dy) * (h - 1) / 54 * row + (x * 3 + dx) * (w - 1) / 96];
                small[y * 32 + x] = (byte)(sum / 9);
            }
        long total = 0, n = 0;
        for (var y = h / 8; y < h * 7 / 8; y += 6)
            for (var x = w / 8; x < w * 7 / 8 - 2; x += 5)
            {
                var d = p[y * row + x] - p[y * row + x + 2];
                total += d * d;
                n++;
            }
        return (small, n == 0 ? 0 : (double)total / n);
    }

    /// <summary>How many of the 576 fields look different. Counting fields finds a small thing that an average would hide.</summary>
    internal static int Changed(byte[] a, byte[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return 576;
        var n = 0;
        for (var i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 22) n++;
        return n;
    }
}
