using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>All jobs, running and finished, with the whole result of one of them.</summary>
internal sealed class JobsPage : IPage
{
    private readonly HomeContext app;
    private readonly DockPanel all = new() { Margin = new(30, 0, 30, 0) };
    private Guid? chosen;
    private string shown = "";
    public FrameworkElement View => all;

    public JobsPage(HomeContext app) => this.app = app;

    public void Refresh()
    {
        var open = app.Jobs.Listed.Where(j => j.IsOpen).ToList();
        var old = app.Store.Jobs;
        var now = $"{chosen} {old.Count} {old.FirstOrDefault()?.Id} {string.Join(',', open.Select(j => $"{j.Id}{j.State}{j.Step}"))}";
        if (now == shown) return;
        shown = now;
        all.Children.Clear();
        var line = open.Count > 0 ? L($"{open.Count} görev sürüyor.", Some(open.Count, "job") + " running.") : old.Count == 0 ? L("Şu an çalışan görev yok.", "No job is running.") : L($"Şu an çalışan görev yok, {old.Count} tanesi bitti.", $"No job is running, {old.Count} finished.");
        Add(HomeWindow.Head(L("Görevler", "Jobs"), line), Dock.Top);
        foreach (var job in open) Add(HomeWindow.Live(app, job), Dock.Top);
        if (old.Count == 0)
        {
            all.Children.Add(open.Count > 0 ? new Border() : HomeWindow.Nothing(Theme.Icon.Jobs, L("Bir iş devret", "Hand over a job"),
                L("\"Okunmamış maillerime bak, ben devam edeyim\" de. Otag arka planda çalışır, bitince sonucu burada bulursun.", "Say \"Look through my unread mail while I go on\". Otag works in the background, and the result is here when it is done.")));
            return;
        }
        var current = old.Find(j => j.Id == chosen) ?? old[0];
        var list = new StackPanel();
        foreach (var job in old)
        {
            var title = Theme.Words(job.Title, 13, FontWeights.Medium);
            (title.MaxHeight, title.TextTrimming, title.MaxWidth) = (38, TextTrimming.CharacterEllipsis, 178);
            var sign = JobsWindow.JobSign(job.Ok ? Job.States.Done : Job.States.Failed, 14);
            sign.VerticalAlignment = VerticalAlignment.Top;
            var row = Theme.Button(Theme.Line(9, sign, Theme.Column(2, title, Theme.Words($"{Day(job.At, DateTime.Now)} {Clock(job.At)}", 11.5, color: Theme.Soft))), () => { chosen = job.Id; Refresh(); }, "Row");
            (row.HorizontalContentAlignment, row.Background) = (HorizontalAlignment.Left, job.Id == current.Id ? Theme.Brush(0xFFFFFF, 0.08) : Brushes.Transparent);
            list.Children.Add(row);
        }
        Add(new ScrollViewer { Content = list, Width = 246, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 0, 26, 16) }, Dock.Left);
        all.Children.Add(Detail(current));
    }

    private void Add(FrameworkElement view, Dock dock) { DockPanel.SetDock(view, dock); all.Children.Add(view); }

    private ScrollViewer Detail(Store.OldJob job)
    {
        string?[] about = [$"{Day(job.At, DateTime.Now)} {Clock(job.At)}", job.Seconds is { } s ? L($"{Duration(s)} sürdü", $"took {Duration(s)}") : null, job.Ok ? null : L("Tamamlanamadı", "Not completed")];
        var words = Theme.Column(16,
            Theme.Column(5, Theme.Words(job.Title, 18, FontWeights.SemiBold), Theme.Words(string.Join(", ", about.Where(a => a is not null)), 12, color: Theme.Soft)),
            MarkdownView.Of(job.Text, 14, color: Theme.Body),
            Theme.Line(8, Theme.CopyButton(() => job.Text), Theme.Button(L("Kaydet", "Save"), () => app.Store.Save(job.Title, job.Text)), job.Instructions is { Length: > 0 } again ? Theme.Button(L("Yeniden çalıştır", "Run again"), () => app.Jobs.Begin(job.Title, again)) : null),
            job.Steps is { Count: > 0 } steps ? Theme.Column(7, Theme.Words(L("Nasıl yaptı", "How it was done"), 13, FontWeights.SemiBold),
                Theme.Column(5, steps.Select((step, i) => Theme.Line(9, Theme.Words($"{i + 1}", 12.5, color: Theme.Soft), Theme.Words(step, 12.5, color: Theme.Body))))) : null);
        (words.MaxWidth, words.HorizontalAlignment, words.Margin) = (560, HorizontalAlignment.Left, new(0, 0, 10, 30));
        return new ScrollViewer { Content = words, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
