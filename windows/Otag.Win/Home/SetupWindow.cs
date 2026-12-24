using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>What is needed before Otag can work: the assistant's program with its sign-in, and a speech model.</summary>
internal sealed class SetupWindow : Window
{
    private readonly IReadOnlyList<IAssistant> assistants;
    private readonly Func<IAssistant> chosen;
    private readonly SpeechControl speech;
    private readonly Settings settings;
    private readonly Action onAssistantReady;
    private readonly StackPanel rows = new();
    private readonly SpeechModel advised = Graphics.Advised;
    private AssistantState? state;
    private bool isAsking;
    private ProgressBar? bar;
    private TextBlock? percent;

    /// <param name="onAssistantReady">The program is there and signed in, after it was not.</param>
    public SetupWindow(IReadOnlyList<IAssistant> assistants, Func<IAssistant> chosen, SpeechControl speech, Settings settings, AssistantState? state, Action onAssistantReady)
    {
        (this.assistants, this.chosen, this.speech, this.settings, this.state, this.onAssistantReady) = (assistants, chosen, speech, settings, state, onAssistantReady);
        (Title, Width, SizeToContent, ResizeMode, Background, WindowStartupLocation) = ("Otag", 600, SizeToContent.Height, ResizeMode.CanMinimize, Theme.Ground, WindowStartupLocation.CenterScreen);
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Otag;component/Assets/Otag.ico"));
        Content = new Border { Child = rows, Padding = new(34, 26, 34, 30) };
        speech.Changed += Changed;
        Closed += (_, _) => speech.Changed -= Changed;
        Build();
        if (state is null) Check();
    }

    private void Changed()
    {
        // While it downloads only the bar moves.
        if (speech.IsDownloading && bar is not null) { bar.Value = speech.Progress; percent!.Text = speech.State; return; }
        Build();
    }

    private void Check() => Guard.Later("looking for the assistant", async () =>
    {
        isAsking = true;
        Build();
        var asked = chosen();
        var found = await asked.CheckAsync();
        // The other one was chosen meanwhile, which asks for itself.
        if (!ReferenceEquals(asked, chosen())) return;
        (state, isAsking) = (found, false);
        Build();
        if (state is { IsInstalled: true } and not { IsSignedIn: false }) onAssistantReady();
    });

