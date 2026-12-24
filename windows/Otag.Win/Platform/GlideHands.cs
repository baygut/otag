namespace Otag.Win;

/// <summary>What flowing scrolling needs: the wheel, and a few texts on the page to see whether they still move.</summary>
internal sealed class GlideHands : IGlideHands
{
    public Spot Mouse => Hands.Mouse;
    public void MoveMouse(Spot to) => Hands.Move(to);
    public void Wheel(int units) => Hands.Wheel(units);

    private static readonly HashSet<string> Texts = ["text", "hyperlink", "image", "header", "dataitem", "listitem", "treeitem", "button", "edit"];

    public IReadOnlyDictionary<string, Spot> Marks(Box area)
    {
        var found = new Dictionary<string, Spot>();
        foreach (var (x, y) in ((double, double)[])[(0.5, 0.25), (0.4, 0.4), (0.6, 0.5), (0.45, 0.65), (0.55, 0.8)])
        {
            if (Node.At(new(area.X + area.W * x, area.Y + area.H * y)).FirstOrDefault() is not { Frame: { } frame } node || !Texts.Contains(node.Role) || node.Name.Length == 0) continue;
            // The same text may stand on the page twice; its size tells them apart well enough.
            found[FormattableString.Invariant($"{node.Role} {node.Name.Cut(60)} {frame.W:0}x{frame.H:0}")] = new(frame.X, frame.Y);
        }
        return found;
    }
}
