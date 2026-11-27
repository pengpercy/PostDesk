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
        HeaderContent.Margin = new Thickness(DesktopWindowChrome.ButtonsOnLeft ? 98 : 12, 0, 0, 0);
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
