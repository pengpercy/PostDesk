using Avalonia;
using Avalonia.Media;
using PostDesk.Helpers;
using PostDesk.Services;

namespace PostDesk;

sealed class Program
{
    private const string AppId = "PostDesk";

    [STAThread]
    public static void Main(string[] args)
    {
        // 在 Avalonia 启动前检测单实例，避免在 OnFrameworkInitializationCompleted 内退出导致 dispatcher 异常
        if (SingleInstanceService.TryCreate(AppId, out var singleInstance))
        {
            App.SingleInstance = singleInstance;
        }
        else if (SingleInstanceService.NotifyExisting(AppId))
        {
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var windowsOptions = OperatingSystem.IsWindows() ? new Win32PlatformOptions() : null;
        var builder = AppBuilder.Configure(() => new App { WindowsOptions = windowsOptions })
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace()
            .With(new MacOSPlatformOptions
            {
                DisableDefaultApplicationMenuItems = false,
                DisableSetProcessName = true,
                DisableAvaloniaAppDelegate = false
            });

        if (windowsOptions is not null)
            builder.With(windowsOptions);

        if (OperatingSystem.IsLinux())
        {
            builder.With(new FontManagerOptions
            {
                DefaultFamilyName = "fonts:Inter#Inter",
                FontFallbacks =
                [
                    new FontFallback { FontFamily = new FontFamily("Noto Sans CJK SC") },
                    new FontFallback { FontFamily = new FontFamily("Source Han Sans SC") },
                    new FontFallback { FontFamily = new FontFamily("HarmonyOS Sans SC") },
                    new FontFallback { FontFamily = new FontFamily("MiSans") },
                    new FontFallback { FontFamily = new FontFamily("WenQuanYi Micro Hei") },
                    new FontFallback { FontFamily = new FontFamily("Noto Sans CJK TC") },
                ]
            });
        }

        if (DesktopWindowChrome.LinuxButtonSide is not null)
        {
#pragma warning disable AVALONIA_X11_CSD
            builder.With(new X11PlatformOptions { EnableDrawnDecorations = true });
#pragma warning restore AVALONIA_X11_CSD
        }

        return builder;
    }
}
