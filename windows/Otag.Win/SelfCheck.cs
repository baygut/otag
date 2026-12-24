using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace Otag.Win;

/// <summary>
/// "Otag.exe --self-check [folder]" builds every window and card once with samples, asks Windows for everything that
/// needs no microphone, camera or sign-in, and says what failed. With a folder it also writes that down, with pictures of what it
/// built. Runs on the build server, where nobody watches.
/// </summary>
internal static class SelfCheck
{
    public static int Run(string? folder)
    {
        if (folder is not null) Directory.CreateDirectory(folder);
        using var console = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        // A program with windows has no console of its own, so the result is a file too.
        using var file = folder is null ? null : new StreamWriter(Path.Combine(folder, "result.txt")) { AutoFlush = true };
        Log.Also = line => { lock (console) { console.WriteLine(line); file?.WriteLine(line); } };
        Log.Write($"Otag on {Environment.OSVersion.VersionString}, language {Thread.CurrentThread.CurrentUICulture.Name}");
        var failed = new List<string>();
        void Try(string what, Action action)
        {
            try { action(); Log.Write($"ok      {what}"); }
            catch (Exception error) { failed.Add(what); Log.Write($"FAILED  {what}: {error}"); }
        }
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Try("styles", () => application.Resources.MergedDictionaries.Add(Theme.Styles));
        var place = Directory.CreateTempSubdirectory("otag-check-").FullName;
        var main = new WpfMain(application.Dispatcher);

        void Show(string name, Func<FrameworkElement> make) => Try($"view {name}", () =>
        {
            var view = make();
            view.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            var size = view.DesiredSize;
            if (size.Width < 2 || size.Height < 2) throw new InvalidOperationException($"it is empty: {size}");
            view.Arrange(new(size));
            view.UpdateLayout();
            var back = new DrawingVisual();
            using (var c = back.RenderOpen()) { c.DrawRectangle(Theme.Brush(0x6B7480), null, new(0, 0, size.Width + 40, size.Height + 40)); c.DrawRectangle(new VisualBrush(view) { Stretch = Stretch.None }, null, new(20, 20, size.Width, size.Height)); }
            var picture = new RenderTargetBitmap((int)(size.Width + 40) * 2, (int)(size.Height + 40) * 2, 192, 192, PixelFormats.Pbgra32);
            picture.Render(back);
            if (folder is not null) File.WriteAllBytes(Path.Combine(folder, name + ".png"), ScreenPicture.Png(picture));
        });

        foreach (var language in (string[])["tr", "en"])
        {
            Texts.Language = language;
            const string sample = "# Haftalık özet\n**Üç iş** bitti, *ikisi* sürüyor:\n- `build` geçti\n  - iç içe madde\n1. İlk adım\n- [x] yapıldı\n\n> Bir alıntı\n\n| Ad | Fiyat |\n|---|---|\n| A | 10 |\n\nBak: https://example.com";
            Show($"markdown-{language}", () => new System.Windows.Controls.Border { Child = MarkdownView.Of(sample), Width = 400, Background = Theme.Ground, Padding = new(16) });
            foreach (var (kind, body) in ((Card.Kinds, string)[])[(Card.Kinds.Text, sample), (Card.Kinds.Text, "Düz metin, düzenlenebilir."), (Card.Kinds.List, "Süt\nEkmek\nYumurta"), (Card.Kinds.Choices, "İlk taslak\nKısa hali"), (Card.Kinds.Table, "Model | Hız\nA | Hızlı"), (Card.Kinds.Timer, "300")])
                Show($"card-{kind}-{(MarkdownBlock.IsIn(body) ? "formatted-" : "")}{language}".ToLowerInvariant(), () => new CardView(new Card(kind, "Örnek", body), () => { }, _ => { }, () => { }));
            var job = new Jobs(main, () => throw new NotSupportedException()).Begin("Ekibe özet", "x");
            foreach (var (action, details) in ((string, (string, string)[])[])[("send message", [("to", "ekip@example.com"), ("subject", "Haftalık özet"), ("body", "Merhaba,\n\nBu haftanın özeti ekte.")]), ("delete file", [("file_name", "Eski taslak.pdf")]), ("rename thing", [])])
                Show($"approval-{action.Split(' ')[0]}-{language}", () => ApprovalView.Of(job, new Approval("1", "Gmail", action, details, default), _ => { }));
        }

        foreach (var mood in Enum.GetValues<Mood>())
            Show($"orb-{mood}".ToLowerInvariant(), () => new OrbView { Size = 100, Mood = () => mood, Width = 170, Height = 170 }.Settled(1.4));
        Show("orb-hearing", () => new OrbView { Size = 100, Voice = () => (0.7, [0.5, 0.9, 0.6, 0.8, 0.4]), Width = 170, Height = 170 }.Settled(1.4));
        Try("logo", () => { if (Theme.Logo is null || Tray.Picture() is null) throw new InvalidOperationException("it cannot be read"); });

        Try("drawing", () =>
        {
            var sheet = new SheetWindow(new(0, 0, 600, 600), 1);
            sheet.Shade([Hand.Round(new(100, 100, 300, 200), 30)], 0x2FA84F);
            sheet.Stroke(SvgPath.Parse("M 100 400 C 200 300 300 500 400 400")!, 0xE5383B, 9);
            sheet.Write("Mutlu yıllar", new(120, 500), 40, 0x4A90D9, false);
            var png = sheet.Picture(new(0, 0, 600, 600));
            var paper = new Ink().OnPaper(png)!;
            if (folder is not null) File.WriteAllBytes(Path.Combine(folder, "drawing.png"), paper);
            sheet.Close();
        });

        Try("the main window", () =>
        {
            var settings = new Settings(place);
            var store = new Store(place, main);
            store.Add("Teams'i aç", "**Açtım.**", app: "Teams", steps: ["Teams açılıyor"]);
            store.Remember("ana kanal", "Teams'te Genel");
            store.Save("Not", "Bir metin");
            IReadOnlyList<IAssistant> assistants = [new Claude.ClaudeCode(place), new Codex.ChatGpt(place)];
            var assistant = assistants[0];
            var speech = new SpeechControl(main, settings, place);
            var jobs = new Jobs(main, () => throw new NotSupportedException());
            var talk = new Conversation(main, new Pc(main), new Ink(), new NoWindows(), new GlideHands(), new CameraDevice(), assistant.CreateBrain(new("sonnet", "low", () => "")), jobs, store, settings);
            var home = new HomeContext { Assistants = assistants, Chosen = () => assistants.First(a => a.Id == (settings.Assistant ?? "claude")), Trouble = () => null, Talk = talk, Speech = speech, Renew = () => { }, Paper = p => p };
            foreach (var (name, page) in ((string, IPage)[])[("timeline", new FlowPage(home)), ("jobs", new JobsPage(home)), ("saved", new SavedPage(home)), ("known", new KnownPage(home)), ("services", new ServicesPage(home)), ("settings", new SettingsPage(home))])
                Show($"home-{name}", () => { page.Refresh(); return new System.Windows.Controls.Border { Child = page.View, Width = 800, Height = 640, Background = Theme.Ground }; });
            settings.Assistant = "chatgpt";
            Show("home-settings-chatgpt", () => { var page = new SettingsPage(home); page.Refresh(); return new System.Windows.Controls.Border { Child = page.View, Width = 800, Height = 640, Background = Theme.Ground }; });
            // The windows do not come on the screen; their contents are taken out for the picture.
            FrameworkElement Inside(Window window, double width, double height)
            {
                var inside = (FrameworkElement)window.Content;
                window.Content = null;
                return new System.Windows.Controls.Border { Child = inside, Width = width, Height = height, Background = Theme.Ground };
            }
            Show("window-home", () => Inside(new HomeWindow(home), 1040, 700));
            Show("window-setup", () => Inside(new SetupWindow(assistants, () => assistant, speech, settings, new(false, null, ""), () => { }), 600, double.NaN));
            var stage = new Stage(talk.Hud, talk.Camera, settings);
            stage.Close();
            _ = new JobsWindow(jobs, _ => { });
        });

        Try("screens", () => { if (Native.Screens().Count == 0) throw new InvalidOperationException("none"); });
        Try("picture of the screen", () => { if (ScreenPicture.Of(Native.Screens()[0].All) is not { Jpeg.Length: > 500 }) throw new InvalidOperationException("no picture"); });
        Try("apps", () => { var n = new AppList().Names.Count; if (n < 5) throw new InvalidOperationException($"only {n}"); Log.Write($"        {n} names"); });
        Try("front window", () => { var pc = new Pc(main); Log.Write($"        {pc.FrontWindow()?.App ?? "none"}, {pc.Capture().Controls.Count} controls"); });
        Try("text recognition", () => Log.Write($"        {(global::Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages() is { } o ? o.RecognizerLanguage.DisplayName : "none")}"));
        Try("speech library", () =>
        {
            if (!SpeechControl.HasRuntime) { Log.Write("        the Visual C++ runtime is missing"); return; }
            RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu, RuntimeLibrary.CpuNoAvx];
            Log.Write($"        {WhisperFactory.GetRuntimeInfo()}");
        });
        Log.Write(failed.Count == 0 ? "everything is fine" : $"{failed.Count} failed: {string.Join(", ", failed)}");
        return failed.Count == 0 ? 0 : 1;
    }

    private sealed class NoWindows : IWindows { public void ShowJobs(bool on) { } public void ShowHome() { } public void ShowMuted(bool on) { } }
}
