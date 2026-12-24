using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using static Otag.Texts;

namespace Otag.Win;

/// <summary>
/// Asks for a yes right under the orb. It says in plain words what would happen, shows the thing itself, and its
/// buttons name what they do. A click decides, or a clear yes or no in words.
/// </summary>
internal static class ApprovalView
{
    public static FrameworkElement Of(Job job, Approval approval, Action<bool> decide)
    {
        var plan = new ApprovalPlan(approval);
        var color = plan.IsRisky ? Theme.Brush(0xD6453D) : Theme.Orange;
        var sign = plan.Sign switch
        {
            ApprovalPlan.Signs.Bin => Theme.Icon.Bin, ApprovalPlan.Signs.Plane => Theme.Icon.Send, ApprovalPlan.Signs.Share => Theme.Icon.Share, ApprovalPlan.Signs.Money => Theme.Icon.Money,
            ApprovalPlan.Signs.Merge => Theme.Icon.Merge, _ => Theme.Icon.Check,
        };
        var badge = new Border { Width = 42, Height = 42, CornerRadius = new(21), Background = color, Child = Theme.Sign(sign, 17, plan.IsRisky ? Theme.White : Theme.Ink) };
        var head = Theme.Line(13, badge, Theme.Column(3, Theme.Heading(plan.Question, 17), Theme.Words(plan.Service.Length == 0 ? job.Title : plan.Service, 12.5, color: Theme.Faint)));

        var details = new StackPanel();
        void Rule() { if (details.Children.Count > 0) details.Children.Add(new Rectangle { Height = 1, Fill = Theme.Hair }); }
        foreach (var (name, value) in plan.Rows)
        {
            var row = new Grid { ColumnDefinitions = { new() { Width = new(74) }, new() { Width = new(1, GridUnitType.Star) } }, Margin = new(0, 8, 0, 8) };
            // Long values scroll: nothing that would be sent is hidden.
            var says = new ScrollViewer { Content = Theme.Words(value, 13, FontWeights.Medium), MaxHeight = 76, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetColumn(says, 1);
            row.Children.Add(Theme.Words(name, 13, color: Theme.Faint));
            row.Children.Add(says);
            Rule();
            details.Children.Add(row);
        }
        if (plan.Message is { } message)
        {
            Rule();
            // Plain, exactly as it would be sent.
            details.Children.Add(new ScrollViewer { Content = Theme.Words(message, 14.5), MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 10, 0, 10) });
        }

        var no = Theme.Button(plan.No, () => decide(false));
        var yes = Theme.Button(plan.Yes, () => decide(true), plan.IsRisky ? "Danger" : "Main");
        foreach (var button in (Button[])[no, yes]) (button.Height, button.FontSize) = (42, 14.5);
        var buttons = new Grid { ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = new(10) }, new() { Width = new(1, GridUnitType.Star) } }, Children = { no, yes } };
        Grid.SetColumn(yes, 2);
        var hint = Theme.Words(L($"\"{plan.SayYes}\" ya da \"{plan.SayNo}\" da diyebilirsin", $"You can also say \"{plan.SayYes}\" or \"{plan.SayNo}\""), 11.5, color: Theme.Faint);
        hint.TextAlignment = TextAlignment.Center;
        var well = details.Children.Count == 0 ? null : Theme.Panel(new ScrollViewer { Content = details, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 16, new(15, 4, 15, 4), Theme.Well);
        var card = Theme.Panel(Theme.Column(14, head, well, buttons, hint), 26, new(18));
        card.Width = 420;
        return card;
    }
}
