using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Otag.Win;

/// <summary>Shows a model's answer the way it was meant.</summary>
internal static class MarkdownView
{
    /// <param name="lines">At most this many lines, for places that only give a taste.</param>
    public static FrameworkElement Of(string text, double size = 14, FontWeight? weight = null, Brush? color = null, int? lines = null)
    {
        var column = new StackPanel();
        foreach (var block in MarkdownBlock.Parse(lines is { } most ? MarkdownBlock.Taste(text, most) : text))
        {
            var view = View(block, size, weight ?? FontWeights.Normal, color ?? Theme.Text);
            if (column.Children.Count > 0) view.Margin = new(view.Margin.Left, size * (block is MarkdownBlock.Heading ? 0.85 : 0.5), 0, 0);
            column.Children.Add(view);
        }
        return column;
    }

    private static FrameworkElement View(MarkdownBlock block, double size, FontWeight weight, Brush color)
    {
        switch (block)
        {
            case MarkdownBlock.Heading(var level, var text): return Words(text, size * (level == 1 ? 1.28 : level == 2 ? 1.15 : 1.04), FontWeights.SemiBold, color);
            case MarkdownBlock.Paragraph(var text): return Words(text, size, weight, color);
            case MarkdownBlock.Item(var depth, var mark, var text):
                var sign = Theme.Words(mark, size, FontWeights.Medium, Theme.Accent);
                (sign.MinWidth, sign.TextAlignment, sign.Margin) = (size * 0.9, TextAlignment.Right, new(0, 0, size * 0.5, 0));
                var row = new DockPanel { Margin = new(depth * size * 1.2, 0, 0, 0) };
                DockPanel.SetDock(sign, Dock.Left);
                row.Children.Add(sign);
                row.Children.Add(Words(text, size, weight, color));
                return row;
            case MarkdownBlock.Quote(var text):
                var said = Words(text, size, weight, color);
                said.Opacity = 0.8;
                return new Border { BorderBrush = Theme.Orange, BorderThickness = new(2.5, 0, 0, 0), Padding = new(size * 0.8, 0, 0, 0), Child = said };
            case MarkdownBlock.Code(var text):
                var code = new TextBlock { Text = text, FontFamily = Theme.Mono, FontSize = size * 0.9, Foreground = color };
                return new Border { Background = Theme.Well, CornerRadius = new(10), Child = new ScrollViewer { Content = code, Padding = new(size * 0.75), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled } };
            case MarkdownBlock.Table(var rows): return Table(rows, size, weight, color);
            default: return new Rectangle { Height = 1, Fill = Theme.Brush(0xFFFFFF, 0.18) };
        }
    }

    public static Grid Table(IReadOnlyList<string[]> rows, double size, FontWeight weight, Brush color)
    {
        var grid = new Grid();
        for (var i = 0; i < rows.Max(r => r.Length); i++) grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Auto) });
        if (grid.ColumnDefinitions.Count > 0) grid.ColumnDefinitions[^1].Width = new(1, GridUnitType.Star);
        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (var c = 0; c < rows[r].Length; c++)
            {
                var cell = Words(rows[r][c], size * 0.93, r == 0 ? FontWeights.SemiBold : weight, color);
                (cell.Margin, cell.MaxWidth) = (new(0, r == 0 ? 0 : size * 0.45, size * 1.1, r == 0 ? size * 0.4 : 0), 260);
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        var rule = new Rectangle { Height = 1, Fill = Theme.Brush(0xFFFFFF, 0.18), VerticalAlignment = VerticalAlignment.Bottom };
        Grid.SetColumnSpan(rule, Math.Max(1, grid.ColumnDefinitions.Count));
        grid.Children.Add(rule);
        return grid;
    }

    public static TextBlock Words(string text, double size, FontWeight weight, Brush color)
    {
        var words = Theme.Words("", size, weight, color);
        foreach (var run in MarkdownInline.Parse(text))
        {
            Inline part = new Run(run.Text);
            if (run.IsBold) part.FontWeight = FontWeights.SemiBold;
            if (run.IsItalic) part.FontStyle = FontStyles.Italic;
            if (run.IsCode) { part.FontFamily = Theme.Mono; part.FontSize = size * 0.93; part.Background = Theme.Brush(0xFFFFFF, 0.12); }
            if (run.Link is { } address)
            {
                var link = new Hyperlink(part) { Foreground = Theme.Accent, ToolTip = address };
                link.Click += (_, _) => Open(address);
                part = link;
            }
            words.Inlines.Add(part);
        }
        return words;
    }

    /// <summary>Only pages of the web, whatever a text says.</summary>
    public static void Open(string address)
    {
        if (!MarkdownInline.IsWeb(address)) return;
        Guard.Run("opening a link", () => { using var process = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); });
    }
}
