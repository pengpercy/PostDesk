using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Markup.Xaml;
using PostDesk.Helpers;
using PostDesk.ViewModels;
using PostDesk.Views;

namespace PostDesk;

public partial class App : Application
{
    internal Win32PlatformOptions? WindowsOptions { get; init; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        if (DesktopWindowChrome.LinuxButtonSide is { } side)
        {
            var key = side == CaptionButtonSide.Left ? "LinuxCaptionOnLeft" : "LinuxCaptionOnRight";
            Styles.Add((Styles)this.FindResource("LinuxWindowChromeStyles")!);
            Styles.Add(new Style(selector => selector.Is<Window>())
            {
                Setters = { new Setter(Window.WindowDecorationsThemeProperty, this.FindResource(key)) }
            });
        }
        else if (OperatingSystem.IsWindows())
            Styles.Add((Styles)this.FindResource("WindowsCaptionStyles")!);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        DesktopWindowChrome.AttachLinuxWindowChrome();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var localization = new UiLocalization(this);
            var vm = new MainWindowViewModel(localization);
            DataContext = vm;
            if (OperatingSystem.IsMacOS() && NativeMenu.GetMenu(this) is { } appMenu)
                MacMenuLocalization.AttachAppMenu(appMenu, localization);

            desktop.MainWindow = new MainWindow
            {
                DataContext = vm
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
