using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>A page of the main window.</summary>
internal interface IPage
{
    FrameworkElement View { get; }
    /// <summary>Something changed: the memory, a job, a service.</summary>
    void Refresh();
}

/// <summary>The app's own window: what happened, what is running, what was saved, what is known, and what Otag can reach.</summary>
internal sealed class HomeWindow : Window
{
    private enum Page { Flow, Jobs, Saved, Known, Services, Settings }

    private readonly HomeContext app;
    private readonly ContentControl place = new() { Focusable = false };
    private readonly StackPanel links = new();
    private readonly TextBlock status = Theme.Words("", 12, color: Theme.Soft);
    private readonly ContentControl listen = new() { Focusable = false };
    private readonly OrbView orb;
    private readonly DispatcherTimer soon = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private Page page = Page.Flow;
    private IPage? current;

    public HomeWindow(HomeContext app)
    {
        this.app = app;
        (Title, Width, Height, MinWidth, MinHeight, Background) = ("Otag", 1040, 720, 840, 540, Theme.Ground);
        (WindowStartupLocation, UseLayoutRounding) = (WindowStartupLocation.CenterScreen, true);
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Otag;component/Assets/Otag.ico"));
        orb = new OrbView { Size = 58, Mood = () => app.Hud.Mood, Voice = () => app.Hud.Sound, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(-14, 0, 0, 0) };
        soon.Tick += (_, _) => { soon.Stop(); Guard.Run("refreshing the window", RefreshNow); };
        app.Store.Changed += Refresh;
        app.Jobs.Changed += Refresh;
        app.Hud.Changed += Refresh;
        app.ServicesChanged += Refresh;
        app.Speech.Changed += Refresh;
        app.Settings.LanguageChanged += Build;
        app.Settings.AssistantChanged += () => { app.AskForServices(); Refresh(); };
        foreach (var assistant in app.Assistants) assistant.Changed += () => Dispatcher.BeginInvoke(Refresh);
        Build();
        IsVisibleChanged += (_, _) => { if (IsVisible) { app.AskForServices(); RefreshNow(); } };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // A dark title bar, where Windows knows it.
        var dark = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4);
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    /// <summary>Closing the window must not stop the assistant.</summary>
    protected override void OnClosing(CancelEventArgs e) { e.Cancel = true; Hide(); }

