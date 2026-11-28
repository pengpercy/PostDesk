using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace PostDesk.Controls;

/// <summary>
/// 侧边栏集合/文件夹平滑折叠与展开容器（与 SlidingSidebar 共用 SlideAnimation，支持嵌套文件夹与中途反向接续）。
/// </summary>
public sealed class CollapsibleSection : Decorator
{
    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<CollapsibleSection, bool>(nameof(IsOpen), true);

    private readonly SlideAnimation _motion;
    private double _animatedHeight = double.NaN;

    public CollapsibleSection()
    {
        _motion = new SlideAnimation(this, 200);
        ClipToBounds = true;
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _animatedHeight = double.NaN;
        IsVisible = IsOpen;
        Opacity = IsOpen ? 1 : 0;
        InvalidateMeasure();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsOpenProperty) return;

        if (!this.IsAttachedToVisualTree())
        {
            _motion.Stop();
            _animatedHeight = double.NaN;
            IsVisible = IsOpen;
            Opacity = IsOpen ? 1 : 0;
            return;
        }

        var naturalHeight = MeasureNaturalHeight();
        var startHeight = !IsVisible ? 0 : (double.IsNaN(_animatedHeight) ? Bounds.Height : _animatedHeight);
        var targetHeight = IsOpen ? naturalHeight : 0;

        if (Math.Abs(targetHeight - startHeight) < 0.5)
        {
            _motion.Stop();
            Finish(IsOpen);
            return;
        }

        IsVisible = true;
        var startOpacity = Opacity;
        var targetOpacity = IsOpen ? 1.0 : 0.0;

        _motion.Start(progress =>
        {
            if (progress >= 1)
            {
                Finish(IsOpen);
            }
            else
            {
                var liveTarget = IsOpen ? MeasureNaturalHeight() : 0;
                _animatedHeight = Math.Max(0, startHeight + (liveTarget - startHeight) * progress);
                Opacity = startOpacity + (targetOpacity - startOpacity) * progress;
                InvalidateMeasure();
            }
        });
    }

    private void Finish(bool open)
    {
        _animatedHeight = double.NaN;
        Opacity = open ? 1 : 0;
        IsVisible = open;
        InvalidateMeasure();
    }

    private double MeasureNaturalHeight()
    {
        if (Child is null) return 0;
        var width = Bounds.Width > 0 ? Bounds.Width : 210;
        Child.Measure(new Size(width, double.PositiveInfinity));
        return Child.DesiredSize.Height;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is null || (!IsVisible && double.IsNaN(_animatedHeight)))
            return default;

        Child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        var desired = Child.DesiredSize;
        if (!double.IsNaN(_animatedHeight))
            return new Size(desired.Width, Math.Min(_animatedHeight, availableSize.Height));

        return IsOpen ? desired : new Size(desired.Width, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is not null)
            Child.Arrange(new Rect(0, 0, finalSize.Width, Math.Max(finalSize.Height, Child.DesiredSize.Height)));
        return finalSize;
    }
}
