using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace PostDesk.Controls;

public sealed class FocusRing : Border
{
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        // Grouped controls share an outline around their outer surface.
        if (AdornerLayer.GetAdornedElement(this) is Control input &&
            input.FindAncestorOfType<Control>(false, ancestor => ancestor.Classes.Contains("focusSurface")) is { } surface)
        {
            AdornerLayer.SetAdornedElement(this, surface);
        }

        base.OnAttachedToVisualTree(e);
    }
}
