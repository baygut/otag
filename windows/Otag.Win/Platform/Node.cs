using System.Windows;
using System.Windows.Automation;

namespace Otag.Win;

/// <summary>A control as UI Automation describes it. What is needed of it comes with one call for all children of a node.</summary>
internal sealed class Node(AutomationElement element) : INode
{
    private static readonly CacheRequest Wanted = MakeRequest();

    private static CacheRequest MakeRequest()
    {
        var request = new CacheRequest { TreeScope = TreeScope.Element, TreeFilter = Automation.ControlViewCondition, AutomationElementMode = AutomationElementMode.Full };
        foreach (var property in (AutomationProperty[])[AutomationElement.ControlTypeProperty, AutomationElement.NameProperty, AutomationElement.HelpTextProperty, AutomationElement.BoundingRectangleProperty,
            AutomationElement.HasKeyboardFocusProperty, AutomationElement.IsOffscreenProperty, AutomationElement.IsPasswordProperty, AutomationElement.ProcessIdProperty,
            ValuePattern.ValueProperty, TogglePattern.ToggleStateProperty, SelectionItemPattern.IsSelectedProperty, RangeValuePattern.ValueProperty]) request.Add(property);
        return request;
    }

    public static Node? Of(nint window)
    {
        using (Wanted.Activate()) return new(AutomationElement.FromHandle(window));
    }

    /// <summary>What is at a point, and everything around it, from the inside out.</summary>
    public static IEnumerable<Node> At(Spot point)
    {
        AutomationElement? element;
        try { using (Wanted.Activate()) element = AutomationElement.FromPoint(new Point(point.X, point.Y)); }
        catch (Exception error) when (IsGone(error)) { yield break; }
        while (element is not null)
        {
            var node = new Node(element);
            // One of Otag's own windows lies there.
            if (node.Get(AutomationElement.ProcessIdProperty) is int pid && pid == Environment.ProcessId) yield break;
            yield return node;
            try { element = TreeWalker.ControlViewWalker.GetParent(element, Wanted); } catch (Exception error) when (IsGone(error)) { yield break; }
        }
    }

    public AutomationElement Element => element;
    public object Handle => element;

    private object? Get(AutomationProperty property)
    {
        try { return element.GetCachedPropertyValue(property, true) is var value && value != AutomationElement.NotSupported ? value : null; }
        catch (Exception error) when (IsGone(error)) { return null; }
    }

    /// <summary>Controls come and go while they are read; an app may also refuse to answer.</summary>
    public static bool IsGone(Exception error) => error is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or ArgumentException or TimeoutException
        or System.Runtime.InteropServices.COMException or NotSupportedException or NullReferenceException;

    public string Role => Get(AutomationElement.ControlTypeProperty) is ControlType type ? type.ProgrammaticName[(type.ProgrammaticName.IndexOf('.') + 1)..].ToLowerInvariant() : "";
    public string Name => Get(AutomationElement.NameProperty) as string ?? "";
    public string Help => Get(AutomationElement.HelpTextProperty) as string ?? "";
    public bool IsFocused => Get(AutomationElement.HasKeyboardFocusProperty) is true;
    public bool IsOffscreen => Get(AutomationElement.IsOffscreenProperty) is true;

    public Box? Frame => Get(AutomationElement.BoundingRectangleProperty) is Rect { IsEmpty: false } r && double.IsFinite(r.Width) && double.IsFinite(r.X) ? new Box(r.X, r.Y, r.Width, r.Height) : null;

    public string Value
    {
        get
        {
            // What stands in a password box is nobody's business, not even as dots.
            if (Get(AutomationElement.IsPasswordProperty) is true) return "";
            if (Get(ValuePattern.ValueProperty) is string { Length: > 0 } text) return text;
            if (Get(TogglePattern.ToggleStateProperty) is ToggleState state && Role is "checkbox" or "button") return state == ToggleState.On ? "on" : Role == "checkbox" ? "off" : "";
            if (Role is "tabitem" or "listitem" or "treeitem" or "radiobutton" or "dataitem" && Get(SelectionItemPattern.IsSelectedProperty) is true) return "selected";
            return Role is "slider" or "spinner" && Get(RangeValuePattern.ValueProperty) is double number ? number.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "";
        }
    }

    public INode? Parent
    {
        get
        {
            try { return TreeWalker.ControlViewWalker.GetParent(element, Wanted) is { } parent ? new Node(parent) : null; }
            catch (Exception error) when (IsGone(error)) { return null; }
        }
    }

    public IEnumerable<INode> Children
    {
        get
        {
            AutomationElementCollection found;
            try { using (Wanted.Activate()) found = element.FindAll(TreeScope.Children, Automation.ControlViewCondition); }
            catch (Exception error) when (IsGone(error)) { return []; }
            var all = new List<INode>(found.Count);
            foreach (AutomationElement child in found) all.Add(new Node(child));
            return all;
        }
    }
}
