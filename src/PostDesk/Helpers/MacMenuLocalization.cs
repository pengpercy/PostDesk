using System.Collections.Specialized;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace PostDesk.Helpers;

/// <summary>
/// macOS 原生菜单栏实时中英文切换适配（参照 KeeDesk MacMenuLocalization.cs）：
/// 1. 在原地翻译 AppKit 自动注入的系统菜单项（Services / Hide / Show All / Quit），保留原生回调；
/// 2. 通过 ObjC 同步更新 NSMenu.title 并触发 menuBar itemChanged:，解决 Avalonia 只更新 NSMenuItem.title 导致顶部菜单栏不刷新的坑。
/// </summary>
internal static class MacMenuLocalization
{
    public static void AttachWindowMenu(Window window, UiLocalization language)
    {
        if (!OperatingSystem.IsMacOS() || NativeMenu.GetMenu(window) is not { } menu) return;

        void Refresh() => Dispatcher.UIThread.Post(() =>
        {
            if (window.IsVisible)
                RefreshMenuBarTitles(menu);
        }, DispatcherPriority.Background);

        language.Changed += Refresh;
        window.Activated += (_, _) => Refresh();
        window.Closed += (_, _) => language.Changed -= Refresh;
    }

    public static void AttachAppMenu(NativeMenu menu, UiLocalization language)
    {
        if (!OperatingSystem.IsMacOS()) return;

        void Refresh()
        {
            foreach (var item in menu.Items.OfType<NativeMenuItem>())
                TranslateSystemItem(item, language.IsChinese);
        }

        Refresh();
        if (menu.Items is INotifyCollectionChanged items)
        {
            items.CollectionChanged += (_, e) =>
            {
                if (e.NewItems is null) return;
                foreach (var item in e.NewItems.OfType<NativeMenuItem>())
                    TranslateSystemItem(item, language.IsChinese);
            };
        }

        language.Changed += Refresh;
    }

    private static void TranslateSystemItem(NativeMenuItem item, bool isZh)
    {
        var translated = item.Header switch
        {
            "Services" or "服务" => isZh ? "服务" : "Services",
            "Hide PostDesk" or "隐藏 PostDesk" => isZh ? "隐藏 PostDesk" : "Hide PostDesk",
            "Hide Others" or "隐藏其他" => isZh ? "隐藏其他" : "Hide Others",
            "Show All" or "全部显示" => isZh ? "全部显示" : "Show All",
            "Quit" or "Quit PostDesk" or "退出 PostDesk" => isZh ? "退出 PostDesk" : "Quit PostDesk",
            _ => null
        };

        if (translated is null) return;
        item.Header = translated;
        if (translated is "Hide Others" or "隐藏其他")
            item.Gesture = new KeyGesture(Key.H, KeyModifiers.Meta | KeyModifiers.Alt);
    }

    public static void RefreshMenuBarTitles(NativeMenu menu)
    {
        var app = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
        var menuBar = Send(app, sel_registerName("mainMenu"));
        var count = Send(menuBar, sel_registerName("numberOfItems"));
        var itemAtIndex = sel_registerName("itemAtIndex:");
        var submenuSelector = sel_registerName("submenu");
        var titleSelector = sel_registerName("title");
        var utf8String = sel_registerName("UTF8String");
        var setTitle = sel_registerName("setTitle:");
        var itemChanged = sel_registerName("itemChanged:");

        // Avalonia updates NSMenuItem.title but only sets NSMenu.title when exporting
        // the submenu. The macOS menu bar displays NSMenu.title. Index 0 is the app menu.
        for (nint i = 1; i < count; i++)
        {
            var item = Send(menuBar, itemAtIndex, i);
            var submenu = Send(item, submenuSelector);
            if (submenu == 0) continue;

            var title = Send(item, titleSelector);
            var header = Marshal.PtrToStringUTF8(Send(title, utf8String));
            if (!menu.Items.Any(entry => entry is NativeMenuItem { Menu: not null } group && group.Header == header))
                continue;

            if (header == Marshal.PtrToStringUTF8(Send(Send(submenu, titleSelector), utf8String)))
                continue;

            SendVoid(submenu, setTitle, title);
            SendVoid(menuBar, itemChanged, item);
        }
    }

    private const string ObjcLib = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjcLib)]
    private static extern nint objc_getClass(string name);

    [DllImport(ObjcLib)]
    private static extern nint sel_registerName(string name);

    [DllImport(ObjcLib, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);

    [DllImport(ObjcLib, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, nint value);

    [DllImport(ObjcLib, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(nint receiver, nint selector, nint value);
}