    public void Open()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (new WindowInteropHelper(this).Handle is var handle and not 0) WindowList.BringToFront(handle);
    }

    /// <summary>Every text is made anew when the language changes.</summary>
    private void Build()
    {
        // Nothing may have two parents, so what stays leaves its old place first.
        foreach (var kept in (FrameworkElement[])[listen, orb, status, links, place])
        {
            if (kept.Parent is Panel panel) panel.Children.Remove(kept);
            if (kept.Parent is Border border) border.Child = null;
        }
        var side = new DockPanel { Margin = new(12), LastChildFill = true };
        var foot = new Border { Child = listen, Margin = new(0, 8, 0, 0) };
        DockPanel.SetDock(foot, Dock.Bottom);
        side.Children.Add(foot);
        var name = Theme.Heading("Otag", 20);
        var top = new StackPanel { Children = { orb, name, status }, Margin = new(10, 6, 0, 20) };
        side.Children.Add(new StackPanel { Children = { top, links } });
        var sidebar = new Border { Child = side, Background = Theme.Raised, CornerRadius = new(12), Margin = new(6), Width = 218 };
        var all = new DockPanel();
        DockPanel.SetDock(sidebar, Dock.Left);
        all.Children.Add(sidebar);
        all.Children.Add(place);
        Content = all;
        Go(page);
    }

    private void Go(Page to)
    {
        page = to;
        current = to switch
        {
            Page.Flow => new FlowPage(app), Page.Jobs => new JobsPage(app), Page.Saved => new SavedPage(app), Page.Known => new KnownPage(app), Page.Services => new ServicesPage(app), _ => new SettingsPage(app),
        };
        place.Content = current.View;
        RefreshNow();
    }

    /// <summary>Many small changes come in a row; they are shown together.</summary>
    private void Refresh() { orb.Wake(); if (IsVisible && !soon.IsEnabled) soon.Start(); }

    private void RefreshNow()
    {
        if (!IsVisible) return;
        RefreshSide();
        current?.Refresh();
    }

    private int Waiting => app.Jobs.Listed.Count(j => j.State is Job.States.Approval or Job.States.Question);

    private void RefreshSide()
    {
        var waiting = Waiting;
        var isMuted = app.Talk.Listener is not { IsMuted: false };
        status.Text = waiting > 0 ? L($"{waiting} görev seni bekliyor", waiting == 1 ? "1 job needs you" : $"{waiting} jobs need you") : app.Hud.Mood switch
        {
            Mood.Working => app.Hud.Step.Length == 0 ? L("Düşünüyor", "Thinking") : app.Hud.Step,
            Mood.Question => L("Cevabını bekliyor", "Waiting for your answer"),
            Mood.Problem => L("Bir sorun var", "Something is wrong"),
            _ => isMuted ? L("Mikrofon kapalı", "Microphone off") : L("Dinliyor", "Listening"),
        };
        links.Children.Clear();
        foreach (var item in Enum.GetValues<Page>()) links.Children.Add(Link(item, waiting));
        var words = Theme.Button(isMuted ? L("Dinlemeye başla", "Start listening") : L("Dinlemeyi duraklat", "Pause listening"), () => app.Talk.ToggleMuted("window"), isMuted ? "Main" : "Plain");
        words.Height = 34;
        listen.Content = words;
        listen.HorizontalContentAlignment = HorizontalAlignment.Stretch;
    }

    private Button Link(Page item, int waiting)
    {
        var (title, sign) = item switch
        {
            Page.Flow => (L("Akış", "Timeline"), Theme.Icon.Flow), Page.Jobs => (L("Görevler", "Jobs"), Theme.Icon.Jobs), Page.Saved => (L("Kaydedilenler", "Saved"), Theme.Icon.Saved),
            Page.Known => (L("Bildiklerim", "What I know"), Theme.Icon.Known), Page.Services => (L("Servisler", "Services"), Theme.Icon.Services), _ => (L("Ayarlar", "Settings"), Theme.Icon.Settings),
        };
        var count = item switch
        {
            Page.Jobs => waiting > 0 ? waiting : app.Jobs.Listed.Count(j => j.IsOpen), Page.Saved => app.Store.Kept.Count, Page.Known => app.Store.Facts.Count, Page.Services => app.Services.Count(s => s.IsReady), _ => 0,
        };
        var isHere = item == page;
        var name = Theme.Words(title, 13, isHere ? FontWeights.SemiBold : FontWeights.Medium);
        var icon = Theme.Sign(sign, 15, isHere ? Theme.Orange : Theme.Soft);
        icon.Width = 20;
        var isUrgent = item == Page.Jobs && waiting > 0;
        var number = new Border { Child = Theme.Words(count > 0 ? $"{count}" : "", 11, FontWeights.Medium, isUrgent ? Theme.Ink : Theme.Soft), CornerRadius = new(9), Padding = new(isUrgent ? 7 : 0, 1, isUrgent ? 7 : 0, 1), Background = isUrgent ? Theme.Orange : Brushes.Transparent };
        var button = Theme.Button(Theme.Ends(Theme.Line(10, icon, name), number), () => Go(item), "Row");
        (button.Background, button.Margin) = (isHere ? Theme.Brush(0xFFFFFF, 0.10) : Brushes.Transparent, new(0, 0, 0, 4));
        System.Windows.Automation.AutomationProperties.SetName(button, title);
        return button;
    }

    // MARK: Parts that the pages share

    /// <summary>A page's name with one line that says where things stand.</summary>
    public static Grid Head(string title, string line, UIElement? extra = null)
    {
        var words = Theme.Column(5, Theme.Heading(title, 28), Theme.Words(line, 13, color: Theme.Soft));
        var grid = Theme.Ends(words, extra ?? new Border());
        grid.Margin = new(0, 26, 0, 20);
        return grid;
    }

    public static StackPanel Nothing(string sign, string title, string text)
    {
        var icon = Theme.Sign(sign, 24, Theme.Orange);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        var words = Theme.Words(text, 13, color: Theme.Soft);
        (words.MaxWidth, words.HorizontalAlignment) = (380, HorizontalAlignment.Left);
        var all = Theme.Column(8, icon, Theme.Words(title, 15, FontWeights.SemiBold), words);
        all.Margin = new(0, 20, 0, 0);
        return all;
    }

    public static ScrollViewer Scroll(UIElement content, double most = 720) => new()
    {
        Content = new Border { Child = content, MaxWidth = most, Margin = new(30, 0, 30, 30) }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
    };

    /// <summary>A running job where the eye already is, with its question in place.</summary>
    public static Border Live(HomeContext app, Job job)
    {
        var state = $"{job.Status}, {Duration((DateTime.Now - job.Started).TotalSeconds)}";
        var stop = Theme.Button(L("Durdur", "Stop"), () => app.Jobs.Stop(job));
        var head = Theme.Ends(Theme.Line(10, JobsWindow.JobSign(job.State, 16), Theme.Column(1, Theme.Words(job.Title, 14, FontWeights.SemiBold), Theme.Words(state, 12, color: Theme.Soft))), stop);
        var all = Theme.Column(10, head);
        if (job.State == Job.States.Question)
        {
            var (frame, _) = Theme.Field(L("Cevabın", "Your answer"), text => { if (text.Trim().Length > 0) app.Jobs.Answer(job, text.Trim()); }, background: Theme.Well);
            all = Theme.Column(10, all, MarkdownView.Of(job.Text, 13, color: Theme.Body), frame);
        }
        return new Border { Child = all, Background = Theme.Raised, CornerRadius = new(14), Padding = new(16), Margin = new(0, 0, 0, 10) };
    }
}
