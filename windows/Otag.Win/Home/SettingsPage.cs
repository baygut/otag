using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>What the user can choose. Everything takes effect at once.</summary>
internal sealed class SettingsPage : IPage
{
    private readonly HomeContext app;
    private readonly StackPanel rows = new();
    private readonly ContentControl speech = new() { Focusable = false };
    public FrameworkElement View { get; }

    public SettingsPage(HomeContext app)
    {
        this.app = app;
        View = HomeWindow.Scroll(rows, 680);
        Build();
    }

    /// <summary>The state of the speech model changes by itself, and so do the models once the assistant has told them.</summary>
    public void Refresh()
    {
        speech.Content = SpeechRow();
        var now = $"{app.Assistant.Id} {app.Trouble()} {string.Join(',', app.Assistant.Models.Select(m => m.Id))}";
        if (now != shownMind) FillMind();
    }

    private readonly StackPanel mind = new();
    private string shownMind = "";

    /// <summary>Whose subscription thinks, with which models, and how much.</summary>
    private void FillMind()
    {
        var (s, a) = (app.Settings, app.Assistant);
        shownMind = $"{a.Id} {app.Trouble()} {string.Join(',', a.Models.Select(m => m.Id))}";
        mind.Children.Clear();
        void Rule() => mind.Children.Add(new Rectangle { Height = 1, Fill = Theme.Rule });
        void Title(string text) { var words = Theme.Words(text, 15, FontWeights.SemiBold); words.Margin = new(0, 26, 0, 8); mind.Children.Add(words); }
        mind.Children.Add(MakeRow(L("Claude ya da ChatGPT", "Claude or ChatGPT"), a.About, Pick([.. app.Assistants.Select(x => (x.Id, x.Name))], a.Id, id => { s.Assistant = id; FillMind(); }), null));
        if (app.Trouble() is { } trouble) mind.Children.Add(Theme.Words(trouble, 12.5, FontWeights.Medium, Theme.Orange));
        Title(L("Konuşurken", "While you talk"));
        Models(() => s.Model(a), id => s.SetModel(a, id), () => s.Effort(a), id => s.SetEffort(a, id));
        Title(L("Arka plandaki görevler", "Background jobs"));
        Models(() => s.JobModel(a), id => s.SetJobModel(a, id), () => s.JobEffort(a), id => s.SetJobEffort(a, id));

        void Models(Func<string> model, Action<string> setModel, Func<string> effort, Action<string> setEffort)
        {
            var chosen = a.Models.FirstOrDefault(m => m.Id == model());
            mind.Children.Add(MakeRow(L("Model", "Model"), chosen?.About() ?? L($"{a.ToName} soruluyor.", $"Asking {a.Name}."), Pick([.. a.Models.Select(m => (m.Id, m.Name))], model(), id => { setModel(id); FillMind(); }), null));
            Rule();
            // Only the levels that this model has.
            mind.Children.Add(MakeRow(L("Düşünme", "Thinking"), Assistants.Effort(effort()).About, Pick([.. (chosen?.Efforts ?? []).Select(e => (e, Assistants.Effort(e).Name))], effort(), id => { setEffort(id); FillMind(); }), null));
        }
    }

