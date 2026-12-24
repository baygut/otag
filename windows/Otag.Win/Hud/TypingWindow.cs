using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>The box for typing instead of talking (Ctrl+Alt+Space). It takes the keyboard and gives it back to the same app.</summary>
internal sealed class TypingWindow : Overlay
{
    private readonly Action<string> onEnd;
    private nint before;
    private TextBox? box;
    private bool isOpen;

    /// <param name="onEnd">The words, or nothing when it was closed.</param>
    public TypingWindow(Action<string> onEnd)
    {
        this.onEnd = onEnd;
        (Focusable, SizeToContent) = (true, SizeToContent.WidthAndHeight);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; End(""); } };
        // A click into another app means that they changed their mind.
        Deactivated += (_, _) => End("", isElsewhere: true);
    }

    public void Open()
    {
        if (isOpen) { Activate(); box?.Focus(); return; }
        before = WindowList.Front();
        var (frame, field) = Theme.Field(L("Ne yapayım?", "What shall I do?"), text => End(text), 15, Theme.Glass, 23, new(20, 12, 20, 12));
        (box, frame.Width, frame.BorderBrush, frame.BorderThickness) = (field, 400, Theme.GlassRim, new(1));
        Content = frame;
        FadeIn(0.12);
        TakeKeys();
        isOpen = true;
        field.Focus();
        Keyboard.Focus(field);
    }

    private void End(string text, bool isElsewhere = false)
    {
        if (!isOpen) return;
        isOpen = false;
        GiveKeysBack();
        FadeOut(seconds: 0.12);
        if (!isElsewhere && before != 0) WindowList.BringToFront(before);
        onEnd(text.Trim());
    }
}
