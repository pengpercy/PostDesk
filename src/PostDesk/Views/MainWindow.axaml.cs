using System.ComponentModel;
using Avalonia;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PostDesk.Helpers;
using PostDesk.ViewModels;

namespace PostDesk.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _workspace;
    private SettingsWindow? _settings;
    private ImportWindow? _import;

    public MainWindow()
    {
        InitializeComponent();
        MacTitleBarInsets.AttachTrafficLightsCentering(this, titleBarHeight: 40);
        DataContextChanged += (_, _) => AttachWorkspace();
        Opened += (_, _) => AttachNativeMenu();
        SizeChanged += (_, e) => UtilityDrawer.Width = Math.Clamp(e.NewSize.Width - 700, 290, 384);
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

    private void AttachWorkspace()
    {
        if (_workspace is not null)
        {
            _workspace.SettingsRequested -= ShowSettings;
            _workspace.ImportRequested -= ShowImport;
            _workspace.PropertyChanged -= WorkspaceChanged;
            _workspace.Activity.Changed -= SyncActivityHighlight;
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
        _workspace.FolderOpener = path => _ = Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path));
        _workspace.SettingsRequested += ShowSettings;
        _workspace.ImportRequested += ShowImport;
        _workspace.PropertyChanged += WorkspaceChanged;
        _workspace.Activity.Changed += SyncActivityHighlight;
    }

    internal static ImportFile ToImportFile(IStorageFile file) => new(file.Name, file.OpenReadAsync);

    private void WorkspaceChanged(object? sender, PropertyChangedEventArgs change)
    {
        if (change.PropertyName == nameof(MainWindowViewModel.IsSearchOpen) && _workspace?.IsSearchOpen == true)
            Dispatcher.UIThread.Post(() => SearchBox.Focus(), DispatcherPriority.Input);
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

    private void ScrollRequestTabs(object? sender, PointerWheelEventArgs e)
    {
        if (TabScroller.Extent.Width <= TabScroller.Viewport.Width || e.Delta.X != 0) return;
        TabScroller.Offset = new Vector(TabScroller.Offset.X - e.Delta.Y * 65, 0);
        e.Handled = true;
    }

    private void DragTitleBar(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else BeginMoveDrag(e);
        e.Handled = true;
    }

    private void AttachNativeMenu()
    {
        if (!OperatingSystem.IsMacOS() || _workspace is not { } workspace) return;
        var menu = new NativeMenu();
        AddMenu("File", ("New request", workspace.NewRequestCommand), ("Import", workspace.OpenImportCommand), ("Save", workspace.SaveActiveCommand), ("Close", workspace.CloseActiveCommand));
        AddMenu("View", ("Search", workspace.OpenSearchCommand), ("Console", workspace.ToggleConsoleCommand), ("Split", workspace.ToggleSplitCommand), ("Settings", workspace.OpenSettingsCommand));
        AddMenu("Request", ("Send", workspace.SendActiveCommand));
        NativeMenu.SetMenu(this, menu);

        void AddMenu(string name, params (string Label, System.Windows.Input.ICommand Command)[] items)
        {
            var child = new NativeMenu();
            foreach (var (label, command) in items) child.Items.Add(new NativeMenuItem(label) { Command = command });
            menu.Items.Add(new NativeMenuItem(name) { Menu = child });
        }
    }
}