    private void Build()
    {
        var s = app.Settings;
        rows.Children.Clear();
        rows.Children.Add(HomeWindow.Head(L("Ayarlar", "Settings"), L("Değişiklikler hemen uygulanır.", "Changes take effect at once.")));

        Group(L("Küre", "Orb"));
        var orb = new OrbView { Size = s.Orb, Height = Settings.LargestOrb * 1.2, HorizontalAlignment = HorizontalAlignment.Center };
        var number = Theme.Words($"{(int)s.Orb}", 12, color: Theme.Soft);
        var slider = new Slider { Minimum = Settings.SmallestOrb, Maximum = Settings.LargestOrb, Value = s.Orb, IsSnapToTickEnabled = true, TickFrequency = 2, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(slider, L("Küre boyutu", "Orb size"));
        slider.ValueChanged += (_, e) => { s.Orb = orb.Size = e.NewValue; number.Text = $"{(int)e.NewValue}"; };
        rows.Children.Add(new Border { Child = Theme.Column(14, orb, Theme.Ends(slider, number, 14)), Background = Theme.Raised, CornerRadius = new(14), Padding = new(18) });

        Group(L("Dil", "Language"));
        Row(L("Varsayılan dil", "Default language"), L("Seni bu dilde dinler, bu dilde cevap verir ve yazıları bu dilde gösterir. Türkçe konuşurken araya giren İngilizce terimleri de anlar.", "Otag listens, answers and shows its texts in this language."),
            Pick([("tr", "Türkçe"), ("en", "English")], s.Language, id => s.Language = id));

        Group(L("Abonelik", "Subscription"));
        rows.Children.Add(mind);
        FillMind();

        Group(L("Duyma", "Hearing"));
        speech.Content = SpeechRow();
        rows.Children.Add(speech);
        Line();
        var sound = Theme.Button(L("Ses ayarını aç", "Open sound settings"), () => { using var process = Process.Start(new ProcessStartInfo("control.exe", "mmsys.cpl,,3") { UseShellExecute = true }); }, "Link");
        Row(L("Hoparlörün sesini ayıkla", "Take out the speakers' sound"), L("Mikrofonu bir arama gibi açar; Windows videonun sesini senin sesinden ayırmaya çalışır. Windows bu sırada diğer sesleri kısıyorsa ses ayarında \"Hiçbir şey yapma\" seçeneğini işaretle ya da bunu kapat.",
            "Opens the microphone as for a call, so that Windows tries to keep a video's sound out of it. If Windows turns other sounds down meanwhile, choose \"Do nothing\" in the sound settings, or turn this off."), Switch(s.CancelsEcho, on => s.CancelsEcho = on), sound);

        Group(L("Başlangıç", "Start"));
        Row(L("Açılınca dinle", "Listen when opened"), L("Kapalıysa Otag mikrofonu kapalı başlar. Küreye tıklayınca dinler.", "When off, Otag starts with the microphone off. Click the orb to turn it on."), Switch(s.ListensAtStart, on => s.ListensAtStart = on));

        Group(L("Sorun olursa", "If something goes wrong"));
        Row(L("Kayıt dosyası", "Log file"), L("Otag'ın bu oturumda duyduklarını ve yaptıklarını içerir. Birine göndermeden önce içine bak.", "Holds what Otag heard and did in this session. Look into it before you send it to somebody."),
            Theme.Button(L("Klasörü aç", "Open the folder"), () => { if (Log.Path is { } path) using (Process.Start("explorer.exe", $"/select,\"{path}\"")) { } }));
    }

    private UIElement SpeechRow()
    {
        var control = app.Speech;
        var about = control.State + (control.About.Length > 0 ? $" ({control.About})" : "");
        var pick = Pick([.. SpeechModel.All.Select(m => (m.Id, $"{m.Name()}, {m.Megabytes} MB"))], app.Settings.Speech ?? "", id => control.Choose(SpeechModel.Of(id)!));
        var chosen = SpeechModel.Of(app.Settings.Speech);
        return MakeRow(L("Konuşma modeli", "Speech model"), $"{L("Sesin bu bilgisayarda yazıya çevrilir, dışarı çıkmaz.", "Your voice is turned into text on this PC and does not leave it.")} {chosen?.About()}\n{about}", pick, null);
    }

    // MARK: Parts

    private void Line() => rows.Children.Add(new Rectangle { Height = 1, Fill = Theme.Rule });
    private void Group(string title) { var words = Theme.Words(title, 15, FontWeights.SemiBold); words.Margin = new(0, 26, 0, 8); rows.Children.Add(words); }
    private void Row(string title, string text, FrameworkElement control, UIElement? below = null) => rows.Children.Add(MakeRow(title, text, control, below));

    private static Grid MakeRow(string title, string text, FrameworkElement control, UIElement? below)
    {
        var row = Theme.Ends(Theme.Column(4, Theme.Words(title, 14, FontWeights.Medium), Theme.Words(text, 12.5, color: Theme.Soft), below), control, 24);
        (row.Margin, control.VerticalAlignment) = (new(0, 12, 0, 12), VerticalAlignment.Top);
        return row;
    }

    private static CheckBox Switch(bool on, Action<bool> set)
    {
        var box = new CheckBox { Style = Theme.Style("Switch"), IsChecked = on };
        box.Click += (_, _) => Guard.Run("a switch", () => set(box.IsChecked == true));
        return box;
    }

    /// <summary>Side by side as long as they fit; a plan with many models gets a menu.</summary>
    private static FrameworkElement Pick(IReadOnlyList<(string Id, string Name)> choices, string now, Action<string> set)
    {
        if (choices.Count == 0) return new Border();
        if (choices.Count > 4)
        {
            var menu = new ComboBox { MinWidth = 150, FontFamily = Theme.Inter, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var (_, name) in choices) menu.Items.Add(name);
            menu.SelectedIndex = Math.Max(0, choices.ToList().FindIndex(c => c.Id == now));
            menu.SelectionChanged += (_, _) => { if (menu.SelectedIndex >= 0) Guard.Run("a choice", () => set(choices[menu.SelectedIndex].Id)); };
            return menu;
        }
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        List<(string Id, Button Button)> all = [];
        void Mark(string id)
        {
            foreach (var (other, button) in all)
            {
                button.Style = Theme.Style(other == id ? "Main" : "Plain");
                button.Background = other == id ? Theme.Orange : System.Windows.Media.Brushes.Transparent;
                button.BorderBrush = System.Windows.Media.Brushes.Transparent;
            }
        }
        foreach (var (id, name) in choices)
        {
            var button = Theme.Button(name, () => { Mark(id); set(id); });
            button.Padding = new(12, 6, 12, 6);
            all.Add((id, button));
            line.Children.Add(button);
        }
        Mark(now);
        return new Border { Child = line, Background = Theme.Raised, CornerRadius = new(16), Padding = new(2), HorizontalAlignment = HorizontalAlignment.Right };
    }
}
