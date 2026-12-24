using System.Windows;
using System.Windows.Controls;

namespace Otag.Win;

/// <summary>What Otag says or does right now, next to the orb. The mouse goes through it, unless there is a link to click.</summary>
internal sealed class SayWindow : Overlay
{
    private (string Text, string Step, bool IsQuestion) shown;

    public SayWindow() : base(clicks: false) { SizeToContent = SizeToContent.WidthAndHeight; }

    /// <summary>Whether something is to be seen.</summary>
    public bool Show(HudState hud)
    {
        var now = (hud.Text, hud.Step, hud.Mood == Mood.Question);
        if (hud.Text.Length == 0 && hud.Step.Length == 0) { shown = now; FadeOut(); return false; }
        if (now == shown && IsVisible) return true;
        shown = now;
        var hasLink = false;
        if (hud.Text.Length > 0)
        {
            var words = MarkdownView.Of(hud.Text, 14, FontWeights.Medium, lines: 16);
            words.MaxWidth = 400;
            Content = Theme.Panel(words, 22, new(20, 14, 20, 14), hud.Mood == Mood.Question ? Theme.Brush(0x4A2A17, 0.96) : null);
            hasLink = hud.Text.Contains("http", StringComparison.OrdinalIgnoreCase) || hud.Text.Contains("](", StringComparison.Ordinal);
        }
        else
        {
            var step = Theme.Words(hud.Step, 12, FontWeights.Medium);
            (step.TextWrapping, step.TextTrimming, step.MaxWidth) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 280);
            Content = Theme.Panel(step, 15, new(14, 6, 14, 6));
        }
        FadeIn();
        TakeClicks(hasLink);
        return true;
    }
}
