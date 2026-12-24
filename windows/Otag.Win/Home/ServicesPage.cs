using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>Which of the user's connected services and skills jobs can reach. Read from the assistant each time.</summary>
internal sealed class ServicesPage(HomeContext app) : IPage
{
    private readonly StackPanel rows = new();
    private FrameworkElement? view;
    public FrameworkElement View => view ??= HomeWindow.Scroll(rows, 680);

    public void Refresh()
    {
        rows.Children.Clear();
        var name = app.Assistant.Name;
        List<Service> ready = [.. app.Services.Where(s => s.IsReady)], off = [.. app.Services.Where(s => !s.IsReady)];
        var line = app.Services.Count == 0 ? (app.IsAsking ? L($"{name} programına soruluyor.", $"Asking {name}.") : L("Bağlı servis bulunamadı.", "No connected service found."))
            : L($"{ready.Count} servis hazır{(off.Count == 0 ? "" : $", {off.Count} tanesi giriş bekliyor")}.", $"{Some(ready.Count, "service")} ready{(off.Count == 0 ? "" : $", {off.Count} waiting for sign-in")}.");
        var refresh = Theme.Button(app.IsAsking ? L("Soruluyor", "Asking") : L("Yenile", "Refresh"), app.AskForServices);
        refresh.IsEnabled = !app.IsAsking;
        rows.Children.Add(HomeWindow.Head(L("Servisler", "Services"), line, refresh));
        rows.Children.Add(Gap(Theme.Words(L($"{name} hesabına bağladığın her servis burada da görünür. Eşitlemen gereken bir şey yok.", $"Every service you connect to your {name} account shows up here too. There is nothing to sync."), 13, color: Theme.Body), 0, 16));
        List(ready, Theme.Icon.Done, Theme.Green, L("Hazır", "Ready"));
        if (off.Count > 0)
        {
            rows.Children.Add(Gap(Theme.Ends(Theme.Words(L("Giriş bekleyenler", "Waiting for sign-in"), 15, FontWeights.SemiBold), Theme.Button(L($"{name}'da aç", $"Open in {name}"), () => MarkdownView.Open(app.Assistant.ServicesPage), "Link")), 28, 8));
            List(off, Theme.Icon.Warn, Theme.Orange, L("Yeniden giriş gerekiyor", "Sign in again"));
        }
        if (app.Assistant.Skills is not { Count: > 0 } skills) return;
        rows.Children.Add(Gap(Theme.Words(L("Skill'ler", "Skills"), 15, FontWeights.SemiBold), 28, 4));
        rows.Children.Add(Gap(Theme.Words(L($"{name} klasöründeki {skills.Count} skill. Birini adıyla söylemen yeterli.", $"{Some(skills.Count, "skill")} from your {name} folder. Just say one by name."), 13, color: Theme.Soft), 0, 12));
        rows.Children.Add(Theme.Words(string.Join(", ", skills.Select(s => s.Name)), 13, color: Theme.Body));
    }

    private static FrameworkElement Gap(FrameworkElement view, double above, double below) { view.Margin = new(0, above, 0, below); return view; }

    private void List(List<Service> items, string sign, Brush color, string state)
    {
        foreach (var item in items)
        {
            var row = Theme.Ends(Theme.Line(12, Theme.Sign(sign, 14, color), Theme.Words(item.Name, 14, FontWeights.Medium)), Theme.Words(state, 12, color: Theme.Soft));
            row.Margin = new(0, 9, 0, 9);
            rows.Children.Add(row);
            rows.Children.Add(new Rectangle { Height = 1, Fill = Theme.Rule });
        }
    }
}
