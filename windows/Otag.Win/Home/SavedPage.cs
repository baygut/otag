using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>What the user kept: texts and drawings.</summary>
internal sealed class SavedPage : IPage
{
    private readonly HomeContext app;
    private readonly StackPanel head = new();
    private readonly WrapPanel tiles = new();
    private readonly TextBox search;
    private readonly Border searchFrame;
    private string shown = "";
    public FrameworkElement View { get; }

    public SavedPage(HomeContext app)
    {
        this.app = app;
        (searchFrame, search) = Theme.Field(L("Ara", "Search"), radius: 16);
        searchFrame.Width = 190;
        search.TextChanged += (_, _) => Fill();
        View = HomeWindow.Scroll(new StackPanel { Children = { head, tiles } }, 1100);
    }

    /// <summary>A saved drawing; small, and without holding on to its file.</summary>
    public static BitmapSource? Picture(Store store, Store.Saved item) => item.Picture is null ? null : Guard.Get<BitmapSource?>("reading a drawing", null, () =>
    {
        var file = store.PathOf(item.Picture);
        if (!File.Exists(file)) return null;
        var picture = new BitmapImage();
        picture.BeginInit();
        (picture.CacheOption, picture.CreateOptions, picture.DecodePixelWidth, picture.UriSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreImageCache, 480, new Uri(file));
        picture.EndInit();
        picture.Freeze();
        return picture;
    });

    public void Refresh()
    {
        var kept = app.Store.Kept;
        var now = $"{kept.Count} {kept.FirstOrDefault()?.Id}";
        if (now == shown) return;
        shown = now;
        head.Children.Clear();
        if (searchFrame.Parent is Panel old) old.Children.Remove(searchFrame);
        var drawings = kept.Count(k => k.Picture is not null);
        head.Children.Add(HomeWindow.Head(L("Kaydedilenler", "Saved"), kept.Count == 0 ? L("Henüz bir şey kaydetmedin.", "You have not saved anything yet.") : L($"{kept.Count} kayıt, {drawings} tanesi çizim.", $"{kept.Count} saved, {Some(drawings, "drawing")}."), kept.Count > 1 ? searchFrame : null));
        if (kept.Count == 0) head.Children.Add(HomeWindow.Nothing(Theme.Icon.Saved, L("\"Bunu kaydedelim\" de", "Say \"save this\""), L("Son cevabı, bir görevin sonucunu ya da ekrandaki çizimi burada saklar.", "It keeps the last answer, a job's result or the drawing on the screen here.")));
        Fill();
    }

    private void Fill()
    {
        var key = Turkish.Bare(search.Text);
        tiles.Children.Clear();
        foreach (var item in app.Store.Kept.Where(k => key.Length == 0 || Turkish.Bare(k.Title + " " + k.Text).Contains(key, StringComparison.Ordinal))) tiles.Children.Add(Tile(item));
        if (tiles.Children.Count == 0 && key.Length > 0) tiles.Children.Add(Theme.Words(L($"\"{search.Text}\" için bir şey yok.", $"Nothing for \"{search.Text}\"."), 13, color: Theme.Soft));
    }

    private Button Tile(Store.Saved item)
    {
        var picture = Picture(app.Store, item);
        UIElement inside = picture is not null ? new Image { Source = picture, Margin = new(10) } : new Border { Child = MarkdownView.Of(item.Text, 12.5, color: Theme.Body, lines: 9), Padding = new(14), ClipToBounds = true };
        var face = new Border { Child = inside, Height = 164, CornerRadius = new(14), Background = picture is null ? Theme.Raised : Theme.Paper };
        var title = Theme.Words(item.Title, 13, FontWeights.SemiBold);
        (title.TextWrapping, title.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        var tile = Theme.Button(Theme.Column(8, face, Theme.Column(2, title, Theme.Words($"{Day(item.At, DateTime.Now)} {Clock(item.At)}", 11.5, color: Theme.Soft))), Open, "Row");
        (tile.Width, tile.Margin, tile.Padding) = (236, new(0, 0, 14, 14), new(6));
        var menu = new ContextMenu();
        void Item(string text, Action action) { var i = new MenuItem { Header = text }; i.Click += (_, _) => Guard.Run("a saved thing", action); menu.Items.Add(i); }
        Item(L("Aç", "Open"), Open);
        if (item.Picture is null) Item(L("Kopyala", "Copy"), () => Clip.Copy(item.Text));
        else Item(L("Resmi kopyala", "Copy image"), () => { if (app.Paper(File.ReadAllBytes(app.Store.PathOf(item.Picture))) is { } png) Clip.CopyPicture(png); });
        menu.Items.Add(new Separator());
        Item(L("Sil", "Delete"), () => app.Store.Remove(item));
        tile.ContextMenu = menu;
        System.Windows.Automation.AutomationProperties.SetName(tile, item.Title);
        return tile;

        void Open()
        {
            if (item.Picture is null) { app.Open(item.Title, item.Text); return; }
            using var process = Process.Start(new ProcessStartInfo(app.Store.PathOf(item.Picture)) { UseShellExecute = true });
        }
    }
}
