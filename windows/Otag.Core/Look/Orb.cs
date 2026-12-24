namespace Otag;

public enum Mood { Idle, Working, Question, Muted, Problem }

/// <summary>
/// The light in the orb. Every state only says where five soft lights should be. The lights ease there frame by
/// frame, so one state melts into the next, whatever comes after what. It drifts while it waits, opens into five
/// lights that follow the voice, glows and fades like a lantern while it thinks, bows toward its question, and
/// sinks when it does not listen.
/// </summary>
public sealed class OrbMotion
{
    /// <summary>Places and sizes are parts of the orb's width; y grows downward.</summary>
    public record struct Light(double X, double Y, double W, double H, double Shine);

    public Light[] Lights { get; } = new Light[5];
    public double Color { get; private set; } = 1;
    public double Alarm { get; private set; }
    /// <summary>Nothing moves in a sleeping orb, so it need not be drawn again.</summary>
    public bool IsAsleep { get; private set; }
    public bool IsChanging { get; private set; }

    private double level, t = Random.Shared.NextDouble() * 9;
    private readonly double[] tones = new double[5];
    private double? last;
    /// <summary>Until when the voice still counts as heard: the gaps between words must not close the row of lights.</summary>
    private double hearing;

    public OrbMotion() => Array.Fill(Lights, new Light(0, 0, 0.1, 0.1, 0));

    public void Step(double now, Mood mood, double loud, IReadOnlyList<double> voice, bool still = false)
    {
        var dt = Math.Clamp(now - (last ?? now), 0, 0.05);
        last = now;
        if (!still) t += dt;
        double Ease(double v, double goal, double rate) => v + (goal - v) * (1 - Math.Exp(-dt * rate));
        level = Ease(level, loud, loud > level ? 16 : 5);
        for (var i = 0; i < 5; i++)
        {
            var goal = i < voice.Count ? voice[i] : loud;
            tones[i] = Ease(tones[i], goal, goal > tones[i] ? 18 : 7);
        }
        if (mood is Mood.Idle or Mood.Question && level > 0.16) hearing = now + 0.65;
        var aim = Aim(mood, now < hearing && mood != Mood.Muted);
        IsChanging = false;
        for (var i = 0; i < 5; i++)
        {
            var l = Lights[i];
            Lights[i] = new(Ease(l.X, aim[i].X, 9), Ease(l.Y, aim[i].Y, 9), Ease(l.W, aim[i].W, 9), Ease(l.H, aim[i].H, 9), Ease(l.Shine, aim[i].Shine, 9));
            if (Math.Abs(Lights[i].Shine - aim[i].Shine) > 0.03 || Math.Abs(Lights[i].W - aim[i].W) > 0.03) IsChanging = true;
        }
        Color = Ease(Color, mood == Mood.Muted ? 0.18 : 1, 4);
        Alarm = Ease(Alarm, mood == Mood.Problem ? 1 : 0, 5);
        IsAsleep = mood == Mood.Muted && Math.Abs(Color - 0.18) < 0.004 && Math.Abs(Lights[0].Y - aim[0].Y) < 0.002 && Lights[1].Shine < 0.01;
    }

    private Light[] Aim(Mood mood, bool heard)
    {
        // Lights that are not needed wait, dark, in the middle.
        var l = new Light[5];
        Array.Fill(l, new Light(0, 0, 0.30, 0.30, 0));
        if (heard && mood != Mood.Working)
        {
            for (var i = 0; i < 5; i++) l[i] = new((i - 2) * 0.150, 0, 0.20, 0.20 + tones[i] * 0.74, 1);
            return l;
        }
        switch (mood)
        {
            case Mood.Idle: l[0] = new(Math.Sin(t * 0.62) * 0.13, Math.Sin(t * 1.24) * 0.07, 0.68, 0.68 + Math.Sin(t * 1.5) * 0.03, 1); break;
            case Mood.Working:
                var open = Math.Pow(0.5 - 0.5 * Math.Cos(t * 2.6), 1.4);
                l[0] = new(0, 0, 0.34 + open * 0.52, 0.34 + open * 0.52, 1);
                l[1] = new(0, 0, 0.62 + open * 0.42, 0.62 + open * 0.42, 0.30 + open * 0.25);
                break;
            case Mood.Question:
                var nod = 0.5 + 0.5 * Math.Sin(t * 3.6);
                l[0] = new(0, 0.14 + nod * 0.10, 0.58, 0.52 - nod * 0.04, 1);
                l[1] = new(0, -0.12, 0.34, 0.30, 0.45);
                break;
            case Mood.Muted: l[0] = new(0, 0.36, 0.86, 0.56, 0.85); break;
            case Mood.Problem: var beat = 0.64 + Math.Sin(t * 5) * 0.05; l[0] = new(0, 0, beat, beat, 1); break;
        }
        return l;
    }

    /// <summary>From white heat to orange, five stops from the middle out; red when something is wrong, grey when it sleeps.</summary>
    public (double Offset, double R, double G, double B, double A)[] Stops(double shine)
    {
        (double, double, double)[] warm = [(1, 0.973, 0.918), (1, 0.784, 0.408), (1, 0.455, 0.149), (1, 0.29, 0.165), (1, 0.29, 0.165)];
        (double, double, double)[] red = [(1, 0.90, 0.88), (1, 0.52, 0.45), (0.90, 0.20, 0.22), (0.72, 0.10, 0.18), (0.72, 0.10, 0.18)];
        double[] clear = [1, 1, 1, 0.35, 0], offsets = [0, 0.30, 0.62, 0.84, 1];
        return [.. Enumerable.Range(0, 5).Select(i =>
        {
            double Mix(double a, double b, double part) => a + (b - a) * part;
            double r = Mix(warm[i].Item1, red[i].Item1, Alarm), g = Mix(warm[i].Item2, red[i].Item2, Alarm), b = Mix(warm[i].Item3, red[i].Item3, Alarm);
            var grey = r * 0.2126 + g * 0.7152 + b * 0.0722;
            return (offsets[i], Mix(grey, r, Color), Mix(grey, g, Color), Mix(grey, b, Color), clear[i] * Math.Clamp(shine, 0, 1));
        })];
    }
}
