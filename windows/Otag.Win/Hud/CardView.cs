using System.Media;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>A card for the user to use: text to copy, a list to tick, options, a table, a timer.</summary>
internal sealed class CardView : Border
{
    private readonly Card card;
    private readonly ContentControl body = new() { Focusable = false };
    private readonly Action takeKeys;
    private string text;
    private bool isEditing;
    private DispatcherTimer? clock;
    private Action changed = () => { };

    /// <param name="takeKeys">Called when somebody wants to write on it.</param>
    public CardView(Card card, Action close, Action<string> choose, Action takeKeys)
    {
        (this.card, this.takeKeys, text) = (card, takeKeys, card.Body);
        var cross = Theme.Round(Theme.Icon.Close, L("Kapat", "Close"), () => { clock?.Stop(); close(); });
        var title = Theme.Heading(card.Title, 16);
        (title.MaxHeight, title.TextTrimming, title.VerticalAlignment) = (44, TextTrimming.CharacterEllipsis, VerticalAlignment.Center);
        var column = Theme.Column(12, Theme.Ends(title, cross), body, card.Kind is Card.Kinds.Text or Card.Kinds.Table or Card.Kinds.List ? Foot() : null);
        (Child, Background, BorderBrush, BorderThickness, CornerRadius, Padding, Width) = (column, Theme.Glass, Theme.GlassRim, new(1), new(24), new(20), 440);
        body.Content = card.Kind switch
        {
            Card.Kinds.Text => Words(),
            Card.Kinds.List => List(),
            Card.Kinds.Choices => Theme.Column(8, card.Lines.Select(line => Choice(line, choose))),
            Card.Kinds.Table => card.Rows.Count == 0 ? null : MarkdownView.Table(card.Rows, 13, FontWeights.Normal, Theme.Text),
            _ => Timer(),
        };
        Unloaded += (_, _) => clock?.Stop();
    }

    /// <summary>Formatted text is shown as such, and as plain text while it is changed.</summary>
    private UIElement Words() => isEditing || !MarkdownBlock.IsIn(text) ? Editor()
        : Theme.Panel(new ScrollViewer { Content = MarkdownView.Of(text), MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 14, new(14), Theme.Well);

    private static Button Choice(string line, Action<string> choose)
    {
        var button = Theme.Button(line, () => choose(line));
        (button.HorizontalContentAlignment, button.Padding, button.FontSize) = (HorizontalAlignment.Left, new(14, 10, 14, 10), 13);
        ((TextBlock)button.Content).TextWrapping = TextWrapping.Wrap;
        return button;
    }

    private Grid Foot()
    {
        var count = Theme.Words("", 11, color: Theme.Faint);
        count.VerticalAlignment = VerticalAlignment.Center;
        changed = () =>
        {
            var n = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            if (card.Kind == Card.Kinds.Text) count.Text = L($"{n} kelime", Some(n, "word"));
        };
        changed();
        Button? edit = null;
        if (card.Kind == Card.Kinds.Text && MarkdownBlock.IsIn(text))
            edit = Theme.Button(L("Düzenle", "Edit"), () =>
            {
                isEditing = !isEditing;
                ((TextBlock)edit!.Content).Text = isEditing ? L("Bitti", "Done") : L("Düzenle", "Edit");
                body.Content = Words();
                if (isEditing) takeKeys();
            });
        return Theme.Ends(count, Theme.Line(8, edit, Theme.CopyButton(() => text)));
    }

    private Border Editor()
    {
        var (frame, box) = Theme.Field("", null, 14, Theme.Well, 14, new(12, 10, 12, 10));
        (box.AcceptsReturn, box.TextWrapping, box.Text, box.VerticalContentAlignment) = (true, TextWrapping.Wrap, text, VerticalAlignment.Top);
        (box.VerticalScrollBarVisibility, box.MinHeight, box.MaxHeight) = (ScrollBarVisibility.Auto, 56, 340);
        AutomationProperties.SetName(box, card.Title);
        box.TextChanged += (_, _) => { text = box.Text; changed(); };
        box.PreviewMouseDown += (_, _) => takeKeys();
        return frame;
    }

    private StackPanel List()
    {
        var rows = new StackPanel();
        foreach (var line in card.Lines)
        {
            var isTicked = false;
            var sign = Theme.Sign(Theme.Icon.Box, 16, Theme.Orange);
            sign.VerticalAlignment = VerticalAlignment.Top;
            var words = MarkdownView.Words(line, 13, FontWeights.Normal, Theme.Text);
            words.MaxWidth = 350;
            var row = Theme.Button(Theme.Line(9, sign, words), () =>
            {
                isTicked = !isTicked;
                sign.Text = isTicked ? Theme.Icon.BoxTicked : Theme.Icon.Box;
                (words.Opacity, words.TextDecorations) = (isTicked ? 0.55 : 1, isTicked ? TextDecorations.Strikethrough : null);
            }, "Row");
            (row.HorizontalContentAlignment, row.Padding) = (HorizontalAlignment.Left, new(4, 5, 4, 5));
            AutomationProperties.SetName(row, line);
            rows.Children.Add(row);
        }
        return rows;
    }

    private TextBlock Timer()
    {
        var end = DateTime.Now.AddSeconds(card.Seconds);
        var words = Theme.Heading("", 40);
        words.HorizontalAlignment = HorizontalAlignment.Center;
        void Tick()
        {
            var left = Math.Max(0, (int)Math.Ceiling((end - DateTime.Now).TotalSeconds));
            words.Text = left == 0 ? L("Süre doldu", "Time is up") : left >= 3600 ? $"{left / 3600}:{left / 60 % 60:00}:{left % 60:00}" : $"{left / 60}:{left % 60:00}";
            if (left > 0) return;
            words.Foreground = Theme.Orange;
            clock?.Stop();
            Guard.Run("the timer's sound", SystemSounds.Exclamation.Play);
        }
        clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.5) };
        clock.Tick += (_, _) => Tick();
        clock.Start();
        Tick();
        return words;
    }
}
