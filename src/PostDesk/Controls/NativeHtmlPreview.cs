using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace PostDesk.Controls;

/// <summary>
/// 跨平台原生操作系统 WebView 封装（零浏览器打包体积、NativeAOT 兼容）：
/// - macOS: 系统 WebKit.framework (WKWebView)
/// - Windows: 系统 Edge WebView2 Runtime (纯 COM vtable + NativeLibrary 动态加载)
/// - Linux: 系统 libwebkit2gtk-4.1 / 4.0 + GtkPlug (X11 XID 嵌入)
/// </summary>
public sealed class NativeHtmlPreview : NativeControlHost
{
    public static readonly StyledProperty<string?> HtmlProperty =
        AvaloniaProperty.Register<NativeHtmlPreview, string?>(nameof(Html));

    public static readonly StyledProperty<string?> BaseUrlProperty =
        AvaloniaProperty.Register<NativeHtmlPreview, string?>(nameof(BaseUrl));

    public static readonly DirectProperty<NativeHtmlPreview, bool> IsSupportedProperty =
        AvaloniaProperty.RegisterDirect<NativeHtmlPreview, bool>(nameof(IsSupported), c => c.IsSupported);

    private INativeWebBackend? _backend;
    private bool _isSupported = true;

    public string? Html { get => GetValue(HtmlProperty); set => SetValue(HtmlProperty, value); }
    public string? BaseUrl { get => GetValue(BaseUrlProperty); set => SetValue(BaseUrlProperty, value); }
    public bool IsSupported
    {
        get => _isSupported;
        private set => SetAndRaise(IsSupportedProperty, ref _isSupported, value);
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        try
        {
            INativeWebBackend? backend = null;
            if (OperatingSystem.IsMacOS())
                backend = MacWebKitBackend.TryCreate();
            else if (OperatingSystem.IsWindows())
                backend = WinWebView2Backend.TryCreate(parent.Handle);
            else if (OperatingSystem.IsLinux())
                backend = LinuxWebKitGtkBackend.TryCreate();

            if (backend is not null)
            {
                _backend = backend;
                IsSupported = true;
                if (!string.IsNullOrEmpty(Html))
                    _backend.LoadHtml(Html!, NormalizeBaseUrl(BaseUrl));
                return backend.Handle;
            }
        }
        catch
        {
            // 任意平台缺少系统 WebView 运行时时优雅降级
        }

        IsSupported = false;
        return base.CreateNativeControlCore(parent);
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        if (_backend is not null)
        {
            _backend.Dispose();
            _backend = null;
            return;
        }
        base.DestroyNativeControlCore(control);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HtmlProperty || change.Property == BaseUrlProperty)
        {
            if (_backend is not null && !string.IsNullOrEmpty(Html))
                _backend.LoadHtml(Html!, NormalizeBaseUrl(BaseUrl));
        }
        else if (change.Property == BoundsProperty && _backend is not null)
        {
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
            _backend.Resize((int)Math.Max(1, Bounds.Width * scale), (int)Math.Max(1, Bounds.Height * scale));
        }
    }

    /// <summary>
    /// 当地址栏输入省略协议头（如 www.baidu.com）时自动补齐 https://，确保 WebView 正确解析相对路径资源。
    /// </summary>
    private static string? NormalizeBaseUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out _)) return trimmed;
        var withScheme = "https://" + trimmed;
        return Uri.TryCreate(withScheme, UriKind.Absolute, out _) ? withScheme : null;
    }

    private interface INativeWebBackend : IDisposable
    {
        IPlatformHandle Handle { get; }
        void LoadHtml(string html, string? baseUrl);
        void Resize(int pixelWidth, int pixelHeight);
    }

    // ────────────────────────────── macOS: WKWebView ──────────────────────────────
    private sealed class MacWebKitBackend : INativeWebBackend
    {
        private static bool _webKitLoaded;
        private nint _wkWebView;

        public IPlatformHandle Handle { get; }

        private MacWebKitBackend(nint wkWebView)
        {
            _wkWebView = wkWebView;
            Handle = new PlatformHandle(wkWebView, "NSView");
        }

        public static MacWebKitBackend? TryCreate()
        {
            if (!_webKitLoaded)
            {
                _webKitLoaded = NativeLibrary.TryLoad("/System/Library/Frameworks/WebKit.framework/WebKit", out _);
                if (!_webKitLoaded) return null;
            }

            var cls = objc_getClass("WKWebView");
            if (cls == 0) return null;

            var alloc = objc_msgSend(cls, sel_registerName("alloc"));
            if (alloc == 0) return null;

            var view = objc_msgSend_rect(alloc, sel_registerName("initWithFrame:"), default);
            return view == 0 ? null : new MacWebKitBackend(view);
        }

        public void LoadHtml(string html, string? baseUrl)
        {
            if (_wkWebView == 0) return;
            var nsHtml = CreateNSString(html);
            if (nsHtml == 0) return;

            nint nsBaseUrl = 0;
            try
            {
                if (!string.IsNullOrWhiteSpace(baseUrl) && Uri.TryCreate(baseUrl, UriKind.Absolute, out _))
                {
                    var nsUrlStr = CreateNSString(baseUrl);
                    if (nsUrlStr != 0)
                    {
                        var nsUrlCls = objc_getClass("NSURL");
                        nsBaseUrl = objc_msgSend_nint(nsUrlCls, sel_registerName("URLWithString:"), nsUrlStr);
                        objc_msgSend(nsUrlStr, sel_registerName("release"));
                    }
                }
                objc_msgSend_nint_nint(_wkWebView, sel_registerName("loadHTMLString:baseURL:"), nsHtml, nsBaseUrl);
            }
            finally
            {
                objc_msgSend(nsHtml, sel_registerName("release"));
            }
        }

        public void Resize(int pixelWidth, int pixelHeight) { }

        public void Dispose()
        {
            if (_wkWebView != 0)
            {
                objc_msgSend(_wkWebView, sel_registerName("release"));
                _wkWebView = 0;
            }
        }

        private static unsafe nint CreateNSString(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var nsStringCls = objc_getClass("NSString");
            var alloc = objc_msgSend(nsStringCls, sel_registerName("alloc"));
            if (alloc == 0) return 0;
            fixed (byte* ptr = bytes)
            {
                // NSUTF8StringEncoding = 4
                return objc_msgSend_bytes(alloc, sel_registerName("initWithBytes:length:encoding:"), (nint)ptr, (nuint)bytes.Length, 4);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CGRect { public double X, Y, W, H; }

        [DllImport("/usr/lib/libobjc.A.dylib")] private static extern nint objc_getClass(string name);
        [DllImport("/usr/lib/libobjc.A.dylib")] private static extern nint sel_registerName(string name);
        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nint objc_msgSend(nint receiver, nint selector);
        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nint objc_msgSend_nint(nint receiver, nint selector, nint arg1);
        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nint objc_msgSend_nint_nint(nint receiver, nint selector, nint arg1, nint arg2);
        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nint objc_msgSend_rect(nint receiver, nint selector, CGRect rect);
        [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nint objc_msgSend_bytes(nint receiver, nint selector, nint bytes, nuint length, nuint encoding);
    }

    // ────────────────────────────── Windows: System Edge WebView2 ──────────────────────────────
    private sealed unsafe class WinWebView2Backend : INativeWebBackend
    {
        private nint _hwnd;
        private nint _controller;
        private nint _webview;
        private string? _pendingHtml;
        private int _width = 600;
        private int _height = 400;
        private GCHandle _selfHandle;
        private nint _envCallbackPtr;
        private nint _ctrlCallbackPtr;

        public IPlatformHandle Handle { get; }

        private WinWebView2Backend(nint hwnd)
        {
            _hwnd = hwnd;
            Handle = new PlatformHandle(hwnd, "HWND");
            _selfHandle = GCHandle.Alloc(this);
        }

        public static WinWebView2Backend? TryCreate(nint parentHwnd)
        {
            var dllPath = FindSystemWebView2Dll();
            if (dllPath is null || !NativeLibrary.TryLoad(dllPath, out var lib))
                return null;

            if (!NativeLibrary.TryGetExport(lib, "CreateCoreWebView2EnvironmentWithOptions", out var procPtr))
                return null;

            const uint WS_CHILD = 0x40000000;
            const uint WS_VISIBLE = 0x10000000;
            const uint WS_CLIPCHILDREN = 0x02000000;
            var hwnd = CreateWindowExW(0, "STATIC", string.Empty, WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN,
                0, 0, 600, 400, parentHwnd, 0, 0, 0);
            if (hwnd == 0) return null;

            var backend = new WinWebView2Backend(hwnd);
            backend.StartInit(procPtr);
            return backend;
        }

        private void StartInit(nint createEnvProc)
        {
            var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PostDesk", "WebView2");
            Directory.CreateDirectory(userData);

            _envCallbackPtr = AllocComCallback(&OnEnvironmentCompleted, GCHandle.ToIntPtr(_selfHandle));
            var fn = (delegate* unmanaged[Stdcall]<char*, char*, nint, nint, int>)createEnvProc;
            fixed (char* dataPtr = userData)
            {
                fn(null, dataPtr, 0, _envCallbackPtr);
            }
        }

        public void LoadHtml(string html, string? baseUrl)
        {
            _pendingHtml = html;
            if (_webview == 0) return;
            // ICoreWebView2::NavigateToString is vtable slot 6
            var vtable = *(nint**)_webview;
            var navToString = (delegate* unmanaged[Stdcall]<nint, char*, int>)vtable[6];
            fixed (char* htmlPtr = html)
            {
                navToString(_webview, htmlPtr);
            }
        }

        public void Resize(int pixelWidth, int pixelHeight)
        {
            _width = Math.Max(1, pixelWidth);
            _height = Math.Max(1, pixelHeight);
            if (_hwnd != 0)
                MoveWindow(_hwnd, 0, 0, _width, _height, true);
            ApplyControllerBounds();
        }

        private void ApplyControllerBounds()
        {
            if (_controller == 0) return;
            // ICoreWebView2Controller::put_Bounds is vtable slot 6
            var vtable = *(nint**)_controller;
            var putBounds = (delegate* unmanaged[Stdcall]<nint, WinRect, int>)vtable[6];
            putBounds(_controller, new WinRect { Left = 0, Top = 0, Right = _width, Bottom = _height });
        }

        private void OnEnvCreated(nint env)
        {
            if (env == 0 || _hwnd == 0) return;
            _ctrlCallbackPtr = AllocComCallback(&OnControllerCompleted, GCHandle.ToIntPtr(_selfHandle));
            // ICoreWebView2Environment::CreateCoreWebView2Controller is vtable slot 3
            var vtable = *(nint**)env;
            var createCtrl = (delegate* unmanaged[Stdcall]<nint, nint, nint, int>)vtable[3];
            createCtrl(env, _hwnd, _ctrlCallbackPtr);
        }

        private void OnCtrlCreated(nint controller)
        {
            if (controller == 0) return;
            _controller = controller;
            ComAddRef(_controller);

            // ICoreWebView2Controller::get_CoreWebView2 is vtable slot 25
            var vtable = *(nint**)_controller;
            var getWebView = (delegate* unmanaged[Stdcall]<nint, nint*, int>)vtable[25];
            nint wv = 0;
            if (getWebView(_controller, &wv) == 0 && wv != 0)
            {
                _webview = wv;
                ApplyControllerBounds();
                if (!string.IsNullOrEmpty(_pendingHtml))
                    LoadHtml(_pendingHtml!, null);
            }
        }

        public void Dispose()
        {
            if (_controller != 0)
            {
                // ICoreWebView2Controller::Close is vtable slot 24
                var vtable = *(nint**)_controller;
                ((delegate* unmanaged[Stdcall]<nint, int>)vtable[24])(_controller);
                ComRelease(_controller);
                _controller = 0;
            }
            if (_webview != 0) { ComRelease(_webview); _webview = 0; }
            if (_hwnd != 0) { DestroyWindow(_hwnd); _hwnd = 0; }
            if (_envCallbackPtr != 0) { FreeComCallback(_envCallbackPtr); _envCallbackPtr = 0; }
            if (_ctrlCallbackPtr != 0) { FreeComCallback(_ctrlCallbackPtr); _ctrlCallbackPtr = 0; }
            if (_selfHandle.IsAllocated) _selfHandle.Free();
        }

        private static string? FindSystemWebView2Dll()
        {
            var arch = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => "arm64",
                Architecture.X86 => "x86",
                _ => "x64"
            };

            // 扫描系统已安装的 Edge WebView2 Runtime 或 Edge 浏览器目录，零打包体积
            string[] roots =
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "EdgeWebView", "Application"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "EdgeWebView", "Application"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "EdgeWebView", "Application"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application")
            ];

            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (var verDir in Directory.EnumerateDirectories(root).OrderDescending())
                {
                    var candidate = Path.Combine(verDir, "EBWebView", arch, "EmbeddedBrowserWebView.dll");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinRect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ComCallbackObj
        {
            public nint VTable;
            public nint UserData;
        }

        private static nint AllocComCallback(delegate* unmanaged[Stdcall]<nint, int, nint, int> invokeFn, nint userData)
        {
            var vtable = (nint*)NativeMemory.Alloc((nuint)(4 * sizeof(nint)));
            vtable[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&ComQueryInterface;
            vtable[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ComAddRefStub;
            vtable[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ComReleaseStub;
            vtable[3] = (nint)invokeFn;

            var obj = (ComCallbackObj*)NativeMemory.Alloc((nuint)sizeof(ComCallbackObj));
            obj->VTable = (nint)vtable;
            obj->UserData = userData;
            return (nint)obj;
        }

        private static void FreeComCallback(nint ptr)
        {
            var obj = (ComCallbackObj*)ptr;
            if (obj->VTable != 0) NativeMemory.Free((void*)obj->VTable);
            NativeMemory.Free(obj);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int ComQueryInterface(nint self, Guid* riid, nint* ppv) { *ppv = self; return 0; }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint ComAddRefStub(nint self) => 1;

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint ComReleaseStub(nint self) => 1;

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int OnEnvironmentCompleted(nint self, int hr, nint env)
        {
            if (hr == 0 && env != 0)
            {
                var obj = (ComCallbackObj*)self;
                if (GCHandle.FromIntPtr(obj->UserData).Target is WinWebView2Backend backend)
                    backend.OnEnvCreated(env);
            }
            return 0;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int OnControllerCompleted(nint self, int hr, nint controller)
        {
            if (hr == 0 && controller != 0)
            {
                var obj = (ComCallbackObj*)self;
                if (GCHandle.FromIntPtr(obj->UserData).Target is WinWebView2Backend backend)
                    backend.OnCtrlCreated(controller);
            }
            return 0;
        }

        private static void ComAddRef(nint obj)
        {
            var vtable = *(nint**)obj;
            ((delegate* unmanaged[Stdcall]<nint, uint>)vtable[1])(obj);
        }

        private static void ComRelease(nint obj)
        {
            var vtable = *(nint**)obj;
            ((delegate* unmanaged[Stdcall]<nint, uint>)vtable[2])(obj);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style,
            int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

        [DllImport("user32.dll")]
        private static extern bool MoveWindow(nint hwnd, int x, int y, int width, int height, bool repaint);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(nint hwnd);
    }

    // ────────────────────────────── Linux: System WebKitGTK ──────────────────────────────
    private sealed unsafe class LinuxWebKitGtkBackend : INativeWebBackend
    {
        private nint _plug;
        private nint _webView;
        private delegate* unmanaged[Cdecl]<nint, byte*, byte*, void> _loadHtml;
        private delegate* unmanaged[Cdecl]<nint, void> _destroyWidget;

        public IPlatformHandle Handle { get; }

        private LinuxWebKitGtkBackend(nint plug, nint webView, nint xid,
            delegate* unmanaged[Cdecl]<nint, byte*, byte*, void> loadHtml,
            delegate* unmanaged[Cdecl]<nint, void> destroyWidget)
        {
            _plug = plug;
            _webView = webView;
            _loadHtml = loadHtml;
            _destroyWidget = destroyWidget;
            Handle = new PlatformHandle(xid, "XID");
        }

        public static LinuxWebKitGtkBackend? TryCreate()
        {
            if (!NativeLibrary.TryLoad("libgtk-3.so.0", out var gtk))
                return null;

            if (!NativeLibrary.TryLoad("libwebkit2gtk-4.1.so.0", out var webkit)
                && !NativeLibrary.TryLoad("libwebkit2gtk-4.0.so.37", out webkit))
                return null;

            if (!NativeLibrary.TryGetExport(gtk, "gtk_init_check", out var initPtr)
                || !NativeLibrary.TryGetExport(gtk, "gtk_plug_new", out var plugNewPtr)
                || !NativeLibrary.TryGetExport(gtk, "gtk_plug_get_id", out var plugGetIdPtr)
                || !NativeLibrary.TryGetExport(gtk, "gtk_container_add", out var addPtr)
                || !NativeLibrary.TryGetExport(gtk, "gtk_widget_show_all", out var showAllPtr)
                || !NativeLibrary.TryGetExport(gtk, "gtk_widget_destroy", out var destroyPtr)
                || !NativeLibrary.TryGetExport(webkit, "webkit_web_view_new", out var wvNewPtr)
                || !NativeLibrary.TryGetExport(webkit, "webkit_web_view_load_html", out var loadHtmlPtr))
                return null;

            int argc = 0;
            if (((delegate* unmanaged[Cdecl]<int*, nint*, int>)initPtr)(&argc, null) == 0)
                return null;

            var plug = ((delegate* unmanaged[Cdecl]<nint, nint>)plugNewPtr)(0);
            if (plug == 0) return null;

            var webView = ((delegate* unmanaged[Cdecl]<nint>)wvNewPtr)();
            if (webView == 0)
            {
                ((delegate* unmanaged[Cdecl]<nint, void>)destroyPtr)(plug);
                return null;
            }

            ((delegate* unmanaged[Cdecl]<nint, nint, void>)addPtr)(plug, webView);
            ((delegate* unmanaged[Cdecl]<nint, void>)showAllPtr)(plug);
            var xid = ((delegate* unmanaged[Cdecl]<nint, nint>)plugGetIdPtr)(plug);
            if (xid == 0)
            {
                ((delegate* unmanaged[Cdecl]<nint, void>)destroyPtr)(plug);
                return null;
            }

            return new LinuxWebKitGtkBackend(plug, webView, xid,
                (delegate* unmanaged[Cdecl]<nint, byte*, byte*, void>)loadHtmlPtr,
                (delegate* unmanaged[Cdecl]<nint, void>)destroyPtr);
        }

        public void LoadHtml(string html, string? baseUrl)
        {
            if (_webView == 0) return;
            var htmlBytes = Encoding.UTF8.GetBytes(html + "\0");
            var baseBytes = string.IsNullOrWhiteSpace(baseUrl) ? null : Encoding.UTF8.GetBytes(baseUrl + "\0");
            fixed (byte* h = htmlBytes)
            fixed (byte* b = baseBytes)
            {
                _loadHtml(_webView, h, b);
            }
        }

        public void Resize(int pixelWidth, int pixelHeight) { }

        public void Dispose()
        {
            if (_plug != 0)
            {
                _destroyWidget(_plug);
                _plug = 0;
                _webView = 0;
            }
        }
    }
}
