using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>The jobs at the edge of the screen: what each one is doing, what it found, and what it needs.</summary>
internal sealed class JobsWindow : Overlay
{
    private readonly Jobs jobs;
    private readonly Action<Job> open;
    private readonly StackPanel rows = new();
    private readonly List<Action> clocks = [];
    private readonly DispatcherTimer second = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool isLeft;
    private string shown = "";

    /// <param name="open">Shows a job's whole answer.</param>
    public JobsWindow(Jobs jobs, Action<Job> open)
    {
        (this.jobs, this.open, SizeToContent) = (jobs, open, SizeToContent.WidthAndHeight);
        Content = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        second.Tick += (_, _) => { foreach (var tick in clocks) tick(); };
        jobs.Changed += () => { if (IsVisible) Refresh(); };
        SizeChanged += (_, _) => Place();
        IsVisibleChanged += (_, _) => { if (IsVisible) second.Start(); else second.Stop(); };
    }

    /// <param name="left">On the other side when the orb and its answers are on the right.</param>
    public void Open(bool left) { isLeft = left; shown = ""; Refresh(); FadeIn(); Place(); }

    private void Place()
    {
        if (Native.Screens().FirstOrDefault() is not { } main) return;
        ((ScrollViewer)Content).MaxHeight = Math.Max(200, main.Work.H / main.Scale - 28);
        PutAt(isLeft ? main.Work.X + 14 * main.Scale : main.Work.Right - (ActualWidth + 14) * main.Scale, main.Work.Y + 14 * main.Scale);
    }

    private void Refresh()
    {
        // A step that changes is a clock's work; only a new state builds the rows again.
        var now = string.Join('|', jobs.Listed.Take(5).Select(j => $"{j.Id} {j.State} {j.Text.Length}")) + Language;
        foreach (var tick in clocks) tick();
        if (now == shown) return;
        shown = now;
        clocks.Clear();
        rows.Children.Clear();
        var head = Theme.Panel(Theme.Ends(Theme.Heading(L("Görevler", "Jobs"), 15), Theme.Round(Theme.Icon.Close, L("Gizle", "Hide"), () => FadeOut())), 20, new(16, 7, 8, 7));
        rows.Children.Add(head);
        var all = jobs.Listed.Take(5).ToList();
        if (all.Count == 0)
            rows.Children.Add(Theme.Panel(Theme.Words(L("Henüz görev yok. \"Arka planda şunu yap\" de, sen işine devam et.", "No jobs yet. Say \"do this in the background\" and go on with your work."), 12, color: Theme.Faint), 20));
        foreach (var job in all) rows.Children.Add(Row(job));
        for (var i = 1; i < rows.Children.Count; i++) ((FrameworkElement)rows.Children[i]).Margin = new(0, 10, 0, 0);
        rows.Width = 310;
    }

    private Border Row(Job job)
    {
        var needsUser = job.State is Job.States.Approval or Job.States.Question;
        var status = Theme.Words("", 11, color: Theme.Faint);
        (status.TextWrapping, status.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        void Tick() => status.Text = $"{job.Status} \u00B7 {Duration(((job.Ended ?? DateTime.Now) - job.Started).TotalSeconds)}";
        Tick();
        clocks.Add(Tick);
        var runs = job.IsOpen && job.State != Job.States.Question;
        var end = Theme.Round(runs ? Theme.Icon.Stop : Theme.Icon.Close, runs ? L("Durdur", "Stop") : L("Kaldır", "Remove"), () => { if (runs) jobs.Stop(job); else jobs.Remove(job); }, 24);
        end.VerticalAlignment = VerticalAlignment.Top;
        var title = Theme.Words(job.Title, 13, FontWeights.SemiBold);
        (title.MaxHeight, title.TextTrimming) = (40, TextTrimming.CharacterEllipsis);
        var sign = JobSign(job.State, 16);
        (sign.VerticalAlignment, sign.Margin) = (VerticalAlignment.Top, new(0, 2, 10, 0));
        var words = new DockPanel();
        DockPanel.SetDock(sign, Dock.Left);
        words.Children.Add(sign);
        words.Children.Add(Theme.Column(3, title, status));
        var all = Theme.Column(9, Theme.Ends(words, end, 4));
        if (job.Text.Length > 0)
        {
            all.Children.Add(new Border { Child = MarkdownView.Of(job.Text, 12, lines: job.State == Job.States.Question ? 9 : 5), Margin = new(0, 9, 0, 9) });
            all.Children.Add(Theme.Line(8, Theme.CopyButton(() => job.Text), job.State == Job.States.Done ? Theme.Button(L("Aç", "Open"), () => open(job)) : null));
        }
        return Theme.Panel(all, 20, new(14), needsUser ? Theme.Brush(0x4A2A17, 0.96) : null);
    }

    public static TextBlock JobSign(Job.States state, double size) => state switch
    {
        Job.States.Approval => Theme.Sign(Theme.Icon.Hand, size, Theme.Orange),
        Job.States.Question => Theme.Sign(Theme.Icon.Question, size, Theme.Orange),
        Job.States.Done => Theme.Sign(Theme.Icon.Done, size, Theme.Green),
        Job.States.Failed => Theme.Sign(Theme.Icon.Warn, size, Theme.Red),
        Job.States.Stopped => Theme.Sign(Theme.Icon.Stop, size, Theme.Muted),
        _ => Theme.Sign(Theme.Icon.Clock, size, Theme.Orange),
    };
}
