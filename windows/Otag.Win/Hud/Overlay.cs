using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Otag.Win;

/// <summary>
/// A window without a frame that floats over everything and never takes the front app's place. Where nothing is
/// drawn, clicks go through to the app behind it: Windows does that by itself for windows of this kind.
/// </summary>
internal class Overlay : Window
{
    private readonly long style;
    public nint Handle { get; private set; }

    /// <param name="clicks">False when the mouse goes through all of it.</param>
    public Overlay(bool clicks = true)
    {
        style = Native.ToolWindow | Native.NoActivate | (clicks ? 0 : Native.Transparent);
        (WindowStyle, ResizeMode, AllowsTransparency, Background) = (WindowStyle.None, ResizeMode.NoResize, true, Brushes.Transparent);
        (ShowInTaskbar, ShowActivated, Topmost, Focusable) = (false, false, true, false);
        (WindowStartupLocation, Left, Top) = (WindowStartupLocation.Manual, 0, 0);
        UseLayoutRounding = true;
        Title = "Otag";
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Handle = new WindowInteropHelper(this).Handle;
        Native.AddExStyle(Handle, style, Native.AppWindow);
    }

    /// <summary>Whether the mouse may touch it.</summary>
    public void TakeClicks(bool on) { if (Handle != 0) Native.AddExStyle(Handle, on ? 0 : Native.Transparent, on ? Native.Transparent : 0); }

    /// <summary>For a moment it is a normal window, so that somebody can write in it.</summary>
    public void TakeKeys()
    {
        Native.AddExStyle(Handle, 0, Native.NoActivate);
        Activate();
    }

    public void GiveKeysBack() { if (Handle != 0) Native.AddExStyle(Handle, Native.NoActivate); }

    /// <summary>Puts its corner at a place in real pixels.</summary>
    public void PutAt(double x, double y)
    {
        if (Handle == 0) new WindowInteropHelper(this).EnsureHandle();
        Native.SetWindowPos(Handle, 0, (int)Math.Round(x), (int)Math.Round(y), 0, 0, Native.NoSize | Native.NoZOrder | Native.NoActivation);
    }

    /// <summary>Above all others of its kind. Drawings are shown first and Otag's own words after them.</summary>
    public void Raise() { if (Handle != 0 && IsVisible) Native.SetWindowPos(Handle, Native.TopMost, 0, 0, 0, 0, Native.NoSize | Native.NoMove | Native.NoActivation); }

    private int fading;

    public void FadeIn(double seconds = 0.2)
    {
        fading++;
        if (!IsVisible) { Opacity = 0; Show(); }
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(seconds)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    public void FadeOut(Action? then = null, double seconds = 0.25)
    {
        if (!IsVisible) { then?.Invoke(); return; }
        var mine = ++fading;
        var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(seconds));
        // Something newer may have started; then this end no longer counts.
        fade.Completed += (_, _) => { if (fading == mine) { Hide(); then?.Invoke(); } };
        BeginAnimation(OpacityProperty, fade);
    }
}
