using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using PostDesk.Helpers;
using PostDesk.ViewModels;

namespace PostDesk.Views;

public partial class SettingsWindow : Window
{
    private SettingsWindowViewModel? _settings;

    public SettingsWindow()
    {
        InitializeComponent();
        MacTitleBarInsets.AttachTrafficLightsCentering(this, titleBarHeight: 40);
        // 左侧按钮平台（macOS/Linux）红绿灯停靠在左侧边栏顶部 40px 内，隐藏左侧品牌头避免重叠
        HeaderContent.IsVisible = !DesktopWindowChrome.ButtonsOnLeft;
        DataContextChanged += (_, _) => Subscribe();
        Closed += (_, _) =>
        {
            if (_settings is not null) _settings.CloseRequested -= Close;
        };
    }

    private void Subscribe()
    {
        if (_settings is not null) _settings.CloseRequested -= Close;
        _settings = DataContext as SettingsWindowViewModel;
        if (_settings is not null) _settings.CloseRequested += Close;
    }

    private void LayoutSectionHighlight(object? sender, EventArgs e)
    {
        var active = SectionNavList.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.Classes.Contains("active"));
        SectionNavHighlight.MoveTo(active);
    }

    private void DragTitleBar(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        BeginMoveDrag(e);
        e.Handled = true;
    }
}
