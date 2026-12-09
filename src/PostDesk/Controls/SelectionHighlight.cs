using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PostDesk.Controls;

public sealed class SelectionHighlight : Border
{
    private readonly TranslateTransform _slide = new();
    private readonly SlideAnimation _motion;
    private Rect _destination;

    public SelectionHighlight()
    {
        _motion = new SlideAnimation(this, 200);
        IsVisible = false;
        IsHitTestVisible = false;
        RenderTransform = _slide;
    }

    public TimeSpan SlideDuration
    {
        get => _motion.Duration;
        set => _motion.Duration = value;
    }

    public Easing SlideEasing
    {
        get => _motion.Easing;
        set => _motion.Easing = value;
    }

    internal void MoveUnder(Panel tabs)
    {
        var tab = tabs.Children.OfType<Button>().FirstOrDefault(button => button.Classes.Contains("active"));
        var underline = tab is null ? (Rect?)null : new Rect(8, tab.Bounds.Height - 2, Math.Max(0, tab.Bounds.Width - 16), 2);
        MoveTo(tab, underline);
    }

    internal void MoveTo(Control? tab, Rect? targetBounds = null, bool animate = true)
    {
        if (tab is null || tab.Bounds.Width == 0 || this.GetVisualParent() is not { } track ||
            tab.TranslatePoint(default, track) is not { } origin)
        {
            _motion.Stop();
            IsVisible = false;
            return;
        }

        var bounds = targetBounds ?? new Rect(tab.Bounds.Size);
        var destination = new Rect(origin + (Vector)bounds.Position, bounds.Size);

        if (IsVisible && destination == _destination) return;
        _destination = destination;
        if (!IsVisible || !animate)
        {
            _motion.Stop();
            SetBounds(destination);
            IsVisible = true;
            return;
        }

        var start = new Rect(_slide.X, _slide.Y, Width, Height);
        _motion.Start(progress => SetBounds(new Rect(
            start.Position + (destination.Position - start.Position) * progress,
            new Size(start.Width + (destination.Width - start.Width) * progress,
                     start.Height + (destination.Height - start.Height) * progress))));
    }

    private void SetBounds(Rect bounds)
    {
        _slide.X = bounds.X;
        _slide.Y = bounds.Y;
        Width = bounds.Width;
        Height = bounds.Height;
    }
}
