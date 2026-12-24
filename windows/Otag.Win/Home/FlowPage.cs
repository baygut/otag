using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>The flow of the day: what the user said on the right, what came of it on the left.</summary>
internal sealed class FlowPage : IPage
{
    private readonly HomeContext app;
    private readonly StackPanel rows = new();
    private readonly ScrollViewer scroll;
    private readonly HashSet<Guid> opened = [], kept = [];
    private string shown = "";

    public FrameworkElement View { get; }

    public FlowPage(HomeContext app)
    {
        this.app = app;
        scroll = HomeWindow.Scroll(rows);
        var (frame, box) = Theme.Field(L("Yaz ya da sadece konuş", "Type, or just talk"), size: 14, background: Brushes.Transparent, padding: new(18, 0, 0, 0));
        void Send() { var text = box.Text.Trim(); box.Text = ""; if (text.Length > 0) app.Talk.Type(text); }
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; Guard.Run("sending", Send); } };
        var send = Theme.Round(Theme.Icon.Up, L("Gönder", "Send"), Send, 30);
        var composer = new Border { Child = Theme.Ends(frame, send, 8), Background = Theme.Raised, BorderBrush = Theme.Rule, BorderThickness = new(1), CornerRadius = new(24), Height = 48, Padding = new(0, 0, 9, 0), MaxWidth = 660, Margin = new(30, 8, 30, 18) };
        DockPanel.SetDock(composer, Dock.Bottom);
        View = new DockPanel { Children = { composer, scroll } };
    }

    private abstract record Event(DateTime At)
    {
        public sealed record Turn(Store.Turn It) : Event(It.At);
        public sealed record Job(Store.OldJob It) : Event(It.At);
        public sealed record Saved(Store.Saved It) : Event(It.At);
    }

    public void Refresh()
    {
        var store = app.Store;
        var live = app.Jobs.Listed.Where(j => j.IsOpen).ToList();
        // Building it all again would lose what is being written into a job's answer, so only when something changed.
        var now = $"{store.Turns.Count} {store.Turns.LastOrDefault()?.Id} {store.Turns.LastOrDefault()?.Otag.Length} {store.Jobs.Count} {store.Kept.Count} {string.Join(',', live.Select(j => $"{j.Id}{j.State}{j.Step}"))}";
        if (now == shown) return;
        var isNew = shown.Length == 0 || scroll.VerticalOffset >= scroll.ScrollableHeight - 40;
        shown = now;
        Build(live);
        if (isNew) scroll.Dispatcher.BeginInvoke(scroll.ScrollToEnd, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Build(List<Job> live)
    {
        var store = app.Store;
        rows.Children.Clear();
        rows.Children.Add(HomeWindow.Head(L("Akış", "Timeline"), Summary, store.Turns.Count == 0 ? null : Menu()));
        var all = store.Turns.TakeLast(120).Select(t => (Event)new Event.Turn(t)).Concat(store.Jobs.Select(j => new Event.Job(j))).Concat(store.Kept.Take(40).Select(s => new Event.Saved(s))).ToList();
        if (all.Count == 0)
            rows.Children.Add(HomeWindow.Nothing(Theme.Icon.Mic, L("Konuşmaya başla", "Start talking"), L("Söylediklerin, Otag'ın yaptıkları ve biten görevler burada saat saat durur. Kaldığın yeri buradan bulursun.", "What you said, what Otag did and the jobs it finished are kept here by the hour, so you can pick up where you left off.")));
        foreach (var day in all.GroupBy(e => e.At.Date).OrderBy(d => d.Key).TakeLast(7))
        {
            rows.Children.Add(Middle(Theme.Words(Day(day.Key, DateTime.Now), 13, FontWeights.SemiBold), 26, 6));
            DateTime? before = null;
            foreach (var item in day.OrderBy(e => e.At))
            {
                // The hour is said once for things that belong together.
                if (before is not { } b || (item.At - b).TotalSeconds >= 240) rows.Children.Add(Middle(Theme.Words(Clock(item.At), 11.5, color: Theme.Soft), before is null ? 0 : 18, 0));
                before = item.At;
                var row = Row(item);
                row.Margin = new(0, 12, 0, 0);
                rows.Children.Add(row);
            }
        }
        foreach (var job in live) { var row = HomeWindow.Live(app, job); row.Margin = new(0, 16, 0, 0); rows.Children.Add(row); }
    }

    private static TextBlock Middle(TextBlock words, double above, double below) { (words.HorizontalAlignment, words.Margin) = (HorizontalAlignment.Center, new(0, above, 0, below)); return words; }

    private string Summary
    {
        get
        {
            var today = DateTime.Today;
            int talks = app.Store.Turns.Count(t => t.At.Date == today), done = app.Store.Jobs.Count(j => j.At.Date == today && j.Ok), saved = app.Store.Kept.Count(s => s.At.Date == today);
            string?[] parts = [talks > 0 ? L($"{talks} konuşma", Some(talks, "exchange")) : null, done > 0 ? L($"{done} görev bitti", Some(done, "job") + " done") : null, saved > 0 ? L($"{saved} şey kaydedildi", $"{saved} saved") : null];
            var said = string.Join(", ", parts.Where(p => p is not null));
            return said.Length == 0 ? L("Bugün henüz bir şey yok.", "Nothing yet today.") : L("Bugün ", "Today: ") + said + ".";
        }
    }

    private Button Menu() => Theme.Round(Theme.Icon.Bin, L("Konuşma ve görev geçmişini sil", "Delete conversation and job history"), () =>
    {
        var answer = MessageBox.Show(L("Konuşma ve görev geçmişi silinsin mi? Kaydettiklerin kalır.", "Delete the conversation and job history? What you saved stays."), "Otag", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK) app.Store.ForgetConversation();
    }, 30);

    private FrameworkElement Row(Event item) => item switch
    {
        Event.Turn(var t) => TurnRow(t),
        Event.Job(var j) => Said(Theme.Column(8,
            Theme.Line(8, JobsWindow.JobSign(j.Ok ? Job.States.Done : Job.States.Failed, 14), Theme.Words(j.Title, 14, FontWeights.SemiBold), Theme.Words(j.Seconds is { } s ? L($"Arka planda {Duration(s)}", $"In the background, {Duration(s)}") : L("Arka planda", "In the background"), 12, color: Theme.Soft)),
            MarkdownView.Of(j.Text, 13, color: Theme.Body, lines: 7), Theme.Button(L("Tamamını aç", "Open it all"), () => app.Open(j.Title, j.Text), "Link")), false),
        Event.Saved(var s) => Said(SavedRow(s), false),
        _ => new Border(),
    };

    private StackPanel SavedRow(Store.Saved item)
    {
        var words = Theme.Column(5, Theme.Line(7, Theme.Sign(Theme.Icon.Saved, 13, Theme.Orange), Theme.Words(item.Title, 14, FontWeights.SemiBold)), item.Text.Length == 0 ? null : MarkdownView.Of(item.Text, 13, color: Theme.Body, lines: 5));
        return Theme.Line(14, SavedPage.Picture(app.Store, item) is { } picture ? new Border { Child = new Image { Source = picture, Width = 150, Height = 150 }, Background = Theme.Paper, CornerRadius = new(12) } : null, words);
    }

    /// <summary>Puts words on their speaker's side: the user's on the right in warm orange, Otag's on the left.</summary>
    private static Border Said(UIElement content, bool byUser) => new()
    {
        Child = content, Background = byUser ? Theme.Brush(0x5A2C14) : Theme.Raised, CornerRadius = byUser ? new(17, 17, 5, 17) : new(17, 17, 17, 5), Padding = new(15, 10, 15, 10), Margin = byUser ? new(110, 0, 0, 0) : new(0, 0, 70, 0),
        HorizontalAlignment = byUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
    };

    /// <summary>What the user said, what came of it, and, on request, every step on the way.</summary>
    private StackPanel TurnRow(Store.Turn turn)
    {
        var all = new StackPanel { Children = { Said(Theme.Words(turn.User, 14, color: Theme.Peach), true) } };
        if (turn.Otag.Length > 0) all.Children.Add(new Border { Child = Said(MarkdownView.Of(turn.Otag), false), Margin = new(0, 8, 0, 0) });
        var steps = new Border { Background = Theme.Raised, CornerRadius = new(10), Padding = new(12), Margin = new(0, 8, 70, 0), HorizontalAlignment = HorizontalAlignment.Left, Visibility = opened.Contains(turn.Id) ? Visibility.Visible : Visibility.Collapsed };
        if (turn.Steps is { Count: > 0 } done) steps.Child = Theme.Column(6, done.Select((s, i) => Theme.Line(9, Theme.Words($"{i + 1}", 12, color: Theme.Soft), Theme.Words(s, 12, color: Theme.Body))));
        var foot = Theme.Line(12, turn.App is { Length: > 0 } name ? Theme.Words(name, 11.5, color: Theme.Soft) : null,
            turn.Steps is { Count: > 0 } n ? Small(L($"{n.Count} adım", Some(n.Count, "step")), () => { if (!opened.Remove(turn.Id)) opened.Add(turn.Id); steps.Visibility = opened.Contains(turn.Id) ? Visibility.Visible : Visibility.Collapsed; }) : null,
            turn.Otag.Length > 0 ? Small(L("Kopyala", "Copy"), () => Clip.Copy(turn.Otag)) : null,
            turn.Otag.Length > 0 ? Small(kept.Contains(turn.Id) ? L("Kaydedildi", "Saved") : L("Kaydet", "Save"), () => { if (kept.Add(turn.Id)) app.Store.Save(turn.User.Cut(48), turn.Otag); }) : null);
        foot.Margin = new(15, 6, 0, 0);
        all.Children.Add(foot);
        all.Children.Add(steps);
        return all;
    }

    private static Button Small(string text, Action click) { var button = Theme.Button(text, click, "Link"); (button.FontSize, button.Foreground) = (11.5, Theme.Soft); return button; }
}
