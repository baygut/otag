using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Otag.Win;

/// <summary>
/// Otag on the screen: its orb, what it says, and the cards it lays out. Answers stand below the orb in the upper part
/// of the screen, above it in the lower, open towards the middle, and are always all on the screen.
/// </summary>
internal sealed class Stage
{
    /// <summary>Half of the width that is kept free for what it says.</summary>
    private const double Half = 232;

    public Carry Carry { get; }
    /// <summary>How many real pixels a unit of the windows has on the main screen.</summary>
    public double Scale { get; private set; } = 1;
    public Action OnClick { get; init; } = () => { };
    public Action<string> OnTyped { get; init; } = _ => { };
    public Action<string> OnChoice { get; init; } = _ => { };
    public Action<Job, bool> OnDecision { get; init; } = (_, _) => { };
    /// <summary>The orb came to rest somewhere else.</summary>
    public Action OnPlaced { get; init; } = () => { };

    private readonly HudState hud;
    private readonly CameraControl camera;
    private readonly Settings settings;
    private readonly OrbWindow orb;
    private readonly SayWindow say = new();
    private readonly TypingWindow typing;
    private readonly Overlay stack = new() { SizeToContent = SizeToContent.WidthAndHeight };
    private readonly StackPanel column = new() { Orientation = Orientation.Vertical };
    private readonly ScrollViewer scroller;
    private Box area = new(0, 0, 1920, 1040);

    public Stage(HudState hud, CameraControl camera, Settings settings)
    {
        (this.hud, this.camera, this.settings) = (hud, camera, settings);
        Carry = new Carry(settings.OrbPlace);
        orb = new OrbWindow(this, hud, Carry);
        typing = new TypingWindow(text => { hud.StopTyping(); if (text.Length > 0) OnTyped(text); });
        scroller = new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        stack.Content = scroller;
        stack.Deactivated += (_, _) => stack.GiveKeysBack();
        foreach (var window in (Overlay[])[say, stack, typing]) window.SizeChanged += (_, _) => Arrange();
        SystemEvents.DisplaySettingsChanged += OnScreens;
        SystemEvents.UserPreferenceChanged += OnPreference;
    }

    // The taskbar moved, a screen came or went. Comes on a thread of Windows.
    private void OnScreens(object? sender, EventArgs e) => orb.Dispatcher.BeginInvoke(() => Guard.Run("fitting to the screen", Fit));
    private void OnPreference(object sender, UserPreferenceChangedEventArgs e) { if (e.Category == UserPreferenceCategory.Desktop) OnScreens(sender, e); }

    public void Show()
    {
        Fit();
        orb.Show();
        orb.Raise();
        Refresh();
    }

    public void Fit()
    {
        if (Native.Screens().FirstOrDefault() is { } main) (area, Scale) = (main.Work, main.Scale);
        Carry.Fit(area.W / Scale, area.H / Scale, settings.Orb);
        if (!Carry.IsMoving) orb.Fit(settings.Orb, false);
        orb.SetTexts();
        Arrange();
    }

    public Spot ToPixels(Spot p) => new(area.X + p.X * Scale, area.Y + p.Y * Scale);
    public Spot FromPixels(Spot p) => new((p.X - area.X) / Scale, (p.Y - area.Y) / Scale);

    // MARK: From the orb

    public void Clicked() => OnClick();
    public void Lifted() { say.Hide(); stack.Hide(); }
    public void Dropped() { settings.OrbPlace = Carry.Kept; Refresh(); OnPlaced(); }

    public void StartTyping() { hud.StartTyping(); typing.Open(); }

    // MARK: What is shown

    private readonly Dictionary<object, FrameworkElement> views = [];
    private CameraView? eye;

    /// <summary>A live picture from the camera, on its own thread.</summary>
    public void Picture(byte[] pixels, int width, int height) => eye?.Take(pixels, width, height);

    /// <summary>Brings the windows in line with the state. Views that stay keep what was ticked or written on them.</summary>
    public void Refresh()
    {
        orb.Wake();
        if (Carry.IsCarried) return;
        if (hud.IsTyping) say.Hide(); else say.Show(hud);

        List<(object Key, Func<FrameworkElement> Make)> wanted = [];
        if (camera.IsOpen) wanted.Add(("camera", () => eye = new CameraView(camera.Cancel)));
        else eye = null;
        foreach (var job in hud.Approvals.Take(2))
            if (job.Approval is { } approval) wanted.Add(($"{job.Id}/{approval.Request}", () => ApprovalView.Of(job, approval, yes => OnDecision(job, yes))));
        foreach (var card in hud.Cards) wanted.Add((card.Id, () => new CardView(card, () => hud.Close(card.Id), line => { hud.Close(card.Id); OnChoice(line); }, stack.TakeKeys)));
        var isNew = false;
        foreach (var gone in views.Keys.Where(k => !wanted.Any(w => w.Key.Equals(k))).ToList()) views.Remove(gone);
        foreach (var (key, make) in wanted) if (!views.ContainsKey(key)) { views[key] = make(); isNew = true; }
        eye?.Show(camera);

        // The newest stands next to the orb.
        var order = wanted.Select(w => views[w.Key]).ToList();
        if (IsAbove) order.Reverse();
        if (!column.Children.Cast<UIElement>().SequenceEqual(order))
        {
            column.Children.Clear();
            foreach (var view in order) { view.Margin = new(0, column.Children.Count == 0 ? 0 : 12, 0, 0); column.Children.Add(view); }
        }
        if (order.Count == 0) stack.FadeOut();
        else if (isNew || !stack.IsVisible) { stack.FadeIn(); if (IsAbove) scroller.ScrollToEnd(); else scroller.ScrollToHome(); }
        Arrange();
        if (isNew) Raise();
    }

    /// <summary>Puts Otag's own words above its drawings again.</summary>
    public void Raise() { foreach (var window in (Overlay[])[stack, say, orb, typing]) window.Raise(); }

    /// <summary>In the lower part of the screen everything stands above the orb.</summary>
    private bool IsAbove => Carry.Home.Y > Carry.Height * 0.55;

    private void Arrange()
    {
        var home = Carry.Home;
        var gap = settings.Orb / 2 + 12;
        var free = Math.Max(120, IsAbove ? home.Y - gap : Carry.Height - home.Y - gap);
        scroller.MaxHeight = Math.Max(120, free - (say.IsVisible ? say.ActualHeight + 12 : 0));
        var from = gap;
        foreach (var window in (Overlay[])[hud.IsTyping ? typing : say, stack])
        {
            if (!window.IsVisible || window.ActualWidth <= 0) continue;
            // To the side where there is room, and never past an edge.
            var x = home.X < Half - 20 ? home.X - settings.Orb / 2 : home.X > Carry.Width - Half + 20 ? home.X + settings.Orb / 2 - window.ActualWidth : home.X - window.ActualWidth / 2;
            x = Math.Clamp(x, 6, Math.Max(6, Carry.Width - window.ActualWidth - 6));
            var y = IsAbove ? home.Y - from - window.ActualHeight : home.Y + from;
            var at = ToPixels(new(x, Math.Max(0, y)));
            window.PutAt(at.X, at.Y);
            from += window.ActualHeight + 12;
        }
    }

    public void Close()
    {
        SystemEvents.DisplaySettingsChanged -= OnScreens;
        SystemEvents.UserPreferenceChanged -= OnPreference;
        foreach (var window in (Overlay[])[typing, stack, say, orb]) window.Close();
    }
}
