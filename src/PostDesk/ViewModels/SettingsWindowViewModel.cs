using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls;
using PostDesk.Views;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.Models;
using PostDesk.Core.Storage;
using PostDesk.Services;

namespace PostDesk.ViewModels;

public enum UpdateDialogStage { Checking, ReleaseDiscovered, Downloading, Extracting, Ready, UpToDate, Failed }

public sealed partial class SettingsWindowViewModel : ObservableObject
{
    private readonly MainWindowViewModel _workspace;
    private readonly PostDeskStore? _store;
    private readonly UpdateService _updateService = new();
    private ReleaseInfo? _availableRelease;
    private UpdateWindow? _updateWindow;
    private CancellationTokenSource? _updateCancellation;
    private string? _stagedUpdate;
    private string? _skippedVersion;
    [ObservableProperty] private bool _autoInstallUpdates;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdatePrompt), nameof(IsUpdateProgress), nameof(UpdateWindowTitle),
        nameof(UpdateStageText), nameof(IsUpdateIndeterminate), nameof(IsUpdateExtracting), nameof(ShowUpdateCancel), nameof(CanCancelUpdate),
        nameof(ShowUpdateReady), nameof(ShowUpdateDismiss))]
    private UpdateDialogStage _updateStage = UpdateDialogStage.Checking;

    [ObservableProperty] private bool _reopenWorkspace = true;
    [ObservableProperty] private bool _restoreTabs = true;
    [ObservableProperty] private bool _verifySsl = true;
    [ObservableProperty] private bool _showLineNumbers = true;
    [ObservableProperty] private bool _showCertificates;
    [ObservableProperty] private bool _autoCheckUpdates = true;
    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private double _downloadProgress;
    [ObservableProperty] private string _updateStatus = string.Empty;
    [ObservableProperty] private string _availableVersion = string.Empty;
    [ObservableProperty] private string _editorFont = OperatingSystem.IsLinux() ? "DejaVu Sans Mono" : "SF Mono";
    [ObservableProperty] private double _editorFontSize = 12;
    [ObservableProperty] private int _timeoutSeconds = 30;
    [ObservableProperty] private int _maxResponseSizeMb = 50;
    [ObservableProperty] private bool _sendNoCacheHeader = true;
    [ObservableProperty] private bool _followRedirects = true;
    [ObservableProperty] private int _maxRedirects = 10;
    [ObservableProperty] private int _retentionDays = 30;
    [ObservableProperty] private string _proxyUrl = string.Empty;

    internal SettingsWindowViewModel(MainWindowViewModel workspace, PostDeskStore? store)
    {
        _workspace = workspace;
        _store = store;
        var language = workspace.Language;
        Sections = ChoiceGroup.From(language, "General", "Appearance", "Network", "Data", "About PostDesk");
        Languages = new(language, ("System", "Match System"), ("English", "English"), ("Chinese", "简体中文"));
        Themes = new(language, ("System", "Match System"), ("Light", "Light"), ("Dark", "Dark"));
        Accents = new(language, ("System", "Match System"), ("Blue", "Blue"));
        Density = ChoiceGroup.From(language, "Compact", "Standard");
        Layout = ChoiceGroup.From(language, "Stacked", "Side by side");
        DefaultProtocol = new(language, ("Http", "HTTP"), ("Grpc", "gRPC"), ("WebSocket", "WebSocket"), ("Mqtt", "MQTT"));
        ProxyModes = new(language, ("Off", "Off"), ("System", "Use System Proxy"), ("Custom", "Custom Proxy"));
        BindChoice(nameof(Languages), Languages);
        BindChoice(nameof(Themes), Themes);
        BindChoice(nameof(Accents), Accents);
        BindChoice(nameof(Density), Density);
        BindChoice(nameof(Layout), Layout);
        BindChoice(nameof(DefaultProtocol), DefaultProtocol);
        BindChoice(nameof(ProxyModes), ProxyModes);
        BindSetting(nameof(ReopenWorkspace), () => ReopenWorkspace, value => ReopenWorkspace = value);
        BindSetting(nameof(RestoreTabs), () => RestoreTabs, value => RestoreTabs = value);
        BindSetting(nameof(VerifySsl), () => VerifySsl, value => VerifySsl = value);
        BindSetting(nameof(ShowLineNumbers), () => ShowLineNumbers, value => ShowLineNumbers = value);
        BindSetting(nameof(AutoCheckUpdates), () => AutoCheckUpdates, value => AutoCheckUpdates = value);
        BindSetting(nameof(AutoInstallUpdates), () => AutoInstallUpdates, value => AutoInstallUpdates = value);
        _skippedVersion = _store?.GetSetting("preferences.SkippedUpdateVersion");
        BindTextSetting(nameof(EditorFont), () => EditorFont, value => { if (EditorFonts.Contains(value)) EditorFont = value; });
        BindSetting(nameof(EditorFontSize), () => EditorFontSize, value => { if (EditorSizes.Contains(value)) EditorFontSize = value; });
        BindSetting(nameof(TimeoutSeconds), () => TimeoutSeconds, value => TimeoutSeconds = Math.Clamp(value, 0, 3600));
        BindSetting(nameof(MaxResponseSizeMb), () => MaxResponseSizeMb, value => MaxResponseSizeMb = Math.Clamp(value, 0, 2048));
        BindSetting(nameof(SendNoCacheHeader), () => SendNoCacheHeader, value => SendNoCacheHeader = value);
        BindSetting(nameof(FollowRedirects), () => FollowRedirects, value => FollowRedirects = value);
        BindSetting(nameof(MaxRedirects), () => MaxRedirects, value => MaxRedirects = Math.Clamp(value, 0, 100));
        BindSetting(nameof(RetentionDays), () => RetentionDays, value => { if (RetentionOptions.Contains(value)) RetentionDays = value; });
        BindTextSetting(nameof(ProxyUrl), () => ProxyUrl, value => ProxyUrl = value);

        Sections.Changed += NotifySection;
        void ApplyLanguage() => language.Apply(Languages.Value switch
        {
            "Chinese" => true,
            "English" => false,
            _ => Helpers.UiLocalization.DetectSystemIsChinese()
        });
        void ApplyTheme()
        {
            if (Avalonia.Application.Current is { } app)
                app.RequestedThemeVariant = Themes.Value switch
                {
                    "Light" => ThemeVariant.Light,
                    "Dark" => ThemeVariant.Dark,
                    _ => ThemeVariant.Default
                };
        }
        Languages.Changed += ApplyLanguage;
        Themes.Changed += ApplyTheme;
        ApplyLanguage();
        ApplyTheme();
        Density.Changed += () => OnPropertyChanged(nameof(TableRowHeight));
        Layout.Changed += () => workspace.IsSideBySide = Layout.Value == "Side by side";
        ProxyModes.Changed += () =>
        {
            OnPropertyChanged(nameof(ShowCustomProxy));
            workspace.NotifyProxy();
        };
    }

    private void BindChoice(string property, ChoiceGroup choices)
    {
        var key = $"preferences.{property}";
        if (_store?.GetSetting(key) is { } saved)
            choices.Set(saved);
        choices.Changed += () => _store?.SetSetting(key, choices.Value);
    }

    private void BindSetting<T>(string property, Func<T> get, Action<T> restore) where T : IParsable<T> =>
        BindTextSetting(property, () => Convert.ToString(get(), CultureInfo.InvariantCulture) ?? string.Empty, saved =>
        {
            if (T.TryParse(saved, CultureInfo.InvariantCulture, out var value))
                restore(value);
        });

    private void BindTextSetting(string property, Func<string> get, Action<string> restore)
    {
        var key = $"preferences.{property}";
        if (_store?.GetSetting(key) is { } saved)
            restore(saved);
        PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == property)
                _store?.SetSetting(key, get());
        };
    }

    public ChoiceGroup Sections { get; }
    public ChoiceGroup Languages { get; }
    public ChoiceGroup Themes { get; }
    public ChoiceGroup Accents { get; }
    public ChoiceGroup Density { get; }
    public ChoiceGroup Layout { get; }
    public ChoiceGroup DefaultProtocol { get; }
    public ChoiceGroup ProxyModes { get; }
    public bool ShowGeneral => Sections.Value == "General";
    public bool ShowAppearance => Sections.Value == "Appearance";
    public bool ShowNetwork => Sections.Value == "Network";
    public bool ShowData => Sections.Value == "Data";
    public bool ShowAbout => Sections.Value == "About PostDesk";
    public bool ShowCustomProxy => ProxyModes.Value == "Custom";
    public double TableRowHeight => Density.Value == "Compact" ? 27 : 34;
    public RequestProtocol NewProtocol => Enum.Parse<RequestProtocol>(DefaultProtocol.Value);
    public string CurrentVersion => AppVersionProvider.GetCurrentVersion();
    public string BuildText => $"{BuildInfo.AppName} v{CurrentVersion} · {BuildInfo.BuildDate}";
    public bool HasUpdateAvailable => _availableRelease is not null;
    public bool CanCheckUpdate => !IsCheckingUpdate && !IsDownloadingUpdate;
    public string AvailableReleaseNotes => string.IsNullOrWhiteSpace(_availableRelease?.Body)
        ? (_workspace.Language.IsChinese ? "包含功能优化与稳定性修复。" : "Includes improvements and bug fixes.")
        : _availableRelease!.Body!.Trim();
    public string UpdatePillText => IsDownloadingUpdate
        ? $"{DownloadProgress:0}%"
        : AvailableVersion;
    public string UpdateButtonLabel => _workspace.Language.IsChinese ? "检查更新" : "Check for Updates";
    public string InstallUpdateLabel => _workspace.Language.IsChinese ? $"立即更新至 {AvailableVersion}" : $"Update to {AvailableVersion}";
    public string AutoCheckUpdatesLabel => _workspace.Language.IsChinese ? "启动时自动检查更新" : "Automatically check for updates on launch";
    public string OpenReleasePageLabel => _workspace.Language.IsChinese ? "查看发布页" : "View Release Page";
    public string OpenFolderLabel => OperatingSystem.IsMacOS() ? _workspace.Language.Text("ShowInFinder", "Show in Finder") : _workspace.Language.Text("OpenFolder", "Open folder");
    public string WorkspaceLocation => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public Avalonia.Media.FontFamily CodeFont => OperatingSystem.IsLinux()
        ? new($"{EditorFont}, DejaVu Sans Mono, Noto Sans Mono CJK SC, monospace")
        : new($"{EditorFont}, SF Mono, Menlo, Consolas, DejaVu Sans Mono, monospace");
    partial void OnEditorFontChanged(string value) => OnPropertyChanged(nameof(CodeFont));
    public string[] EditorFonts { get; } = ["SF Mono", "Menlo", "Consolas", "DejaVu Sans Mono"];
    public double[] EditorSizes { get; } = [11, 12, 13, 14, 15, 16];
    public int[] Timeouts { get; } = [10, 30, 60, 120];
    public int[] RetentionOptions { get; } = [7, 30, 90, 365];
    public event Action? CloseRequested;

    private void NotifySection()
    {
        OnPropertyChanged(nameof(ShowGeneral));
        OnPropertyChanged(nameof(ShowAppearance));
        OnPropertyChanged(nameof(ShowNetwork));
        OnPropertyChanged(nameof(ShowData));
        OnPropertyChanged(nameof(ShowAbout));
    }

    internal void Translate()
    {
        foreach (var group in new[] { Sections, Languages, Themes, Accents, Density, Layout, DefaultProtocol, ProxyModes }) group.Translate();
        OnPropertyChanged(nameof(OpenFolderLabel));
        OnPropertyChanged(nameof(UpdateButtonLabel));
        OnPropertyChanged(nameof(InstallUpdateLabel));
        OnPropertyChanged(nameof(AutoCheckUpdatesLabel));
        OnPropertyChanged(nameof(OpenReleasePageLabel));
        OnPropertyChanged(nameof(UpdateWindowTitle));
        OnPropertyChanged(nameof(UpdateStageText));
        OnPropertyChanged(nameof(UpdatePromptTitle));
        OnPropertyChanged(nameof(UpdateDescription));
        OnPropertyChanged(nameof(UpdateNotesLabel));
        OnPropertyChanged(nameof(AutoInstallLabel));
        OnPropertyChanged(nameof(SkipUpdateLabel));
        OnPropertyChanged(nameof(RemindLaterLabel));
        OnPropertyChanged(nameof(DownloadUpdateLabel));
        OnPropertyChanged(nameof(CancelUpdateLabel));
        OnPropertyChanged(nameof(InstallRestartLabel));
        OnPropertyChanged(nameof(DismissUpdateLabel));
    }

    partial void OnIsCheckingUpdateChanged(bool value) => OnPropertyChanged(nameof(CanCheckUpdate));
    partial void OnIsDownloadingUpdateChanged(bool value)
    {
        OnPropertyChanged(nameof(CanCheckUpdate));
        OnPropertyChanged(nameof(UpdatePillText));
        _workspace.NotifyUpdateProgress();
    }

    partial void OnDownloadProgressChanged(double value)
    {
        OnPropertyChanged(nameof(UpdatePillText));
        _workspace.NotifyUpdateProgress();
    }

    partial void OnAvailableVersionChanged(string value)
    {
        OnPropertyChanged(nameof(HasUpdateAvailable));
        OnPropertyChanged(nameof(AvailableReleaseNotes));
        OnPropertyChanged(nameof(UpdatePillText));
        OnPropertyChanged(nameof(InstallUpdateLabel));
        _workspace.NotifyUpdateAvailable(triggerBanner: !string.IsNullOrEmpty(value));
    }

    [RelayCommand] private void Close() => CloseRequested?.Invoke();
    [RelayCommand] private void OpenImport() => _workspace.OpenImportCommand.Execute(null);
    [RelayCommand] private Task ExportAsync() => _workspace.ExportCollectionsAsync();
    [RelayCommand] private void ShowWorkspace() => _workspace.OpenFolder(WorkspaceLocation);
    [RelayCommand] private void ToggleCertificates() => ShowCertificates = !ShowCertificates;

    private string L(string zh, string en) => _workspace.Language.IsChinese ? zh : en;
    public bool IsUpdatePrompt => UpdateStage == UpdateDialogStage.ReleaseDiscovered;
    public bool IsUpdateProgress => !IsUpdatePrompt;
    public bool IsUpdateExtracting => UpdateStage == UpdateDialogStage.Extracting;
    public bool IsUpdateIndeterminate => UpdateStage == UpdateDialogStage.Checking;
    public bool ShowUpdateCancel => UpdateStage is UpdateDialogStage.Checking or UpdateDialogStage.Downloading or UpdateDialogStage.Extracting;
    public bool CanCancelUpdate => UpdateStage != UpdateDialogStage.Extracting;
    public bool ShowUpdateReady => UpdateStage == UpdateDialogStage.Ready;
    public bool ShowUpdateDismiss => UpdateStage is UpdateDialogStage.UpToDate or UpdateDialogStage.Failed;
    public bool CanInstallUpdate => UpdateAssetSelector.CanInstallCurrentPlatform;
    public string UpdateWindowTitle => IsUpdatePrompt ? L("软件更新", "Software Update") : L("正在更新 PostDesk", "Updating PostDesk");
    public string UpdateNotesLabel => L("更新信息：", "Release notes:");
    public string AutoInstallLabel => L("以后自动下载并安装更新", "Automatically download and install updates");
    public string SkipUpdateLabel => L("跳过这个版本", "Skip This Version");
    public string RemindLaterLabel => L("稍后提醒我", "Remind Me Later");
    public string DownloadUpdateLabel => CanInstallUpdate ? L("安装更新", "Install Update") : L("前往下载页", "Download Page");
    public string CancelUpdateLabel => L("取消", "Cancel");
    public string InstallRestartLabel => L("安装并重启应用", "Install and Restart");
    public string DismissUpdateLabel => L("好", "OK");
    public string UpdatePromptTitle => L("新版本的 PostDesk 已经发布", "A new version of PostDesk is available");
    public string UpdateDescription => L($"PostDesk {AvailableVersion} 可供下载，您现在的版本是 {CurrentVersion}。要现在下载吗？",
        $"PostDesk {AvailableVersion} is available. You have {CurrentVersion}. Would you like to download it now?");
    public string UpdateStageText => UpdateStage switch
    {
        UpdateDialogStage.Checking => L("正在检查更新…", "Checking for updates…"),
        UpdateDialogStage.Downloading => L("正在下载更新…", "Downloading update…"),
        UpdateDialogStage.Extracting => L("正在解压更新…", "Extracting update…"),
        UpdateDialogStage.Ready => L("可以开始安装了", "Ready to install"),
        UpdateDialogStage.UpToDate => L("当前已是最新版本", "You're up to date"),
        UpdateDialogStage.Failed => L("更新失败", "Update failed"),
        _ => string.Empty
    };

    private void ShowUpdateWindow()
    {
        if (_updateWindow is { IsVisible: true } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var window = new UpdateWindow { DataContext = this };
        _updateWindow = window;
        window.Closing += (_, e) => e.Cancel = !CanCancelUpdate;
        window.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_updateWindow, window)) return;
            _updateWindow = null;
            _updateCancellation?.Cancel();
        };
        var desktop = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        var owner = desktop?.Windows.FirstOrDefault(w => w != window && w.IsVisible && w.IsActive)
                    ?? desktop?.MainWindow;
        if (owner is { IsVisible: true }) window.Show(owner);
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.Show();
        }
    }

    [RelayCommand]
    public Task CheckForUpdatesAsync()
    {
        if (_updateWindow is { IsVisible: true } || IsDownloadingUpdate || IsCheckingUpdate)
        {
            ShowUpdateWindow();
            return Task.CompletedTask;
        }
        UpdateStage = UpdateDialogStage.Checking;
        UpdateStatus = string.Empty;
        DownloadProgress = 0;
        ShowUpdateWindow();
        return CheckForUpdatesCoreAsync(silent: false);
    }

    public async Task CheckForUpdatesSilentlyAsync()
    {
        if (!AutoCheckUpdates || IsCheckingUpdate || IsDownloadingUpdate) return;
        await CheckForUpdatesCoreAsync(silent: true);
    }

    private CancellationTokenSource BeginUpdateOperation()
    {
        _updateCancellation?.Cancel();
        _updateCancellation = new CancellationTokenSource();
        return _updateCancellation;
    }

    private async Task CheckForUpdatesCoreAsync(bool silent)
    {
        using var cts = BeginUpdateOperation();
        IsCheckingUpdate = true;
        UpdateStage = UpdateDialogStage.Checking;
        try
        {
            var release = await _updateService.CheckForUpdatesAsync(CurrentVersion, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if (release is not null)
            {
                if (silent && _updateWindow is null && string.Equals(release.TagName, _skippedVersion, StringComparison.OrdinalIgnoreCase))
                    return;
                _stagedUpdate = null;
                _availableRelease = release;
                AvailableVersion = release.TagName;
                OnPropertyChanged(nameof(UpdateDescription));
                UpdateStatus = L($"发现新版本 {release.TagName}。", $"New version {release.TagName} is available.");
                UpdateStage = UpdateDialogStage.ReleaseDiscovered;
                if (silent && _updateWindow is null && AutoInstallUpdates && CanInstallUpdate)
                {
                    IsCheckingUpdate = false;
                    await DownloadAndPrepareUpdateAsync();
                    if (ShowUpdateReady) ShowUpdateWindow();
                }
            }
            else if (!silent || _updateWindow is not null)
            {
                _availableRelease = null;
                AvailableVersion = string.Empty;
                UpdateStatus = L($"PostDesk {CurrentVersion} 是目前最新的版本。", $"PostDesk {CurrentVersion} is the latest version.");
                UpdateStage = UpdateDialogStage.UpToDate;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (_updateWindow is not null)
            {
                UpdateStatus = L("已取消，请重新检查更新。", "Cancelled. Check for updates again.");
                UpdateStage = UpdateDialogStage.Failed;
            }
        }
        catch (Exception ex)
        {
            if (!silent || _updateWindow is not null)
            {
                UpdateStatus = L($"检查更新失败：{ex.Message}", $"Update check failed: {ex.Message}");
                UpdateStage = UpdateDialogStage.Failed;
            }
        }
        finally
        {
            if (ReferenceEquals(_updateCancellation, cts)) _updateCancellation = null;
            IsCheckingUpdate = false;
            OnPropertyChanged(nameof(HasUpdateAvailable));
        }
    }

    [RelayCommand]
    private void InstallUpdate()
    {
        if (_availableRelease is null) return;
        if (!IsDownloadingUpdate && !IsCheckingUpdate && !ShowUpdateReady) UpdateStage = UpdateDialogStage.ReleaseDiscovered;
        ShowUpdateWindow();
    }

    [RelayCommand]
    private async Task DownloadAndPrepareUpdateAsync()
    {
        if (_availableRelease is null || IsDownloadingUpdate || IsCheckingUpdate) return;
        if (!CanInstallUpdate)
        {
            OpenReleasePage();
            _updateWindow?.Close();
            return;
        }
        var asset = UpdateAssetSelector.SelectPreferredAsset(_availableRelease);
        if (asset is null)
        {
            UpdateStatus = L("未找到适合当前系统的安装包。", "No compatible update package found.");
            UpdateStage = UpdateDialogStage.Failed;
            return;
        }

        using var cts = BeginUpdateOperation();
        IsDownloadingUpdate = true;
        _stagedUpdate = null;
        DownloadProgress = 0;
        UpdateStatus = string.Empty;
        UpdateStage = UpdateDialogStage.Downloading;
        string? downloadDir = null;
        try
        {
            downloadDir = Directory.CreateTempSubdirectory("PostDesk-update-").FullName;
            var targetFile = Path.Combine(downloadDir, asset.Name);
            var progress = new Progress<(long Received, long Total)>(p =>
            {
                if (UpdateStage != UpdateDialogStage.Downloading || cts.IsCancellationRequested) return;
                DownloadProgress = p.Total > 0 ? 100.0 * p.Received / p.Total : 0;
                UpdateStatus = p.Total > 0 ? $"{FormatBytes(p.Received)} / {FormatBytes(p.Total)}" : FormatBytes(p.Received);
            });
            await _updateService.DownloadUpdateAsync(asset, targetFile, progress, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            UpdateStage = UpdateDialogStage.Extracting;
            DownloadProgress = 0;
            UpdateStatus = string.Empty;
            _stagedUpdate = await UpdateApplier.PrepareAsync(targetFile, new Progress<double>(p =>
            {
                if (UpdateStage == UpdateDialogStage.Extracting) DownloadProgress = p * 100;
            }), cts.Token);
            DownloadProgress = 100;
            UpdateStage = UpdateDialogStage.Ready;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (_updateWindow is not null) UpdateStage = UpdateDialogStage.ReleaseDiscovered;
        }
        catch (Exception ex)
        {
            UpdateStatus = L($"下载或解压更新失败：{ex.Message}", $"Could not download or extract the update: {ex.Message}");
            UpdateStage = UpdateDialogStage.Failed;
        }
        finally
        {
            if (downloadDir is not null)
            {
                try { Directory.Delete(downloadDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            if (ReferenceEquals(_updateCancellation, cts)) _updateCancellation = null;
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand]
    private void SkipUpdateVersion()
    {
        _skippedVersion = _availableRelease?.TagName;
        if (_skippedVersion is not null) _store?.SetSetting("preferences.SkippedUpdateVersion", _skippedVersion);
        _availableRelease = null;
        AvailableVersion = string.Empty;
        _updateWindow?.Close();
    }

    [RelayCommand]
    private void DismissUpdate() => _updateWindow?.Close();

    [RelayCommand]
    private void InstallAndRestart()
    {
        if (_stagedUpdate is null || !UpdateApplier.TryInstallAndRelaunch(_stagedUpdate))
        {
            UpdateStatus = L("无法安装更新，请到发布页面手动安装。", "Could not install the update. Please install from the release page.");
            UpdateStage = UpdateDialogStage.Failed;
            return;
        }
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    private static string FormatBytes(long bytes) => bytes < 1024 * 1024
        ? $"{bytes / 1024.0:F0} KB" : $"{bytes / 1024.0 / 1024.0:F1} MB";

    [RelayCommand]
    private void OpenReleasePage()
    {
        var url = _availableRelease?.HtmlUrl;
        if (string.IsNullOrWhiteSpace(url))
            url = "https://github.com/pengpercy/PostDesk/releases/latest";
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }
}
