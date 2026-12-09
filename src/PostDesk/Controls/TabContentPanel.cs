using Avalonia;
using Avalonia.Controls;

namespace PostDesk.Controls;

public sealed class TabContentPanel : Panel
{
    public static readonly StyledProperty<object?> SelectedPageProperty =
        AvaloniaProperty.Register<TabContentPanel, object?>(nameof(SelectedPage));

    private readonly SlideAnimation _motion;
    private object? _arrangedPage;

    static TabContentPanel() => AffectsArrange<TabContentPanel>(SelectedPageProperty);

    public TabContentPanel() => _motion = new SlideAnimation(this, 180);

    public object? SelectedPage
    {
        get => GetValue(SelectedPageProperty);
        set => SetValue(SelectedPageProperty, value);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _arrangedPage = null;
        _motion.Stop();
        Opacity = 1;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var page = SelectedPage;
        if (!ReferenceEquals(_arrangedPage, page))
        {
            _motion.Stop();
            if (_arrangedPage is not null && page is not null && IsEffectivelyVisible && TopLevel.GetTopLevel(this) is not null)
            {
                Opacity = 0.65;
                _motion.Start(progress => Opacity = 0.65 + 0.35 * progress);
            }
            else
            {
                Opacity = 1;
            }
            _arrangedPage = page;
        }
        return base.ArrangeOverride(finalSize);
    }
}
