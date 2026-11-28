using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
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
        HeaderBrand.IsVisible = !DesktopWindowChrome.ButtonsOnLeft;
        // 左侧按钮在禁用最大化时仅 2 枚（67px），留 80px 保持与标题的呼吸间距；启用最大化时为 98px + 12px = 110px
        var leftInset = !DesktopWindowChrome.ButtonsOnLeft
            ? 12
            : OperatingSystem.IsMacOS() ? 80 : (CanMaximize ? 110 : 80);
        HeaderContent.Margin = new Thickness(leftInset, 0, 0, 0);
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

    private void DragTitleBar(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        BeginMoveDrag(e);
        e.Handled = true;
    }
}
