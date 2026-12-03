using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.Models;
using PostDesk.Core.Storage;
using PostDesk.Services;

namespace PostDesk.ViewModels;

public sealed partial class SettingsWindowViewModel : ObservableObject
{
    private readonly MainWindowViewModel _workspace;
    private readonly PostDeskStore? _store;
    private readonly UpdateService _updateService = new();
    private ReleaseInfo? _availableRelease;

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
    [ObservableProperty] private string _editorFont = "SF Mono";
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
    public Avalonia.Media.FontFamily CodeFont => new($"{EditorFont}, SF Mono, Menlo, Consolas, DejaVu Sans Mono, monospace");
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

    [RelayCommand]
    public async Task CheckForUpdatesAsync() => await CheckForUpdatesCoreAsync(silent: false);

    public async Task CheckForUpdatesSilentlyAsync()
    {
        if (!AutoCheckUpdates) return;
        await CheckForUpdatesCoreAsync(silent: true);
    }

    private async Task CheckForUpdatesCoreAsync(bool silent)
    {
        if (IsCheckingUpdate || IsDownloadingUpdate) return;
        IsCheckingUpdate = true;
        var isZh = _workspace.Language.IsChinese;
        if (!silent)
            UpdateStatus = isZh ? "正在检查更新..." : "Checking for updates...";

        try
        {
            var release = await _updateService.CheckForUpdatesAsync(CurrentVersion);
            if (release is not null)
            {
                _availableRelease = release;
                AvailableVersion = release.TagName;
                UpdateStatus = isZh
                    ? $"发现新版本 {release.TagName}，可一键下载并自动替换更新。"
                    : $"New version {release.TagName} is available.";
            }
            else if (!silent)
            {
                _availableRelease = null;
                AvailableVersion = string.Empty;
                UpdateStatus = isZh
                    ? $"当前已是最新版本（v{CurrentVersion}）。"
                    : $"You are up to date (v{CurrentVersion}).";
            }
        }
        catch (Exception ex)
        {
            if (!silent)
                UpdateStatus = isZh ? $"检查更新失败：{ex.Message}" : $"Update check failed: {ex.Message}";
        }
        finally
        {
            IsCheckingUpdate = false;
            OnPropertyChanged(nameof(HasUpdateAvailable));
        }
    }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (_availableRelease is null || IsDownloadingUpdate) return;
        var isZh = _workspace.Language.IsChinese;
        var asset = UpdateAssetSelector.SelectPreferredAsset(_availableRelease);
        if (asset is null)
        {
            OpenReleasePage();
            return;
        }

        IsDownloadingUpdate = true;
        DownloadProgress = 0;
        UpdateStatus = isZh ? $"正在下载 {asset.Name}..." : $"Downloading {asset.Name}...";

        try
        {
            var downloadDir = Path.Combine(Path.GetTempPath(), "PostDesk", "downloads");
            Directory.CreateDirectory(downloadDir);
            var targetFile = Path.Combine(downloadDir, asset.Name);
            var progress = new Progress<double>(p =>
            {
                DownloadProgress = p * 100;
                UpdateStatus = isZh
                    ? $"正在下载 {asset.Name} ({p * 100:0}%)..."
                    : $"Downloading {asset.Name} ({p * 100:0}%)...";
            });

            await _updateService.DownloadUpdateAsync(asset.BrowserDownloadUrl, targetFile, progress);
            UpdateStatus = isZh ? "下载完成，正在应用更新并重启..." : "Applying update and restarting...";

            if (await UpdateApplier.TryApplyUpdateAsync(targetFile))
            {
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                    desktop.Shutdown();
            }
            else
            {
                UpdateStatus = isZh
                    ? "当前运行环境不支持原地热替换，已为你打开发布页面手动安装。"
                    : "In-place update is unavailable in dev mode; opening release page.";
                OpenReleasePage();
            }
        }
        catch (Exception ex)
        {
            UpdateStatus = isZh ? $"下载更新失败：{ex.Message}" : $"Download failed: {ex.Message}";
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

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
