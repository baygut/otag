using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Otag.Win;

/// <summary>Otag's colours, type and small parts. The windows are built in C#, so that the compiler checks them; only the templates are XAML.</summary>
internal static class Theme
{
    public static Color Hex(uint rgb, double alpha = 1) => Color.FromArgb((byte)Math.Round(alpha * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static SolidColorBrush Brush(uint rgb, double alpha = 1)
    {
        var brush = new SolidColorBrush(Hex(rgb, alpha));
        brush.Freeze();
        return brush;
    }

    public static readonly Brush Orange = Brush(0xFF6A1F), Ink = Brush(0x1A1714), Peach = Brush(0xFFE6D8), Accent = Brush(0xFFB48A), Green = Brush(0x7FD4A8), Red = Brush(0xFF8A7A), Muted = Brush(0xA9A196);
    /// <summary>Warm neutrals for the main window.</summary>
    public static readonly Brush Ground = Brush(0x161412), Raised = Brush(0x211E1B), Rule = Brush(0x35302B), Text = Brush(0xF3EFE8), Body = Brush(0xD3CCC2), Soft = Brush(0xA39A8E), Paper = Brush(0xFBF7F0);
    /// <summary>What floats over other apps: dark and a little clear.</summary>
    public static readonly Brush Glass = Brush(0x1E1A17, 0.94), GlassRim = Brush(0xFFFFFF, 0.14), White = Brush(0xFFFFFF), Faint = Brush(0xFFFFFF, 0.62), Well = Brush(0x000000, 0.26), Hair = Brush(0xFFFFFF, 0.09);

    private static readonly Uri Fonts = new("pack://application:,,,/Otag;component/Fonts/");
    public static readonly FontFamily Inter = new(Fonts, "./#Inter, Segoe UI"), Grotesk = new(Fonts, "./#Space Grotesk, Segoe UI"), Mono = new("Cascadia Mono, Consolas"), Handwriting = new("Segoe Print, Ink Free, Segoe Script");
    /// <summary>The signs of Windows itself; the second name is for Windows 10.</summary>
    public static readonly FontFamily Signs = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static readonly ResourceDictionary Styles = new() { Source = new Uri("pack://application:,,,/Otag;component/Look/Styles.xaml") };
    /// <summary>The picture of a window in the taskbar. A window without one is better than no window.</summary>
    public static ImageSource? Logo { get; } = ReadLogo();
    private static ImageSource? ReadLogo()
    {
        try { return System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Otag;component/Assets/Otag.ico")); }
        catch (Exception error) { Log.Error("reading the logo", error); return null; }
    }

    public static Style Style(string name) => (Style)Styles[name];

    public static TextBlock Words(string text, double size = 13, FontWeight? weight = null, Brush? color = null) => new()
    {
        Text = text, FontFamily = Inter, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = color ?? Text, TextWrapping = TextWrapping.Wrap, LineHeight = Math.Round(size * 1.42),
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
    };

    public static TextBlock Heading(string text, double size) => new() { Text = text, FontFamily = Grotesk, FontSize = size, FontWeight = FontWeights.Bold, Foreground = Text, TextWrapping = TextWrapping.Wrap };

    public static TextBlock Sign(string sign, double size, Brush? color = null) => new() { Text = sign, FontFamily = Signs, FontSize = size, Foreground = color ?? White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    public static class Icon
    {
        public const string Close = "\uE711", Check = "\uE73E", Stop = "\uE71A", Copy = "\uE8C8", Bin = "\uE74D", Send = "\uE724", Share = "\uE72D", Money = "\uE8C7", Merge = "\uE71B", Hand = "\uE7C9", Question = "\uE9CE",
            Done = "\uE930", Warn = "\uE783", Clock = "\uE823", Mic = "\uE720", MicOff = "\uF781", Flow = "\uE81C", Jobs = "\uE9D5", Saved = "\uE8A4", Known = "\uE82D", Services = "\uEA86", Settings = "\uE713", Up = "\uE74A", Mark = "\uE734",
            Box = "\uE739", BoxTicked = "\uE73A", More = "\uE712";
    }

    public static Button Button(object content, Action click, string style = "Plain")
    {
        var button = new Button { Content = content is string s ? new TextBlock { Text = s, FontFamily = Inter } : content, Style = Style(style), FontFamily = Inter };
        // The words inside take the button's colour, not the page's.
        if (button.Content is TextBlock words) words.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(button.Foreground)) { Source = button });
        button.Click += (_, _) => Guard.Run("a button", click);
        if (content is string name) AutomationProperties.SetName(button, name);
        return button;
    }

    /// <summary>A round button with a sign. Its name is for the tip and for screen readers.</summary>
    public static Button Round(string sign, string name, Action click, double size = 26)
    {
        var button = Button(Sign(sign, size * 0.42), click);
        (button.Width, button.Height, button.Padding, button.ToolTip) = (size, size, new(0), name);
        AutomationProperties.SetName(button, name);
        return button;
    }

    public static Border Panel(UIElement content, double radius = 22, Thickness? padding = null, Brush? background = null) => new()
    {
        Child = content, CornerRadius = new(radius), Padding = padding ?? new(16), Background = background ?? Glass, BorderBrush = GlassRim, BorderThickness = new(1), SnapsToDevicePixels = true,
    };

    public static StackPanel Column(double gap, params IEnumerable<UIElement?> parts) => Pile(Orientation.Vertical, gap, parts);
    public static StackPanel Line(double gap, params IEnumerable<UIElement?> parts) => Pile(Orientation.Horizontal, gap, parts);

    private static StackPanel Pile(Orientation way, double gap, IEnumerable<UIElement?> parts)
    {
        var panel = new StackPanel { Orientation = way };
        foreach (var part in parts)
        {
            if (part is null) continue;
            if (part is FrameworkElement e && panel.Children.Count > 0) e.Margin = way == Orientation.Vertical ? new(e.Margin.Left, e.Margin.Top + gap, e.Margin.Right, e.Margin.Bottom) : new(e.Margin.Left + gap, e.Margin.Top, e.Margin.Right, e.Margin.Bottom);
            panel.Children.Add(part);
        }
        return panel;
    }

    /// <summary>Something that takes the room, with something at the right end.</summary>
    public static Grid Ends(UIElement left, UIElement right, double gap = 12)
    {
        var grid = new Grid { ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } } };
        if (right is FrameworkElement e) { e.Margin = new(e.Margin.Left + gap, e.Margin.Top, e.Margin.Right, e.Margin.Bottom); if (e.VerticalAlignment == VerticalAlignment.Stretch) e.VerticalAlignment = VerticalAlignment.Center; }
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>A box to write in, with a hint while it is empty.</summary>
    public static (Border Frame, TextBox Box) Field(string hint, Action<string>? enter = null, double size = 13, Brush? background = null, double radius = 10, Thickness? padding = null)
    {
        var box = new TextBox { Style = Style("Field"), FontFamily = Inter, FontSize = size };
        var tip = new TextBlock { Text = hint, FontFamily = Inter, FontSize = size, Foreground = Soft, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new(2, 0, 0, 0) };
        box.TextChanged += (_, _) => tip.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (enter is not null) box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Guard.Run("a text field", () => enter(box.Text)); } };
        AutomationProperties.SetName(box, hint);
        return (new Border { Child = new Grid { Children = { tip, box } }, Background = background ?? Raised, CornerRadius = new(radius), Padding = padding ?? new(12, 8, 12, 8) }, box);
    }

    public static Button CopyButton(Func<string> text)
    {
        Button button = null!;
        button = Button(Texts.L("Kopyala", "Copy"), () =>
        {
            if (!Clip.Copy(text())) return;
            ((TextBlock)button.Content).Text = Texts.L("Kopyalandı", "Copied");
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) => { timer.Stop(); ((TextBlock)button.Content).Text = Texts.L("Kopyala", "Copy"); };
            timer.Start();
        });
        return button;
    }
}
