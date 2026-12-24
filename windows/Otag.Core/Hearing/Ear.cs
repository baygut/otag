namespace Otag;

/// <summary>
/// Finds sentences in the sound of the microphone: where a voice begins, where it makes a pause, and where it is
/// over. Takes 16 kHz sound. Time is counted in sound, so it does not matter how busy the PC is. One thread.
/// </summary>
public sealed class Ear
{
    public const int Rate = 16000;
    private const int Longest = 60 * Rate;
    /// <summary>A little earlier than the first loud moment, or the first consonant is lost.</summary>
    private const int Before = 6400;

    public enum Signs
    {
        None,
        /// <summary>Somebody began to speak.</summary>
        Began,
        /// <summary>It was a noise, not words.</summary>
        Nothing,
        /// <summary>A first quiet moment: a good time to start recognizing, as the answer is then mostly ready when the pause ends.</summary>
        Dip,
        /// <summary>The sentence is over.</summary>
        Over,
        /// <summary>They have spoken for long without a pause; with a video playing there may never be one.</summary>
        Long,
    }

    private readonly List<float> sound = [];
    private double noise = 0.005;
    private long taken, firstLoud = -1, lastLoud, loudFor, lastLong;
    private long dippedAt = -1;

    /// <summary>While the page flows, a lone "dur" must be known at once.</summary>
    public bool IsHurried { get; set; }
    public bool IsSpeaking => firstLoud >= 0;
    /// <summary>How long the voice was heard, without the pauses, in seconds.</summary>
    public double Voiced => loudFor / (double)Rate;
    /// <summary>From the first loud moment to the last one.</summary>
    public double Length => firstLoud < 0 ? 0 : (lastLoud - firstLoud) / (double)Rate;
    /// <summary>Since the last loud moment.</summary>
    public double Quiet => (taken - lastLoud) / (double)Rate;
    /// <summary>Changes whenever the voice goes on, so that an early result can be told from an outdated one.</summary>
    public long Mark => lastLoud;

    /// <summary>How long a pause ends a command. People stop to think in a long sentence, rarely in a short one.</summary>
    private double Pause => IsHurried ? 0.3 : Length < 1.6 ? 0.8 : 1.3;
    private double DipAfter => IsHurried ? 0.16 : 0.35;

    /// <summary>A shorter sound than this is a click, a cough or a key, not a word.</summary>
    private const double Shortest = 0.12;

    public Signs Take(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty) return Signs.None;
        double sum = 0;
        foreach (var s in samples) sum += s * s;
        var level = Math.Sqrt(sum / samples.Length);
        // The floor drops at once and rises slowly, so it follows the room and not the voice.
        noise = level < noise ? Math.Max(level, 0.0005) : noise * Math.Pow(1.002, samples.Length / 682.0);
        sound.AddRange(samples);
        taken += samples.Length;
        var sign = Signs.None;
        if (level > Math.Max(noise * 3, 0.004))
        {
            if (firstLoud < 0) { firstLoud = lastLong = taken - samples.Length; loudFor = 0; sign = Signs.Began; }
            lastLoud = taken;
            loudFor += samples.Length;
            dippedAt = -1;
        }
        Trim();
        if (firstLoud < 0 || sign == Signs.Began) return sign;
        if (Quiet > Pause || Length > 50)
        {
            if (Voiced < Shortest) { Clear(); return Signs.Nothing; }
            return Signs.Over;
        }
        if (dippedAt < 0 && Quiet > DipAfter && Voiced >= Shortest) { dippedAt = taken; return Signs.Dip; }
        if (taken - lastLong > 3 * Rate && Length > 4) { lastLong = taken; return Signs.Long; }
        return Signs.None;
    }

    /// <summary>The sentence so far, with a little before it.</summary>
    public float[] Sentence()
    {
        if (firstLoud < 0) return [];
        var from = (int)Math.Max(0, sound.Count - (taken - firstLoud) - Before);
        return [.. sound[from..]];
    }

    /// <summary>The last few seconds, to look for a command at the end of long speech.</summary>
    public float[] Tail(double seconds) => [.. sound[Math.Max(0, sound.Count - (int)(seconds * Rate))..]];

    /// <summary>The sentence was handed over; what follows is a new one.</summary>
    public void Clear() { firstLoud = dippedAt = -1; loudFor = 0; }

    public void Forget() { Clear(); sound.Clear(); }

    private void Trim() { if (sound.Count > Longest + Rate) sound.RemoveRange(0, sound.Count - Longest); }
}

