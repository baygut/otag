using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>What Otag knows for good. It can be added to, corrected and forgotten here.</summary>
internal sealed class KnownPage : IPage
{
    private readonly HomeContext app;
    private readonly StackPanel rows = new();
    private Guid? editing;
    private string shown = "";
    public FrameworkElement View { get; }

    public KnownPage(HomeContext app)
    {
        this.app = app;
        TextBox name = null!, meaning = null!;
        (var nameFrame, name) = Theme.Field(L("Ne diyorsun", "What you call it"), _ => Add());
        (var meaningFrame, meaning) = Theme.Field(L("Ne demek, nerede", "What it means, where it is"), _ => Add());
        nameFrame.Width = 190;
        void Add()
        {
            if (name.Text.Trim().Length == 0 || meaning.Text.Trim().Length == 0) return;
            app.Store.Remember(name.Text, meaning.Text);
            (name.Text, meaning.Text) = ("", "");
            app.Renew();
        }
        var add = Theme.Button(L("Ekle", "Add"), Add, "Main");
        DockPanel.SetDock(nameFrame, Dock.Left);
        DockPanel.SetDock(add, Dock.Right);
        meaningFrame.Margin = new(10, 0, 10, 0);
        var line = new DockPanel { Children = { nameFrame, add, meaningFrame }, Margin = new(0, 0, 0, 14) };
        View = HomeWindow.Scroll(new StackPanel { Children = { HomeWindow.Head(L("Bildiklerim", "What I know"), L("Bir kez söylediğin takma adlar, yerler ve tercihler. Otag bunları tekrar sormaz.", "Names, places and preferences you told Otag once. It does not ask again.")), line, rows } });
    }

    public void Refresh()
    {
        var facts = app.Store.Facts;
        var now = $"{editing} {string.Join(',', facts.Select(f => f.Id))}";
        if (now == shown) return;
        shown = now;
        rows.Children.Clear();
        if (facts.Count == 0) rows.Children.Add(HomeWindow.Nothing(Theme.Icon.Known, L("Henüz bir şey bilmiyorum", "Nothing yet"), L("Konuşurken kendiliğinden öğrenir. \"Ana kanal dediğim, Teams'teki Genel kanalı\" demen yeterli.", "It learns as you talk. Just say \"by main channel I mean General in Teams\".")));
        foreach (var fact in facts) { rows.Children.Add(Row(fact)); rows.Children.Add(new Rectangle { Height = 1, Fill = Theme.Rule }); }
    }

    private DockPanel Row(Store.Fact fact)
    {
        var name = Theme.Words(fact.Name, 14, FontWeights.SemiBold);
        (name.Width, name.Margin) = (180, new(0, 0, 18, 0));
        var row = new DockPanel { Margin = new(0, 13, 0, 13), Children = { name } };
        FrameworkElement end, middle;
        if (editing == fact.Id)
        {
            var (frame, box) = Theme.Field("", text => Save(text));
            box.Text = fact.Meaning;
            void Save(string text) { editing = null; app.Store.Remember(fact.Name, text, fact.Id); app.Renew(); Refresh(); }
            (end, middle) = (Theme.Button(L("Kaydet", "Save"), () => Save(box.Text), "Main"), frame);
        }
        else
        {
            var edit = Theme.Button(L("Düzelt", "Edit"), () => { editing = fact.Id; Refresh(); }, "Link");
            var forget = Theme.Button(L("Unut", "Forget"), () => { app.Store.Forget(fact.Name); app.Renew(); }, "Link");
            edit.Foreground = forget.Foreground = Theme.Soft;
            (end, middle) = (Theme.Line(12, edit, forget), Theme.Words(fact.Meaning, 13, color: Theme.Body));
        }
        end.Margin = new(12, 0, 0, 0);
        DockPanel.SetDock(end, Dock.Right);
        row.Children.Add(end);
        row.Children.Add(middle);
        return row;
    }
}
