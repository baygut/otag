using System.Runtime.InteropServices;

namespace Otag.Win;

/// <summary>The mouse and the keyboard. Every event carries a mark, so that Otag does not take its own hand for the user's.</summary>
internal static class Hands
{
    public static readonly nuint Mark = 0x4F746167; // "Otag"

    public static Spot Mouse => Native.GetCursorPos(out var at) ? new(at.X, at.Y) : default;

    private static unsafe bool Send(params ReadOnlySpan<Native.Input> inputs)
    {
        fixed (Native.Input* first = inputs) return Native.SendInput((uint)inputs.Length, first, Marshal.SizeOf<Native.Input>()) == inputs.Length;
    }

    private static Native.Input MouseEvent(uint flags, int x = 0, int y = 0, int data = 0) =>
        new() { Type = Native.TypeMouse, Data = new() { Mouse = new() { Dx = x, Dy = y, Data = data, Flags = flags, Extra = Mark } } };

    private static Native.Input KeyEvent(ushort key, ushort scan, uint flags) =>
        new() { Type = Native.TypeKey, Data = new() { Key = new() { Key = key, Scan = scan, Flags = flags, Extra = Mark } } };

    public static bool Move(Spot to)
    {
        int left = Native.GetSystemMetrics(76), top = Native.GetSystemMetrics(77), width = Native.GetSystemMetrics(78), height = Native.GetSystemMetrics(79);
        return Send(MouseEvent(Native.MouseMove | Native.Absolute | Native.AllScreens, MousePlaces.Normal(to.X, left, width), MousePlaces.Normal(to.Y, top, height)));
    }

    public static string? Click(Spot at, MouseButton button, int count)
    {
        var (down, up) = button == MouseButton.Left ? (Native.LeftDown, Native.LeftUp) : (Native.RightDown, Native.RightUp);
        if (!Move(at)) return Refused;
        Thread.Sleep(12);
        for (var i = 0; i < count; i++)
        {
            if (!Send(MouseEvent(down))) return Refused;
            Thread.Sleep(10);
            Send(MouseEvent(up));
            Thread.Sleep(10);
        }
        return null;
    }

    /// <summary>Windows drops input that goes to a program with more rights, or to its own sign-in screens.</summary>
    private const string Refused = "Windows did not take the click or key; the app may run as administrator";

    /// <summary>
    /// Takes hold of what is at one point and lets it go at another, at a hand's pace: apps only notice a drag that
    /// starts slowly, passes over things and rests a moment before it ends.
    /// </summary>
    public static void Drag(Spot a, Spot b)
    {
        var before = Mouse;
        Move(a);
        Thread.Sleep(60);
        Send(MouseEvent(Native.LeftDown));
        try
        {
            Thread.Sleep(160);
            var length = Math.Max(1, a.To(b));
            // Windows starts a drag after a few pixels.
            for (var i = 1; i <= 5; i++) { Move(new(a.X + (b.X - a.X) / length * i * 3, a.Y + (b.Y - a.Y) / length * i * 3)); Thread.Sleep(18); }
            for (var i = 1; i <= 34; i++)
            {
                double t = i / 34.0, eased = t * t * (3 - 2 * t);
                Move(new(a.X + (b.X - a.X) * eased, a.Y + (b.Y - a.Y) * eased));
                Thread.Sleep(16);
            }
            for (var i = 0; i < 6; i++) { Move(new(b.X + (i % 2 == 0 ? 1 : 0), b.Y)); Thread.Sleep(40); }
            Move(b);
            Thread.Sleep(60);
        }
        finally { Send(MouseEvent(Native.LeftUp)); } // Never leave the button held down.
        Thread.Sleep(120);
        Move(before);
    }

    public static void Wheel(int units) => Send(MouseEvent(Native.WheelTurn, data: units));

    /// <summary>Whole notches, softly one after the other: every app knows those.</summary>
    public static void Scroll(bool up, int pages, Box? over)
    {
        var before = Mouse;
        // The wheel acts on whatever is under the mouse, so go there and come back.
        if (over is { } place) { Move(place.Center); Thread.Sleep(30); }
        var notches = Math.Clamp(pages, 1, 10) * 5;
        for (var i = 0; i < notches; i++) { Wheel(up ? 120 : -120); Thread.Sleep(pages > 3 ? 8 : 22); }
        if (over is null) return;
        Thread.Sleep(60);
        Move(before);
    }

    public static void Type(string text)
    {
        // Some apps handle one key at a time; long texts go in small pieces.
        var step = text.Length <= 200 ? 1 : 16;
        for (var i = 0; i < text.Length;)
        {
            var end = Math.Min(i + step, text.Length);
            // Never split a pair (an emoji) across two events.
            if (end < text.Length && char.IsHighSurrogate(text[end - 1])) end++;
            var inputs = new Native.Input[(end - i) * 2];
            for (var k = i; k < end; k++)
            {
                inputs[(k - i) * 2] = KeyEvent(0, text[k], Native.Unicode);
                inputs[(k - i) * 2 + 1] = KeyEvent(0, text[k], Native.Unicode | Native.KeyUp);
            }
            Send(inputs);
            Thread.Sleep(step == 1 ? 3 : 8);
            i = end;
        }
    }

    public static string? Keys(string combination)
    {
        if (KeyStroke.Parse(combination) is not { } stroke) return $"unknown key {combination}";
        var (key, held) = (stroke.Key, stroke.Held.ToList());
        if (stroke.Sign != '\0')
        {
            // Where a sign lies depends on the keyboard of the app in front.
            var layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _));
            var found = Native.VkKeyScanExW(stroke.Sign, layout);
            if (found == -1) return $"this keyboard has no {stroke.Sign}";
            key = (ushort)(found & 0xFF);
            if ((found & 0x100) != 0 && !held.Contains(KeyStroke.Shift)) held.Add(KeyStroke.Shift);
            if ((found & 0x200) != 0 && !held.Contains(KeyStroke.Ctrl)) held.Add(KeyStroke.Ctrl);
            if ((found & 0x400) != 0 && !held.Contains(KeyStroke.Alt)) held.Add(KeyStroke.Alt);
        }
        List<Native.Input> inputs = [.. held.Select(h => Press(h, false)), Press(key, false), Press(key, true), .. Enumerable.Reverse(held).Select(h => Press(h, true))];
        var isTaken = true;
        // One at a time: some apps look at the held keys a moment after the key itself.
        foreach (var input in inputs) { isTaken &= Send(input); Thread.Sleep(6); }
        return isTaken ? null : Refused;
    }

    private static Native.Input Press(ushort key, bool up) =>
        KeyEvent(key, (ushort)Native.MapVirtualKeyW(key, 0), (up ? Native.KeyUp : 0) | (KeyStroke.IsGrey(key) ? Native.GreyKey : 0));

    /// <summary>An input that does nothing. Windows lets only the program that got the last input bring a window to the front.</summary>
    public static void Nudge() => Send(MouseEvent(0));
}