/// <summary>Brings sound from any rate and number of channels to 16 kHz in one channel.</summary>
public sealed class Resampler(int rate, int channels)
{
    private double position, sum;
    private int count;
    private float last;

    /// <summary>Averages what falls into one new sample, which keeps higher tones from folding back into the voice.</summary>
    public float[] Convert(ReadOnlySpan<float> interleaved)
    {
        var made = new List<float>(interleaved.Length / channels * Ear.Rate / rate + 2);
        var step = (double)Ear.Rate / rate;
        for (var i = 0; i + channels <= interleaved.Length; i += channels)
        {
            float mono = 0;
            for (var c = 0; c < channels; c++) mono += interleaved[i + c];
            mono /= channels;
            sum += mono;
            count++;
            position += step;
            while (position >= 1)
            {
                made.Add(count > 0 ? (float)(sum / count) : last + (mono - last) * (float)(1 - (position - 1) / step));
                (sum, count) = (0, 0);
                position -= 1;
            }
            last = mono;
        }
        return [.. made];
    }
}

/// <summary>Splits sound into five bands of a voice, from its hum to its hiss, 0 to 1 each. For the orb.</summary>
public sealed class Tones
{
    private const int Count = 512;
    private static readonly double[] Edges = [90, 260, 620, 1400, 3000, 6800];
    /// <summary>High tones carry far less energy, so they are lifted to move as much as the low ones.</summary>
    private static readonly double[] Lift = [0, 3, 8, 13, 17];
    private readonly float[] recent = new float[Count];

    /// <summary>How loud it is, and the bands, for 16 kHz sound.</summary>
    public (double Level, double[] Bands) Measure(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty) return (0, new double[5]);
        double sum = 0;
        foreach (var s in samples) sum += s * s;
        var level = Math.Clamp((20 * Math.Log10(Math.Max(Math.Sqrt(sum / samples.Length), 1e-6)) + 50) / 38, 0, 1);
        if (samples.Length >= Count) samples[^Count..].CopyTo(recent);
        else { recent.AsSpan(samples.Length).ToArray().CopyTo(recent, 0); samples.CopyTo(recent.AsSpan(Count - samples.Length)); }
        double[] re = new double[Count], im = new double[Count];
        for (var i = 0; i < Count; i++) re[i] = recent[i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Count)) * 1.63;
        Fourier(re, im);
        var bands = new double[5];
        for (var b = 0; b < 5; b++)
        {
            int from = Math.Max(1, (int)(Edges[b] / Ear.Rate * Count)), to = Math.Min(Count / 2, Math.Max(from + 1, (int)(Edges[b + 1] / Ear.Rate * Count)));
            double power = 0;
            for (var k = from; k < to; k++) power += 4 * (re[k] * re[k] + im[k] * im[k]);
            bands[b] = Math.Clamp((10 * Math.Log10(power / ((double)Count * Count) + 1e-10) + Lift[b] + 54) / 38, 0, 1);
        }
        return (level, bands);
    }

    private static void Fourier(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var len = 2; len <= n; len <<= 1)
        {
            double angle = -2 * Math.PI / len, wr = Math.Cos(angle), wi = Math.Sin(angle);
            for (var i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (var k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = i + k + len / 2;
                    double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                    (re[b], im[b]) = (re[a] - xr, im[a] - xi);
                    (re[a], im[a]) = (re[a] + xr, im[a] + xi);
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }
}
