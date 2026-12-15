using System.ComponentModel;
using Avalonia;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PostDesk.Controls;
using PostDesk.Helpers;
using PostDesk.ViewModels;

namespace PostDesk.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _workspace;
    private SettingsWindow? _settings;
    private ImportWindow? _import;
    private SaveRequestWindow? _saveDialog;
    private WorkspaceManagerWindow? _workspaceManager;
    private ToolboxWindow? _toolboxWindow;
    private bool _nativeMenuAttached;
    private readonly List<(NativeMenuItem Item, string Zh, string En)> _localizedMenuItems = [];
    private RequestTabViewModel? _draggedTab;
    private Control? _draggedTabVisual;
    private double _dragStartX;
    private bool _isDraggingTab;
    private bool _isResizingSidebar;
    private double _sidebarResizeStartX;
    private double _sidebarResizeStartWidth;
    private IPointer? _utilityResizePointer;
    private double _utilityResizeStartX;
    private double _utilityResizeStartWidth;
    private readonly SlideAnimation _utilityPageMotion;
    private readonly TranslateTransform _utilityPageOffset = new();
    private Control? _visibleUtilityPage;
    private object? _highlightedSearchResult;

    public MainWindow()
    {
        InitializeComponent();
        // 点击窗口内任意非可聚焦空白区域时主动清除 TextBox 焦点（对齐浏览器/原生应用体验）
        AddHandler(PointerPressedEvent, OnWindowPointerPressedClearFocus, RoutingStrategies.Tunnel, handledEventsToo: true);
        _utilityPageMotion = new SlideAnimation(UtilityPages, 200);
        UtilityPages.RenderTransform = _utilityPageOffset;
        SearchBackdrop.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        MacTitleBarInsets.AttachTrafficLightsCentering(this, titleBarHeight: 40);
        TitleTabs.AddHandler(PointerPressedEvent, OnTitleTabPointerPressed, RoutingStrategies.Tunnel);
        TitleTabs.AddHandler(PointerMovedEvent, OnTitleTabPointerMoved, RoutingStrategies.Tunnel);
        TitleTabs.AddHandler(PointerReleasedEvent, OnTitleTabPointerReleased, RoutingStrategies.Tunnel);
        TitleTabs.AddHandler(PointerCaptureLostEvent, OnTitleTabPointerCaptureLost, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => AttachWorkspace();
        Opened += (_, _) =>
        {
            AttachNativeMenu();
            _ = Task.Delay(3000).ContinueWith(_ =>
                Dispatcher.UIThread.Post(() =>
                {
                    if (_workspace is { } ws)
                        _ = ws.Preferences.CheckForUpdatesSilentlyAsync();
                }));
        };
        WorkspacePanes.SizeChanged += (_, _) => UpdateUtilityDrawerWidth();
        SidebarPane.SizeChanged += (_, _) => UpdateUtilityDrawerWidth();
        TabBarTrack.SizeChanged += (_, _) => RecalculateTabWidth();
        if (OperatingSystem.IsMacOS())
        {
            Background = Avalonia.Media.Brushes.Transparent;
            TransparencyLevelHint = [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.None];
            PropertyChanged += (_, e) => { if (e.Property == ActualTransparencyLevelProperty) UpdateSidebarMaterial(); };
            Opened += (_, _) => UpdateSidebarMaterial();
            ActualThemeVariantChanged += (_, _) => Dispatcher.UIThread.Post(UpdateSidebarMaterial, DispatcherPriority.Background);
        }
    }

    private void UpdateSidebarMaterial()
    {
        bool blur = ActualTransparencyLevel == WindowTransparencyLevel.Blur || ActualTransparencyLevel == WindowTransparencyLevel.AcrylicBlur;
        Classes.Set("nativeSidebar", blur && Glass.TryApplySidebarMaterial(this));
    }

    private void OnWindowPointerPressedClearFocus(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (FocusManager?.GetFocusedElement() is not Visual focused) return;
        var focusedTextBox = focused as TextBox ?? focused.FindAncestorOfType<TextBox>();
        if (focusedTextBox is null) return;

        if (e.Source is Visual source)
        {
            // 点击仍在当前输入框内，或点到了其他可聚焦控件（按钮/输入框/复选框等）时交给默认焦点流转
            for (Visual? cur = source; cur is not null && !ReferenceEquals(cur, this); cur = cur.GetVisualParent())
            {
                if (ReferenceEquals(cur, focusedTextBox)) return;
                if (cur is InputElement { Focusable: true, IsEffectivelyEnabled: true }) return;
            }
        }

        Focus();
    }

    private void AttachWorkspace()
    {
        if (_workspace is not null)
        {
            _workspace.SettingsRequested -= ShowSettings;
            _workspace.ImportRequested -= ShowImport;
            _workspace.SaveRequested -= ShowSaveRequest;
            _workspace.WorkspaceManagerRequested -= ShowWorkspaceManager;
            _workspace.ToolboxRequested -= ShowToolbox;
            _workspace.PropertyChanged -= WorkspaceChanged;
            _workspace.Activity.Changed -= SyncActivityHighlight;
            _workspace.Language.Changed -= UpdateNativeMenuHeaders;
            _workspace.Tabs.CollectionChanged -= TabsCollectionChanged;
        }
        _workspace = DataContext as MainWindowViewModel;
        if (_workspace is null) return;
        _workspace.ClipboardWriter = text => Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
        _workspace.BinaryFilePicker = async () => (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions())).FirstOrDefault()?.TryGetLocalPath();
        _workspace.ExportWriter = async text =>
        {
            if (await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = "postdesk.postman_collection.json", DefaultExtension = "json" }) is { } file)
            {
                using var stream = await file.OpenWriteAsync();
                using var writer = new StreamWriter(stream);
                await writer.WriteAsync(text);
            }
        };
        _workspace.ResponseDownloadSaver = async (suggestedName, bytes) =>
        {
            var ext = Path.GetExtension(suggestedName).TrimStart('.');
            var options = new FilePickerSaveOptions
            {
                SuggestedFileName = suggestedName,
                DefaultExtension = string.IsNullOrEmpty(ext) ? null : ext
            };
            if (await StorageProvider.SaveFilePickerAsync(options) is not { } file)
                return null;
            await using var stream = await file.OpenWriteAsync();
            await stream.WriteAsync(bytes);
            return file.TryGetLocalPath() ?? file.Name;
        };
        _workspace.FolderOpener = path => _ = Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path));
        _workspace.SettingsRequested += ShowSettings;
        _workspace.ImportRequested += ShowImport;
        _workspace.SaveRequested += ShowSaveRequest;
        _workspace.WorkspaceManagerRequested += ShowWorkspaceManager;
        _workspace.ToolboxRequested += ShowToolbox;
        _workspace.PropertyChanged += WorkspaceChanged;
        _workspace.Activity.Changed += SyncActivityHighlight;
        _workspace.Language.Changed += UpdateNativeMenuHeaders;
        _workspace.Tabs.CollectionChanged += TabsCollectionChanged;
        UpdateUtilityDrawerWidth();
        SyncUtilityPage(animate: false);
        RecalculateTabWidth();
    }

    private void TabsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        => RecalculateTabWidth();

    private void RecalculateTabWidth()
    {
        if (_workspace is null) return;
        // 预留新建按钮(28px + 3px)与右侧留白(12px)
        var available = TabBarTrack.Bounds.Width - 46;
        if (available > 0)
            _workspace.UpdateTabWidth(available);
    }

    internal static ImportFile ToImportFile(IStorageFile file) => new(file.Name, file.OpenReadAsync);

    private void WorkspaceChanged(object? sender, PropertyChangedEventArgs change)
    {
        if (change.PropertyName == nameof(MainWindowViewModel.IsSideBySide))
            UpdateUtilityDrawerWidth();
        if (change.PropertyName == nameof(MainWindowViewModel.IsSearchOpen))
        {
            if (_workspace?.IsSearchOpen == false)
                SyncSearchResultHighlight(null);
            Dispatcher.UIThread.Post(UpdateSearchFocus, DispatcherPriority.Input);
        }
        if (change.PropertyName == nameof(MainWindowViewModel.Utility))
            SyncUtilityPage(animate: UtilityDrawer.IsOpen);
        if (change.PropertyName == nameof(MainWindowViewModel.ActiveTab))
        {
            SyncRequestTabHighlight();
            Dispatcher.UIThread.Post(() => GetSelectedRequestTab()?.BringIntoView(), DispatcherPriority.Loaded);
        }
    }

    private Control? GetSelectedRequestTab() => _workspace?.ActiveTab is { } tab &&
        TitleTabs.ContainerFromItem(tab) is ContentPresenter presenter ? presenter.Child : null;

    private void LayoutRequestTabHighlight(object? sender, EventArgs e) => SyncRequestTabHighlight();

    private void SyncRequestTabHighlight()
    {
        var selected = GetSelectedRequestTab();
        if (selected is not null || _workspace?.ActiveTab is null)
            SelectedRequestTabHighlight.MoveTo(selected);
    }

    private void LayoutActivityHighlight(object? sender, EventArgs e) => SyncActivityHighlight();

    private void SyncActivityHighlight()
    {
        var activity = _workspace?.Activity.Value;
        var selected = ActivityButtons.Children.OfType<Button>().FirstOrDefault(button => Equals(button.CommandParameter, activity));
        SelectedActivityHighlight.MoveTo(selected);
    }

    private void LayoutUtilityHighlight(object? sender, EventArgs e)
    {
        var utility = _workspace?.Utility;
        var selected = UtilityButtons.Children.OfType<Button>().FirstOrDefault(button => Equals(button.CommandParameter, utility));
        SelectedUtilityHighlight.MoveTo(selected);
    }

    private void SyncUtilityPage(bool animate)
    {
        var next = _workspace?.Utility switch
        {
            "Code" => (Control)UtilityCodePage,
            "Docs" => UtilityDocsPage,
            "Info" => UtilityInfoPage,
            _ => null
        };
        if (ReferenceEquals(next, _visibleUtilityPage)) return;

        _utilityPageMotion.Stop();
        _utilityPageOffset.Y = 0;
        UtilityPages.Opacity = 1;
        // Keep the current page visible while the drawer slides closed.
        if (next is null) return;

        if (_visibleUtilityPage is not null) _visibleUtilityPage.IsVisible = false;
        _visibleUtilityPage = next;
        next.IsVisible = true;
        if (!animate || !UtilityPages.IsAttachedToVisualTree()) return;

        void Apply(double progress)
        {
            _utilityPageOffset.Y = 10 * (1 - progress);
            UtilityPages.Opacity = 0.65 + 0.35 * progress;
        }
        Apply(0);
        _utilityPageMotion.Start(Apply);
    }

    private void ShowSettings()
    {
        if (_workspace is null) return;
        if (_settings is { } window) { window.Activate(); return; }
        var settings = new SettingsWindow { DataContext = _workspace.Preferences };
        settings.Closed += (_, _) => _settings = null;
        _settings = settings;
        settings.Show(this);
    }

    private void ShowImport(ImportViewModel model)
    {
        if (_import is { } window) { window.Activate(); return; }
        var import = new ImportWindow(model);
        import.Closed += (_, _) => _import = null;
        _import = import;
        _ = import.ShowDialog((Window?)_settings ?? this);
    }

    private void ShowSaveRequest(SaveRequestViewModel model)
    {
        if (_saveDialog is { } window) { window.Activate(); return; }
        var dialog = new SaveRequestWindow(model);
        dialog.Closed += (_, _) => _saveDialog = null;
        _saveDialog = dialog;
        _ = dialog.ShowDialog(this);
    }

    private void ShowWorkspaceManager(WorkspaceManagerViewModel model)
    {
        if (_workspaceManager is { } window) { window.Activate(); return; }
        var dialog = new WorkspaceManagerWindow(model);
        dialog.Closed += (_, _) => _workspaceManager = null;
        _workspaceManager = dialog;
        _ = dialog.ShowDialog(this);
    }

    private void ShowToolbox(ToolboxViewModel model)
    {
        if (_toolboxWindow is { } window)
        {
            window.DataContext = model;
            window.Activate();
            return;
        }
        var dialog = new ToolboxWindow { DataContext = model };
        dialog.Closed += (_, _) => _toolboxWindow = null;
        _toolboxWindow = dialog;
        dialog.Show(this);
    }

    private void ScrollRequestTabs(object? sender, PointerWheelEventArgs e)
    {
        if (TabScroller.Extent.Width <= TabScroller.Viewport.Width || e.Delta.X != 0) return;
        TabScroller.Offset = new Vector(TabScroller.Offset.X - e.Delta.Y * 65, 0);
        e.Handled = true;
    }

    private Control? GetTabVisual(RequestTabViewModel tab) =>
        TitleTabs.ContainerFromItem(tab) is ContentPresenter presenter ? presenter.Child : null;

    private void OnTitleTabPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_workspace is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.ClickCount != 1)
            return;

        if (e.Source is not Visual source) return;
        // 忽略关闭按钮的点击，不触发选项卡拖拽
        if (source.FindAncestorOfType<Button>(includeSelf: true) is { } btn && btn.Classes.Contains("tabClose"))
            return;

        var tabBorder = source.FindAncestorOfType<Border>(includeSelf: true);
        while (tabBorder is not null && !tabBorder.Classes.Contains("requestTab"))
            tabBorder = tabBorder.FindAncestorOfType<Border>();

        if (tabBorder?.DataContext is not RequestTabViewModel tab)
            return;

        // 按下即刻激活选项卡，消除等待松开鼠标的延迟感
        if (!ReferenceEquals(_workspace.ActiveTab, tab))
            _workspace.Activate(tab);

        _draggedTab = tab;
        _draggedTabVisual = tabBorder;
        _dragStartX = e.GetPosition(TitleTabs).X;
        _isDraggingTab = false;
    }

    private void OnTitleTabPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_workspace is null || _draggedTab is null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            FinishTabDrag();
            return;
        }

        var currentX = e.GetPosition(TitleTabs).X;
        var dx = currentX - _dragStartX;

        // 超过 6px 位移才进入拖拽态，避免普通点击切换时产生抖动
        if (!_isDraggingTab)
        {
            if (Math.Abs(dx) < 6) return;
            _isDraggingTab = true;
            e.Pointer.Capture(TitleTabs);
            if (!ReferenceEquals(_workspace.ActiveTab, _draggedTab))
                _workspace.Activate(_draggedTab);
        }

        var currentIndex = _workspace.Tabs.IndexOf(_draggedTab);
        if (currentIndex < 0)
        {
            FinishTabDrag();
            return;
        }

        // 越过相邻选项卡中线时交换顺序，并同步平移起点坐标以保持光标跟手
        var tabPitch = _workspace.TabWidth + 3.0;
        var targetIndex = currentIndex;
        if (dx > tabPitch * 0.5 && currentIndex < _workspace.Tabs.Count - 1)
            targetIndex = currentIndex + 1;
        else if (dx < -tabPitch * 0.5 && currentIndex > 0)
            targetIndex = currentIndex - 1;

        if (targetIndex != currentIndex)
        {
            ClearDraggedVisualTransform();
            _workspace.MoveTab(currentIndex, targetIndex);
            _dragStartX += (targetIndex - currentIndex) * tabPitch;
            dx = currentX - _dragStartX;
            _draggedTabVisual = GetTabVisual(_draggedTab);
        }

        if (_draggedTabVisual is null)
            _draggedTabVisual = GetTabVisual(_draggedTab);

        if (_draggedTabVisual is not null)
        {
            _draggedTabVisual.ZIndex = 10;
            _draggedTabVisual.RenderTransform = new TranslateTransform(dx, 0);
        }

        SyncRequestTabHighlight();
        e.Handled = true;
    }

    private void OnTitleTabPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_draggedTab is null) return;
        var wasDragging = _isDraggingTab;
        if (wasDragging)
            e.Pointer.Capture(null);
        FinishTabDrag();
        if (wasDragging)
            e.Handled = true;
    }

    private void OnTitleTabPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_isDraggingTab)
            FinishTabDrag();
    }

    private void ClearDraggedVisualTransform()
    {
        if (_draggedTabVisual is not null)
        {
            _draggedTabVisual.RenderTransform = null;
            _draggedTabVisual.ZIndex = 0;
        }
    }

    private void FinishTabDrag()
    {
        ClearDraggedVisualTransform();
        _draggedTab = null;
        _draggedTabVisual = null;
        _isDraggingTab = false;
        Dispatcher.UIThread.Post(SyncRequestTabHighlight, DispatcherPriority.Loaded);
    }

    private void DragTitleBar(object? sender, PointerPressedEventArgs e)
    {
        // The macOS backend handles both drag and double-click on TitleBar elements.
        if (OperatingSystem.IsMacOS() || e.ClickCount != 1
            || e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;

        BeginMoveDrag(e);
        e.Handled = true;
    }

    private void DragSidebarEmptySpace(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.ClickCount != 1) return;
        if (e.Source is Visual visual &&
            (visual.FindAncestorOfType<Button>(includeSelf: true) is not null
             || visual.FindAncestorOfType<TextBox>(includeSelf: true) is not null
             || visual.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>(includeSelf: true) is not null))
            return;

        BeginMoveDrag(e);
        e.Handled = true;
    }

    private void SearchBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual visual && (ReferenceEquals(visual, SearchPanel) || visual.GetVisualAncestors().Contains(SearchPanel)))
            return;

        _workspace?.CloseSearchCommand.Execute(null);
        e.Handled = true;
    }

    private void UpdateSearchFocus()
    {
        if (_workspace?.IsSearchOpen == true)
            SearchBox.Focus();
        else if (FocusManager?.GetFocusedElement() is not Visual focused || SearchBackdrop.IsVisualAncestorOf(focused))
            SearchTrigger.Focus();
    }

    private void LayoutSearchResultHighlight(object? sender, EventArgs e) => SyncSearchResultHighlight();

    private void OnSearchSelectionChanged(object? sender, SelectionChangedEventArgs e) => SyncSearchResultHighlight();

    private void SyncSearchResultHighlight()
    {
        var index = SearchResultList.SelectedIndex;
        var row = _workspace?.IsSearchOpen == true && index >= 0 ? SearchResultList.ContainerFromIndex(index) : null;
        if (row?.TranslatePoint(default, SearchHighlightTrack) is not { } position ||
            position.Y >= SearchHighlightTrack.Bounds.Height || position.Y + row.Bounds.Height <= 0)
            row = null;
        SyncSearchResultHighlight(row);
    }

    private void SyncSearchResultHighlight(Control? row)
    {
        var selected = row is null ? null : SearchResultList.SelectedItem;
        SelectedSearchResultHighlight.MoveTo(row, animate: !ReferenceEquals(_highlightedSearchResult, selected));
        _highlightedSearchResult = selected;
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (_workspace?.IsSearchOpen != true || e.KeyModifiers != KeyModifiers.None) return;

        switch (e.Key)
        {
            case Key.Down:
            case Key.Up:
                if (SearchResultList.ItemCount > 0)
                {
                    var offset = e.Key == Key.Down ? 1 : -1;
                    SearchResultList.SelectedIndex = Math.Clamp(SearchResultList.SelectedIndex + offset, 0, SearchResultList.ItemCount - 1);
                }
                break;
            case Key.Enter when e.Source is not Button:
                if (SearchResultList.SelectedItem is RequestTabViewModel request)
                    request.ActivateCommand.Execute(null);
                break;
            case Key.Escape:
                _workspace.CloseSearchCommand.Execute(null);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnSearchResultTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual visual && visual.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is RequestTabViewModel request)
            request.ActivateCommand.Execute(null);
    }

    private void SnippetSettingsBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual visual && (ReferenceEquals(visual, SnippetSettingsPanel) || visual.GetVisualAncestors().Contains(SnippetSettingsPanel)))
            return;

        _workspace?.CloseSnippetSettingsCommand.Execute(null);
        e.Handled = true;
    }

    private void OnNavRenameBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && sender is TextBox box && box.IsVisible)
        {
            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
            }, DispatcherPriority.Input);
        }
    }

    private void OnNavRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: NavigationRow row }) return;
        if (e.Key == Key.Enter)
        {
            row.CommitRenameCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            row.CancelRenameCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnNavRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: NavigationRow row })
            row.CommitRenameCommand.Execute(null);
    }

    private void OnNavRowKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Control { DataContext: NavigationRow row } || row.IsRenaming) return;
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.KeyModifiers == primary && e.Key == Key.E)
        {
            row.BeginRenameCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == primary && e.Key == Key.D)
        {
            row.DuplicateCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Back or Key.Delete)
        {
            row.DeleteCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnEnvRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: EnvironmentRow row }) return;
        if (e.Key == Key.Enter)
        {
            row.CommitRenameCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            row.CancelRenameCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnEnvRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: EnvironmentRow row })
            row.CommitRenameCommand.Execute(null);
    }

    private void OnEnvRowKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Control { DataContext: EnvironmentRow row } || row.IsRenaming || !row.CanModify) return;
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.KeyModifiers == primary && e.Key == Key.E)
        {
            row.BeginRenameCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == primary && e.Key == Key.D)
        {
            row.DuplicateCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Back or Key.Delete)
        {
            row.DeleteCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnSidebarResizePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            SidebarPane.ResizeImmediate(224);
            e.Handled = true;
            return;
        }
        _isResizingSidebar = true;
        _sidebarResizeStartX = e.GetPosition(this).X;
        _sidebarResizeStartWidth = SidebarPane.ExpandedWidth;
        e.Pointer.Capture(SidebarResizeGrip);
        e.Handled = true;
    }

    private void OnSidebarResizeMoved(object? sender, PointerEventArgs e)
    {
        if (!_isResizingSidebar) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _isResizingSidebar = false;
            e.Pointer.Capture(null);
            return;
        }
        var delta = e.GetPosition(this).X - _sidebarResizeStartX;
        SidebarPane.ResizeImmediate(Math.Clamp(_sidebarResizeStartWidth + delta, 170, 480));
        e.Handled = true;
    }

    private void OnSidebarResizeReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isResizingSidebar) return;
        _isResizingSidebar = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void UpdateUtilityDrawerWidth()
    {
        var available = WorkspacePanes.Bounds.Width;
        if (available <= 0 || _utilityResizePointer is not null) return;
        var preferred = _workspace?.UtilityDrawerWidth ?? Math.Clamp(available - 700, 290, 384);
        var width = ClampUtilityDrawerWidth(preferred);
        if (UtilityDrawer.ExpandedWidth != width)
            UtilityDrawer.ResizeImmediate(width);
    }

    private double ClampUtilityDrawerWidth(double width)
    {
        const double minimumDrawerWidth = 230;
        var workspaceWidth = _workspace?.IsSideBySide == true ? 480 : 360;
        var available = WorkspacePanes.Bounds.Width - 42 - 40 - SidebarPane.Bounds.Width - workspaceWidth;
        return Math.Clamp(width, minimumDrawerWidth, Math.Max(minimumDrawerWidth, available));
    }

    private void OnUtilityResizePressed(object? sender, PointerPressedEventArgs e)
    {
        if (_utilityResizePointer is not null || e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
            return;

        if (e.ClickCount == 2)
        {
            _workspace?.SaveUtilityDrawerWidth(null);
            UpdateUtilityDrawerWidth();
        }
        else
        {
            _utilityResizePointer = e.Pointer;
            _utilityResizeStartX = e.GetPosition(this).X;
            _utilityResizeStartWidth = UtilityDrawer.ExpandedWidth;
            e.Pointer.Capture(UtilityResizeGrip);
        }
        e.Handled = true;
    }

    private void OnUtilityResizeMoved(object? sender, PointerEventArgs e)
    {
        if (!ReferenceEquals(_utilityResizePointer, e.Pointer)) return;
        UtilityDrawer.ResizeImmediate(ClampUtilityDrawerWidth(_utilityResizeStartWidth + _utilityResizeStartX - e.GetPosition(this).X));
        e.Handled = true;
    }

    private void OnUtilityResizeReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(_utilityResizePointer, e.Pointer) || e.InitialPressMouseButton != MouseButton.Left) return;
        FinishUtilityResize();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnUtilityResizeCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (ReferenceEquals(_utilityResizePointer, e.Pointer)) FinishUtilityResize();
    }

    private void FinishUtilityResize()
    {
        _utilityResizePointer = null;
        if (UtilityDrawer.ExpandedWidth != _utilityResizeStartWidth)
            _workspace?.SaveUtilityDrawerWidth(UtilityDrawer.ExpandedWidth);
        UpdateUtilityDrawerWidth();
    }

    private void AttachNativeMenu()
    {
        if (!OperatingSystem.IsMacOS() || _nativeMenuAttached || _workspace is not { } workspace) return;
        _nativeMenuAttached = true;
        _localizedMenuItems.Clear();

        NativeMenuItem Track(string zh, string en, string? gesture = null, System.Windows.Input.ICommand? command = null, object? parameter = null)
        {
            var item = new NativeMenuItem(workspace.Language.IsChinese ? zh : en)
            {
                Gesture = string.IsNullOrEmpty(gesture) ? null : KeyGesture.Parse(gesture),
                Command = command,
                CommandParameter = parameter
            };
            _localizedMenuItems.Add((item, zh, en));
            return item;
        }

        var menu = new NativeMenu();

        // 文件 / File
        var fileMenu = new NativeMenu();
        fileMenu.Items.Add(Track("新建请求", "New Request", "Cmd+N", workspace.NewRequestCommand));

        var protoSubMenu = new NativeMenu();
        foreach (var (label, param) in new[]
        {
            ("HTTP", "Http"), ("GraphQL", "GraphQL"), ("gRPC", "Grpc"), ("WebSocket", "WebSocket"),
            ("Socket.IO", "SocketIO"), ("SSE", "Sse"), ("MQTT", "Mqtt"), ("SOAP", "Soap"), ("Kafka", "Kafka"), ("MCP", "Mcp")
        })
        {
            protoSubMenu.Items.Add(new NativeMenuItem(label)
            {
                Command = workspace.NewProtocolCommand,
                CommandParameter = param
            });
        }
        var protoParent = Track("新建协议请求", "New Protocol Request");
        protoParent.Menu = protoSubMenu;
        fileMenu.Items.Add(protoParent);
        fileMenu.Items.Add(new NativeMenuItemSeparator());
        fileMenu.Items.Add(Track("导入 cURL / Postman...", "Import cURL / Postman...", "Cmd+I", workspace.OpenImportCommand));
        fileMenu.Items.Add(Track("导出集合...", "Export Collections...", "Shift+Cmd+E", workspace.Preferences.ExportCommand));
        fileMenu.Items.Add(new NativeMenuItemSeparator());
        fileMenu.Items.Add(Track("保存请求", "Save Request", "Cmd+S", workspace.SaveActiveCommand));
        fileMenu.Items.Add(Track("另存为...", "Save As...", "Shift+Cmd+S", workspace.SaveActiveAsCommand));
        fileMenu.Items.Add(Track("关闭当前标签", "Close Tab", "Cmd+W", workspace.CloseActiveCommand));
        var fileTop = Track("文件", "File");
        fileTop.Menu = fileMenu;
        menu.Items.Add(fileTop);

        // 请求 / Request
        var reqMenu = new NativeMenu();
        reqMenu.Items.Add(Track("发送请求", "Send Request", "Cmd+Enter", workspace.SendActiveCommand));
        reqMenu.Items.Add(Track("运行当前集合 (Runner)", "Run Collection", "Shift+Cmd+R", workspace.RunActiveCollectionCommand));
        reqMenu.Items.Add(new NativeMenuItemSeparator());
        reqMenu.Items.Add(Track("代码生成 (Code Snippet)", "Code Snippet", "Alt+Cmd+C", workspace.ToggleUtilityCommand, "Code"));
        reqMenu.Items.Add(Track("接口文档", "Documentation", "Alt+Cmd+D", workspace.ToggleUtilityCommand, "Docs"));
        reqMenu.Items.Add(Track("请求信息", "Request Info", "Alt+Cmd+I", workspace.ToggleUtilityCommand, "Info"));
        reqMenu.Items.Add(new NativeMenuItemSeparator());
        reqMenu.Items.Add(Track("复制响应正文", "Copy Response Body", "Shift+Cmd+C", workspace.CopyActiveResponseCommand));
        reqMenu.Items.Add(Track("在响应中查找", "Find in Response", "Cmd+F", workspace.ToggleActiveResponseSearchCommand));
        var reqTop = Track("请求", "Request");
        reqTop.Menu = reqMenu;
        menu.Items.Add(reqTop);

        // 视图 / View
        var viewMenu = new NativeMenu();
        viewMenu.Items.Add(Track("全局快速搜索", "Quick Search", "Cmd+K", workspace.OpenSearchCommand));
        viewMenu.Items.Add(new NativeMenuItemSeparator());
        viewMenu.Items.Add(Track("展开 / 收起侧边栏", "Toggle Sidebar", "Cmd+B", workspace.ToggleSidebarCommand));
        viewMenu.Items.Add(Track("切换上下 / 左右分栏", "Toggle Split Layout", "Cmd+OemBackslash", workspace.ToggleSplitCommand));
        viewMenu.Items.Add(Track("展开 / 收起控制台", "Toggle Console", "Alt+Cmd+L", workspace.ToggleConsoleCommand));
        viewMenu.Items.Add(Track("清空控制台", "Clear Console", "Ctrl+Cmd+K", workspace.ClearConsoleCommand));
        viewMenu.Items.Add(new NativeMenuItemSeparator());
        viewMenu.Items.Add(Track("集合", "Collections", "Cmd+D1", workspace.SelectActivityCommand, "Collections"));
        viewMenu.Items.Add(Track("环境", "Environments", "Cmd+D2", workspace.SelectActivityCommand, "Environments"));
        viewMenu.Items.Add(Track("历史记录", "History", "Cmd+D3", workspace.SelectActivityCommand, "History"));
        viewMenu.Items.Add(Track("协议列表", "Protocols", "Cmd+D4", workspace.SelectActivityCommand, "Protocols"));
        viewMenu.Items.Add(new NativeMenuItemSeparator());
        viewMenu.Items.Add(Track("环境变量预览", "Environment Preview", "Alt+Cmd+E", workspace.ToggleEnvironmentCommand));
        viewMenu.Items.Add(Track("Cookies", "Cookies", "Alt+Cmd+K", workspace.OpenCookiesCommand));
        var viewTop = Track("视图", "View");
        viewTop.Menu = viewMenu;
        menu.Items.Add(viewTop);

        NativeMenu.SetMenu(this, menu);
        MacMenuLocalization.AttachWindowMenu(this, workspace.Language);
    }

    private void UpdateNativeMenuHeaders()
    {
        if (!OperatingSystem.IsMacOS() || _workspace is not { } workspace) return;
        var isZh = workspace.Language.IsChinese;
        foreach (var (item, zh, en) in _localizedMenuItems)
            item.Header = isZh ? zh : en;
    }
}
