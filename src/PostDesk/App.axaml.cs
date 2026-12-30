using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Markup.Xaml;
using PostDesk.Helpers;
using PostDesk.Services;
using PostDesk.ViewModels;
using PostDesk.Views;

namespace PostDesk;

public partial class App : Application
{
    internal static SingleInstanceService? SingleInstance { get; set; }
    internal Win32PlatformOptions? WindowsOptions { get; init; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        if (OperatingSystem.IsLinux())
        {
            Resources["UiFont"] = new Avalonia.Media.FontFamily("fonts:Inter#Inter");
            Resources["MonoFont"] = new Avalonia.Media.FontFamily("DejaVu Sans Mono, Noto Sans Mono CJK SC, monospace");
        }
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

            var mainWindow = new MainWindow
            {
                DataContext = vm
            };
            desktop.MainWindow = mainWindow;
            // 退出前自动持久化所有已打开标签页（含未保存的临时请求草稿）与选中环境
            mainWindow.Closing += (_, _) => vm.SaveSession();

            SingleInstance?.SetActivateHandler(() =>
            {
                if (mainWindow.WindowState == WindowState.Minimized)
                    mainWindow.WindowState = WindowState.Normal;
                if (!mainWindow.IsVisible)
                    mainWindow.Show();
                mainWindow.Activate();
            });
            desktop.Exit += (_, _) =>
            {
                vm.SaveSession();
                SingleInstance?.Dispose();
                SingleInstance = null;
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
