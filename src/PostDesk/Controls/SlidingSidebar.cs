using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace PostDesk.Controls;

public sealed class SlidingSidebar : Decorator
{
    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<SlidingSidebar, bool>(nameof(IsOpen), true);

    public static readonly StyledProperty<double> ExpandedWidthProperty =
        AvaloniaProperty.Register<SlidingSidebar, double>(nameof(ExpandedWidth), 224,
            validate: width => double.IsFinite(width) && width >= 0);

    private readonly SlideAnimation _motion;
    private bool _suppressAnimation;

    public SlidingSidebar()
    {
        _motion = new SlideAnimation(this, 240);
        ClipToBounds = true;
    }

    public void ResizeImmediate(double width)
    {
        var clamped = Math.Clamp(width, 170, 480);
        _motion.Stop();
        _suppressAnimation = true;
        try
        {
            ExpandedWidth = clamped;
            if (IsOpen)
                SetWidth(clamped);
        }
        finally
        {
            _suppressAnimation = false;
        }
        InvalidateMeasure();
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public double ExpandedWidth
    {
        get => GetValue(ExpandedWidthProperty);
        set => SetValue(ExpandedWidthProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SetWidth(IsOpen ? ExpandedWidth : 0);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_suppressAnimation) return;
        if (change.Property != IsOpenProperty && change.Property != ExpandedWidthProperty) return;

        var target = IsOpen ? ExpandedWidth : 0;
        var start = Width;
        if (!this.IsAttachedToVisualTree() || double.IsNaN(start) || start == target)
        {
            _motion.Stop();
            SetWidth(target);
            return;
        }

        IsVisible = true;
        _motion.Start(progress =>
        {
            if (progress == 1)
                SetWidth(target);
            else
                Width = start + (target - start) * progress;
        });
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Child?.Measure(new Size(ExpandedWidth, availableSize.Height));
        return new Size(Math.Min(ExpandedWidth, availableSize.Width), Child?.DesiredSize.Height ?? 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Slide the full-size sidebar behind the clip while the workspace follows its edge.
        Child?.Arrange(new Rect(finalSize.Width - ExpandedWidth, 0, ExpandedWidth, finalSize.Height));
        return finalSize;
    }

    private void SetWidth(double width)
    {
        Width = width;
        IsVisible = width > 0;
    }
}
