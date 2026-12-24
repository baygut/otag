using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Otag.Win;

/// <summary>
/// The orb on the screen. A click pauses or resumes listening. Held for a moment it lifts off and follows the hand.
/// </summary>
internal sealed class OrbWindow : Overlay
{
    private readonly Carry carry;
    private readonly Stage stage;
    private readonly OrbView orb;
    private readonly DispatcherTimer hold = new() { Interval = TimeSpan.FromSeconds(0.28) };
    private readonly List<Magnet> magnets = [];
    private Point? pressed;
    private bool isWide;

    public OrbWindow(Stage stage, HudState hud, Carry carry)
    {
        (this.stage, this.carry) = (stage, carry);
        orb = new OrbView { Mood = () => hud.Mood, Voice = () => hud.Sound, Carry = carry, Running = () => hud.Running, OnMoved = Follow };
        Content = orb;
        hold.Tick += (_, _) => { hold.Stop(); if (pressed is not null) Lift(); };
        MouseLeftButtonDown += (_, e) => { pressed = e.GetPosition(this); CaptureMouse(); hold.Start(); };
        MouseMove += (_, e) => Moved(e.GetPosition(this));
        MouseLeftButtonUp += (_, _) => Released(false);
        LostMouseCapture += (_, _) => Released(true);
        SetTexts();
    }

    public void SetTexts()
    {
        orb.ToolTip = Texts.L("Tıkla: sustur veya dinlet. Basılı tut: taşı.", "Click to pause or listen. Hold to move.");
        AutomationProperties.SetName(this, "Otag");
    }

    public void Wake() => orb.Wake();

    /// <summary>At rest the window is hardly larger than the orb; while it moves there must be room for its tail.</summary>
    public void Fit(double size, bool wide)
    {
        orb.Size = size;
        isWide = wide;
        Width = Height = wide ? size * 6 : Math.Ceiling(size * 1.7);
        Place();
    }

    private void Place()
    {
        var at = stage.ToPixels(carry.At);
        var half = Width * stage.Scale / 2;
        PutAt(at.X - half, at.Y - half);
    }

    private void Follow()
    {
        if (isWide && !carry.IsMoving)
        {
            foreach (var magnet in magnets) magnet.FadeOut(magnet.Close);
            magnets.Clear();
            Fit(carry.Size, false);
            return;
        }
        Place();
        foreach (var magnet in magnets) magnet.Pull(carry.IsCarried ? carry.Near == magnet.Place : null);
    }

    // MARK: The hand

    private Spot Hand => stage.FromPixels(Hands.Mouse);

    private void Moved(Point to)
    {
        if (carry.IsCarried) { carry.Move(Hand); orb.Wake(); return; }
        // Pulling already says what they want.
        if (pressed is { } from && (to - from).Length > 12) { hold.Stop(); Lift(); }
    }

    private void Lift() => Guard.Run("lifting the orb", () =>
    {
        foreach (var old in magnets) old.Close();
        magnets.Clear();
        carry.Lift(Hand);
        foreach (var place in Enum.GetValues<Carry.Place>())
        {
            var magnet = new Magnet(place, carry.Size);
            magnets.Add(magnet);
            var at = stage.ToPixels(carry.SpotOf(place));
            magnet.PutAt(at.X - magnet.Width * stage.Scale / 2, at.Y - magnet.Height * stage.Scale / 2);
            magnet.FadeIn();
        }
        Fit(carry.Size, true);
        Raise();
        orb.Wake();
        stage.Lifted();
    });

    private void Released(bool isLost)
    {
        hold.Stop();
        var (wasPressed, wasCarried) = (pressed is not null, carry.IsCarried);
        pressed = null;
        if (wasCarried) { carry.Drop(); orb.Wake(); stage.Dropped(); }
        // Letting go of the mouse calls this once more, so everything is settled before.
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (wasPressed && !wasCarried && !isLost) stage.Clicked();
    }

    /// <summary>A place that pulls: a small drop that swells when the orb comes near.</summary>
    private sealed class Magnet : Overlay
    {
        private const double Small = 14;
        public Carry.Place Place { get; }
        private readonly Ellipse drop = new()
        {
            Width = Small, Height = Small, Fill = Theme.Brush(0x2A211B, 0.75), Stroke = Theme.Brush(0xFFFFFF, 0.3), StrokeThickness = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        private readonly double large;
        private bool? isNear = false;

        public Magnet(Carry.Place place, double size) : base(clicks: false)
        {
            (Place, large) = (place, size * 0.9);
            Width = Height = size * 1.3;
            Content = new Grid { Children = { drop } };
        }

        public void Pull(bool? near)
        {
            if (near == isNear) return;
            isNear = near;
            // An overshoot below zero would be no size, so the last way is a plain one.
            var grow = new DoubleAnimation(near == true ? large : near == false ? Small : 0, TimeSpan.FromSeconds(0.3)) { EasingFunction = near == true ? new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } : null };
            drop.BeginAnimation(WidthProperty, grow);
            drop.BeginAnimation(HeightProperty, grow);
        }
    }
}