    private void Build()
    {
        (bar, percent) = (null, null);
        rows.Children.Clear();
        rows.Children.Add(Theme.Heading(L("Otag'ı hazırlayalım", "Let us set Otag up"), 24));
        rows.Children.Add(Gap(Theme.Words(L("İki şey gerekiyor. Bittiğinde bu pencereyi kapatabilirsin.", "Two things are needed. You can close this window when they are done."), 13, color: Theme.Soft), 6, 8));

        // The assistant
        var assistant = chosen();
        var isThere = state is { IsInstalled: true };
        var isReady = isThere && state!.IsSignedIn != false;
        Title2(1, L("Claude ya da ChatGPT aboneliğin", "Your Claude or ChatGPT subscription"), isReady);
        rows.Children.Add(Gap(Theme.Line(8, assistants.Select(a => Theme.Button(a.Name, () => { settings.Assistant = a.Id; state = null; Check(); }, a == assistant ? "Main" : "Plain"))), 10, 2));
        if (isAsking) Say(L("Bakıyorum.", "Checking."));
        else if (isReady) Say(state!.IsSignedIn == true ? L($"{assistant.Program} kurulu ve giriş yapılmış.", $"{assistant.Program} is installed and signed in.") : L("Kurulu. Giriş durumu öğrenilemedi.", "Installed. Whether it is signed in could not be found out."));
        else if (isThere)
        {
            Say(L($"Kurulu ama giriş yapılmamış. PowerShell'i aç, şunu yaz ve tarayıcıda girişi tamamla: {assistant.SignInCommand}", $"Installed but not signed in. Open PowerShell, type this, and finish in the browser: {assistant.SignInCommand}"));
            Buttons(Theme.Button(L("Komutu kopyala", "Copy the command"), () => Win.Clip.Copy(assistant.SignInCommand)), Theme.Button(L("Tekrar bak", "Check again"), Check, "Main"));
        }
        else
        {
            Say(L($"Otag senin kendi {assistant.Name} hesabınla çalışır. Önce {assistant.Program} kurulmalı, sonra PowerShell'de \"{assistant.SignInCommand}\" ile giriş yapılmalı.", $"Otag works with your own {assistant.Name} account. First install {assistant.Program}, then sign in with \"{assistant.SignInCommand}\" in PowerShell."));
            Buttons(Theme.Button(L("Kurulum sayfasını aç", "Open the install page"), () => MarkdownView.Open(assistant.InstallPage)), Theme.Button(L("Tekrar bak", "Check again"), Check, "Main"));
        }

        // Speech
        Title2(2, L("Konuşma modeli", "Speech model"), speech.IsReady);
        if (!SpeechControl.HasRuntime)
        {
            Say(L("Önce Microsoft Visual C++ çalışma dosyaları (x64) gerekiyor; konuşma modeli onlarla çalışır. Kurduktan sonra Otag'ı yeniden aç.", "The Microsoft Visual C++ runtime (x64) is needed first; the speech model runs on it. Open Otag again after installing it."));
            Buttons(Theme.Button(L("Microsoft'un sayfasını aç", "Open Microsoft's page"), () => MarkdownView.Open(SpeechControl.RuntimePage)));
        }
        if (speech.IsDownloading)
        {
            Say(L("Model iniyor. Bu sırada yazarak kullanabilirsin (Ctrl+Alt+Space).", "The model is downloading. You can type meanwhile (Ctrl+Alt+Space)."));
            bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = speech.Progress, Height = 6, Foreground = Theme.Orange, Background = Theme.Rule, BorderThickness = new(0), Margin = new(0, 12, 0, 6) };
            percent = Theme.Words(speech.State, 12, color: Theme.Soft);
            rows.Children.Add(bar);
            rows.Children.Add(percent);
            Buttons(Theme.Button(L("Vazgeç", "Cancel"), speech.CancelDownload));
            return;
        }
        Say(speech.NeedsModel ? L("Sesin bu bilgisayarda yazıya çevrilir ve dışarı çıkmaz. Bunun için bir model indirilir (huggingface.co/ggerganov/whisper.cpp).", "Your voice is turned into text on this PC and does not leave it. For that a model is downloaded (huggingface.co/ggerganov/whisper.cpp).") : speech.State);
        foreach (var model in SpeechModel.All)
        {
            var isChosen = settings.Speech == model.Id && !speech.NeedsModel;
            var words = Theme.Column(3, Theme.Words($"{model.Name()}, {model.Megabytes} MB{(model == advised ? L(" (bu bilgisayar için önerilen)", " (recommended for this PC)") : "")}", 13.5, FontWeights.SemiBold), Theme.Words(model.About(), 12.5, color: Theme.Soft));
            FrameworkElement end = isChosen ? Theme.Sign(Theme.Icon.Done, 16, Theme.Green) : Theme.Button(L("İndir", "Download"), () => speech.Choose(model), model == advised && speech.NeedsModel ? "Main" : "Plain");
            rows.Children.Add(new Border { Child = Theme.Ends(words, end, 18), Background = Theme.Raised, CornerRadius = new(12), Padding = new(14), Margin = new(0, 10, 0, 0) });
        }
        if (isReady && speech.IsReady)
        {
            rows.Children.Add(new Rectangle { Height = 1, Fill = Theme.Rule, Margin = new(0, 22, 0, 14) });
            Say(L("Hazır. Konuş, ya da Ctrl+Alt+Space ile yaz. \"Bana ne yapabildiğini göster\" ile başlayabilirsin.", "Ready. Talk, or type with Ctrl+Alt+Space. You can begin with \"Show me what you can do\"."));
            Buttons(Theme.Button(L("Başla", "Start"), Close, "Main"));
        }
    }

    private static FrameworkElement Gap(FrameworkElement view, double above, double below) { view.Margin = new(0, above, 0, below); return view; }
    private void Say(string text) => rows.Children.Add(Gap(Theme.Words(text, 13, color: Theme.Body), 6, 0));
    private void Buttons(params Button[] buttons) => rows.Children.Add(Gap(Theme.Line(8, buttons), 12, 0));

    private void Title2(int number, string text, bool isDone)
    {
        var sign = isDone ? Theme.Sign(Theme.Icon.Done, 17, Theme.Green) : Theme.Words($"{number}.", 15, FontWeights.SemiBold, Theme.Orange);
        rows.Children.Add(Gap(Theme.Line(9, sign, Theme.Words(text, 15, FontWeights.SemiBold)), 20, 0));
    }
}
