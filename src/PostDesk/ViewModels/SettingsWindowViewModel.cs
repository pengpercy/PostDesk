using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.Models;

namespace PostDesk.ViewModels;

public sealed partial class SettingsWindowViewModel : ObservableObject
{
    private readonly MainWindowViewModel _workspace;
    [ObservableProperty] private bool _reopenWorkspace = true;
    [ObservableProperty] private bool _restoreTabs = true;
    [ObservableProperty] private bool _verifySsl = true;
    [ObservableProperty] private bool _showLineNumbers = true;
    [ObservableProperty] private bool _showCertificates;
    [ObservableProperty] private string _editorFont = "SF Mono";
    [ObservableProperty] private double _editorFontSize = 12;
    [ObservableProperty] private int _timeoutSeconds = 30;
    [ObservableProperty] private int _retentionDays = 30;
    [ObservableProperty] private string _proxyUrl = string.Empty;
    [ObservableProperty] private string _accentPreference = "Match System";

    internal SettingsWindowViewModel(MainWindowViewModel workspace)
    {
        _workspace = workspace;
        var language = workspace.Language;
        Sections = ChoiceGroup.From(language, "General", "Appearance", "Network", "Data", "About PostDesk");
        Languages = new(language, ("English", "English"), ("Chinese", "简体中文"));
        Themes = new(language, ("System", "Match System"), ("Light", "Light"), ("Dark", "Dark"));
        Density = ChoiceGroup.From(language, "Compact", "Standard");
        Layout = ChoiceGroup.From(language, "Stacked", "Side by side");
        DefaultProtocol = new(language, ("Http", "HTTP"), ("Grpc", "gRPC"), ("WebSocket", "WebSocket"), ("Mqtt", "MQTT"));
        ProxyModes = new(language, ("Off", "Off"), ("System", "Use System Proxy"), ("Custom", "Custom Proxy"));
        Sections.Changed += NotifySection;
        Languages.Changed += () => language.Apply(Languages.Value == "Chinese");
        Themes.Changed += () =>
        {
            if (Avalonia.Application.Current is { } app)
                app.RequestedThemeVariant = Themes.Value switch
                {
                    "Light" => ThemeVariant.Light,
                    "Dark" => ThemeVariant.Dark,
                    _ => ThemeVariant.Default
                };
        };
        Density.Changed += () => OnPropertyChanged(nameof(TableRowHeight));
        Layout.Changed += () => workspace.IsSideBySide = Layout.Value == "Side by side";
        ProxyModes.Changed += () =>
        {
            OnPropertyChanged(nameof(ShowCustomProxy));
            workspace.NotifyProxy();
        };
    }

    public ChoiceGroup Sections { get; }
    public ChoiceGroup Languages { get; }
    public ChoiceGroup Themes { get; }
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
    public string BuildText => $"{BuildInfo.AppName} · {BuildInfo.BuildDate}";
    public string OpenFolderLabel => OperatingSystem.IsMacOS() ? _workspace.Language.Text("ShowInFinder", "Show in Finder") : _workspace.Language.Text("OpenFolder", "Open folder");
    public string WorkspaceLocation => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public Avalonia.Media.FontFamily CodeFont => new($"{EditorFont}, SF Mono, Menlo, Consolas, DejaVu Sans Mono, monospace");
    partial void OnEditorFontChanged(string value) => OnPropertyChanged(nameof(CodeFont));
    public string[] EditorFonts { get; } = ["SF Mono", "Menlo", "Consolas", "DejaVu Sans Mono"];
    public double[] EditorSizes { get; } = [11, 12, 13, 14, 15, 16];
    public int[] Timeouts { get; } = [10, 30, 60, 120];
    public int[] RetentionOptions { get; } = [7, 30, 90, 365];
    public string[] AccentOptions { get; } = ["Match System", "Blue"];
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
        foreach (var group in new[] { Sections, Languages, Themes, Density, Layout, DefaultProtocol, ProxyModes }) group.Translate();
        OnPropertyChanged(nameof(OpenFolderLabel));
    }

    [RelayCommand] private void Close() => CloseRequested?.Invoke();
    [RelayCommand] private void OpenImport() => _workspace.OpenImportCommand.Execute(null);
    [RelayCommand] private Task ExportAsync() => _workspace.ExportCollectionsAsync();
    [RelayCommand] private void ShowWorkspace() => _workspace.OpenFolder(WorkspaceLocation);
    [RelayCommand] private void ToggleCertificates() => ShowCertificates = !ShowCertificates;
}
