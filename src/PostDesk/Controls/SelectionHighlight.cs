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
    private Point _destination;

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

    internal void MoveTo(Control? tab)
    {
        if (tab is null || tab.Bounds.Width == 0 || this.GetVisualParent() is not { } track ||
            tab.TranslatePoint(default, track) is not { } origin)
        {
            _motion.Stop();
            IsVisible = false;
            return;
        }

        Width = tab.Bounds.Width;
        Height = tab.Bounds.Height;

        if (!IsVisible)
        {
            _destination = origin;
            SetPosition(origin);
            IsVisible = true;
            return;
        }

        if (origin == _destination) return;
        _destination = origin;
        var start = new Point(_slide.X, _slide.Y);
        _motion.Start(progress => SetPosition(start + (origin - start) * progress));
    }

    private void SetPosition(Point point)
    {
        _slide.X = point.X;
        _slide.Y = point.Y;
    }
}
