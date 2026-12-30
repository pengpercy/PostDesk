using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.CodeGen;
using PostDesk.Core.Exporters;
using PostDesk.Core.Importers;
using PostDesk.Core.Models;
using PostDesk.Core.Storage;
using PostDesk.Core.Tools;
using PostDesk.Core.Variables;
using PostDesk.Helpers;
using PostDesk.Protocols;
using PostDesk.Protocols.Runner;

namespace PostDesk.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly List<RequestTabViewModel> _requests = [];
    private readonly List<ApiCollection> _importedCollections = [];
    private readonly List<KeyValueItem> _globals = [];
    private readonly List<ConsoleRow> _logs = [];
    private readonly Func<RequestDefinition, Task<HttpResponseSnapshot>>? _sendRequest;
    private readonly RequestExecutionPipeline _pipeline = new();
    private readonly PostDeskStore? _store;
    private readonly VariableEnvironment _noEnvironment = new() { Id = "postdesk:no-environment", Name = "No Environment" };
    private bool _updateBannerDismissed;

    [ObservableProperty] private WorkspaceItem _activeWorkspace = null!;
    [ObservableProperty] private RequestTabViewModel? _activeTab;
    [ObservableProperty] private VariableEnvironment? _selectedEnvironment;
    [ObservableProperty] private bool _isSidebarOpen = true;
    [ObservableProperty] private bool _isSideBySide;
    [ObservableProperty] private bool _isConsoleOpen;
    [ObservableProperty] private bool _isSearchOpen;
    [ObservableProperty] private bool _isEnvironmentOpen;
    [ObservableProperty] private bool _isUpdateBannerVisible;
    [ObservableProperty] private VariableEnvironment? _editingEnvironment;
    [ObservableProperty] private RequestTabViewModel? _pendingCloseTab;
    private RequestTabViewModel? _closeAfterSaveTab;
    private bool _loadingEnvironmentEditor;
    private bool _isRestoringSession;
    private const string SnippetTargetSetting = "preferences.snippet_target";
    private readonly Dictionary<string, CodeGenOptions> _snippetOptionsByTarget = new(StringComparer.Ordinal);
    private bool _loadingSnippetOptions;
    [ObservableProperty] private bool _copiedSnippet;
    [ObservableProperty] private bool _isSnippetSettingsOpen;
    [ObservableProperty] private bool _snippetMultiline = true;
    [ObservableProperty] private bool _snippetRedirects = true;
    [ObservableProperty] private bool _snippetLongFlags = true;
    [ObservableProperty] private bool _snippetFollowOriginalMethod;
    [ObservableProperty] private bool _snippetSilentMode;
    [ObservableProperty] private bool _snippetIncludeBoilerplate = true;
    [ObservableProperty] private bool _snippetUseEs6 = true;
    [ObservableProperty] private bool _snippetTrimBody;
    [ObservableProperty] private bool _snippetPlaceholders;
    [ObservableProperty] private string _snippetLineContinuation = "\\";
    [ObservableProperty] private string _snippetQuoteType = "single";
    [ObservableProperty] private string _snippetIndentType = "Space";
    [ObservableProperty] private decimal? _snippetTimeoutSeconds = 0;
    [ObservableProperty] private string _sidebarFilter = string.Empty;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _utility = string.Empty;
    [ObservableProperty] private int _snippetIndent = 2;
    [ObservableProperty] private double _tabWidth = 172;
    [ObservableProperty] private CodeGenTarget _snippetTarget = CodeGeneratorRegistry.Targets[0];
    [ObservableProperty] private string _snippet = string.Empty;

    public MainWindowViewModel(UiLocalization? language = null, Func<RequestDefinition, Task<HttpResponseSnapshot>>? sendRequest = null)
        : this(language, sendRequest, OpenStore())
    {
    }

    internal MainWindowViewModel(UiLocalization? language, Func<RequestDefinition, Task<HttpResponseSnapshot>>? sendRequest, PostDeskStore? store)
    {
        _sendRequest = sendRequest;
        _store = store;
        Language = language ?? new UiLocalization();
        Preferences = new SettingsWindowViewModel(this, _store);
        _isSideBySide = Preferences.Layout.Value == "Side by side";
        if (double.TryParse(_store?.GetSetting("utility_drawer_width"), CultureInfo.InvariantCulture, out var drawerWidth)
            && double.IsFinite(drawerWidth) && drawerWidth > 0)
            UtilityDrawerWidth = drawerWidth;
        var savedSnippetTarget = _store?.GetSetting(SnippetTargetSetting);
        _snippetTarget = SnippetTargets.FirstOrDefault(target => target.Id == savedSnippetTarget) ?? _snippetTarget;
        LoadSnippetOptionsForTarget(SnippetTarget.Id);
        foreach (var workspace in _store?.LoadWorkspaces() ?? [])
            Workspaces.Add(new WorkspaceItem(this, workspace.Id, workspace.Name, workspace.Description));
        if (Workspaces.Count == 0)
        {
            Workspaces.Add(new WorkspaceItem(this, "logistics", Language.Text("LogisticsWorkspace", "Logistics Workspace")));
            Workspaces.Add(new WorkspaceItem(this, "personal", Language.Text("PersonalWorkspace", "Personal Workspace")));
            foreach (var workspace in Workspaces)
                _store?.SaveWorkspace(workspace.Id, workspace.Name, workspace.Description);
        }
        var activeWorkspaceId = Preferences.ReopenWorkspace ? _store?.GetSetting("active_workspace") : null;
        _activeWorkspace = Workspaces.FirstOrDefault(ws => ws.Id == activeWorkspaceId) ?? Workspaces[0];
        _activeWorkspace.IsActive = true;
        Activity = ChoiceGroup.From(Language, "Collections", "Environments", "History", "Protocols", "Toolbox");
        Activity.Changed += () =>
        {
            RefreshCollection();
            OnPropertyChanged(nameof(ActivityTitle));
            OnPropertyChanged(nameof(ShowCollections));
            OnPropertyChanged(nameof(ShowEnvironments));
            OnPropertyChanged(nameof(ShowHistory));
            OnPropertyChanged(nameof(ShowProtocols));
            OnPropertyChanged(nameof(ShowToolbox));
            OnPropertyChanged(nameof(SidebarWatermark));
        };
        Toolbox = new ToolboxViewModel(Language, CopyTextAsync);
        ConsoleLevels = new(Language, ("All", "All Levels"), ("SCRIPT", "Script"), ("HTTP", "HTTP"), ("TEST", "Test"), ("ERROR", "Error"));
        ConsoleLevels.Changed += RefreshConsole;
        EnvironmentEditor = new KeyValueEditorViewModel(Language, "Variables", "Variables", "AddVariable", "Add variable", []);
        EnvironmentEditor.Changed += OnEnvironmentEditorChanged;
        Environments.Add(_noEnvironment);
        LoadPersistedWorkspace();

        // 只给尚未初始化且没有用户数据的数据库添加示例。
        var isInitialized = _store?.GetSetting("workspace_initialized") == "1";
        if (!isInitialized && _importedCollections.Count == 0 && Environments.Count == 1)
        {
            var sandbox = new VariableEnvironment
            {
                Name = "CMA Sandbox",
                Values =
                [
                    DemoRequests.Item("baseUrl", "https://api.example.test"),
                    DemoRequests.Item("correlationId", "pd-sandbox-8142"),
                    new KeyValueItem { Key = "accessToken", Value = "sandbox-demo", Type = "secret" }
                ]
            };
            var prod = new VariableEnvironment
            {
                Name = "CMA Production",
                Values = [DemoRequests.Item("baseUrl", "https://api.example.test")]
            };
            Environments.Insert(0, sandbox);
            Environments.Insert(1, prod);
            _store?.SaveEnvironment(sandbox);
            _store?.SaveEnvironment(prod);
            AddDemoContent(persist: true);
        }
        else
        {
            var restored = Preferences.RestoreTabs && TryRestoreSession();
            if (!restored && ActiveTab is null && _requests.FirstOrDefault() is { } firstTab)
                Activate(firstTab);
            else
                RefreshCollection();
        }
        if (!isInitialized)
            _store?.SetSetting("workspace_initialized", "1");
        SelectedEnvironment ??= Environments.FirstOrDefault();
        RefreshEnvironments();
        AddLog("SCRIPT", "Before request  ·  Using cached OAuth token", "14:28:31.008");
        AddLog("HTTP", "POST /instantquote/v1/quotes  →  200 OK  ·  184 ms", "14:28:31.192");
        AddLog("TEST", "2 passed  ·  Status is 200  ·  Quote reference is present", "14:28:31.195");
        Language.Changed += Translate;
    }

    private static PostDeskStore? OpenStore()
    {
        try
        {
            return new PostDeskStore(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PostDesk", "postdesk.db"));
        }
        catch
        {
            return null;
        }
    }

    public UiLocalization Language { get; }
    internal double? UtilityDrawerWidth { get; private set; }

    internal void SaveUtilityDrawerWidth(double? width)
    {
        UtilityDrawerWidth = width;
        _store?.SetSetting("utility_drawer_width", width?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
    }

    public SettingsWindowViewModel Preferences { get; }
    public ObservableCollection<WorkspaceItem> Workspaces { get; } = [];
    public ObservableCollection<RequestTabViewModel> Tabs { get; } = [];
    public ObservableCollection<RequestTabViewModel> SearchResults { get; } = [];
    public ObservableCollection<HistoryRow> History { get; } = [];
    public ObservableCollection<NavigationRow> VisibleNavigation { get; } = [];
    public ObservableCollection<VariableEnvironment> Environments { get; } = [];
    public ObservableCollection<EnvironmentRow> VisibleEnvironmentRows { get; } = [];
    public ObservableCollection<ConsoleRow> ConsoleRows { get; } = [];
    public ChoiceGroup Activity { get; }
    public ChoiceGroup ConsoleLevels { get; }
    public KeyValueEditorViewModel EnvironmentEditor { get; }
    public IReadOnlyList<CodeGenTarget> SnippetTargets => CodeGeneratorRegistry.Targets;
    public int[] IndentOptions { get; } = [2, 4, 8];
    public string[] IndentTypeOptions { get; } = ["Space", "Tab"];
    public string[] LineContinuationOptions { get; } = ["\\", "^", "`"];
    public string[] QuoteTypeOptions { get; } = ["single", "double"];

    private CodeGenOptionFlags ActiveSnippetFlags => CodeGeneratorRegistry.GetSupportedOptions(SnippetTarget.Id);
    public bool SnippetShowMultiline => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.Multiline);
    public bool SnippetShowLongFlags => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.LongFormFlags);
    public bool SnippetShowLineContinuation => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.LineContinuation);
    public bool SnippetShowQuoteType => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.QuoteType);
    public bool SnippetShowFollowRedirects => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.FollowRedirects);
    public bool SnippetShowFollowOriginalMethod => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.FollowOriginalHttpMethod);
    public bool SnippetShowSilentMode => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.SilentMode);
    public bool SnippetShowIncludeBoilerplate => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.IncludeBoilerplate);
    public bool SnippetShowUseEs6 => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.UseEs6);
    public bool SnippetShowIndent => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.Indentation);
    public bool SnippetShowTrimBody => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.TrimRequestBody);
    public bool SnippetShowTimeout => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.TimeoutSeconds);
    public bool SnippetShowKeepPlaceholders => ActiveSnippetFlags.HasFlag(CodeGenOptionFlags.KeepPlaceholders);
    public string SnippetSettingsTitle => Language.IsChinese
        ? $"{SnippetTarget.DisplayName} 设置"
        : $"Settings for {SnippetTarget.DisplayName}";
    public bool ButtonsOnLeft => DesktopWindowChrome.ButtonsOnLeft;
    public double LeftCaptionInset => DesktopWindowChrome.LeftCaptionInset;
    public string SearchShortcut => OperatingSystem.IsMacOS() ? "⌘K" : "Ctrl K";
    public string LocalLabel => OperatingSystem.IsMacOS() ? Language.Text("OnThisMac", "On this Mac") : Language.Text("LocalWorkspace", "Local workspace");
    public string WorkspaceLabel => ActiveWorkspace?.Name ?? Language.Text("LogisticsWorkspace", "Logistics Workspace");
    public string ActivityTitle => Activity.Selected.Label;
    public string SidebarWatermark => ShowCollections ? Language.Text("FilterCollections", "Filter collections") : Language.Text("FilterWorkspace", "Filter workspace");
    public bool ShowCollections => Activity.Value == "Collections";
    public bool ShowEnvironments => Activity.Value == "Environments";
    public bool ShowHistory => Activity.Value == "History";
    public bool ShowProtocols => Activity.Value == "Protocols";
    public bool ShowToolbox => Activity.Value == "Toolbox";
    public ToolboxViewModel Toolbox { get; }
    [ObservableProperty] private bool _toolboxEncodingExpanded = true;
    [ObservableProperty] private bool _toolboxCryptoExpanded = true;
    [ObservableProperty] private bool _toolboxFormatExpanded = true;
    [ObservableProperty] private bool _toolboxUtilitiesExpanded = true;
    public bool ShowSnippet => Utility == "Code";
    public bool ShowDocs => Utility == "Docs";
    public bool ShowInfo => Utility == "Info";
    public bool HasUtility => Utility.Length != 0;
    public bool HasActiveTab => ActiveTab is not null;
    public bool HasHttpTab => ActiveTab is { IsHttp: true };
    public bool HasProtocolTab => ActiveTab is { IsHttp: false };
    public bool IsEditingEnvironment => EditingEnvironment is not null;
    public bool ShowEmptyState => !IsEditingEnvironment && !HasActiveTab;
    public bool ShowHttpWorkspace => !IsEditingEnvironment && HasHttpTab;
    public bool ShowProtocolWorkspace => !IsEditingEnvironment && HasProtocolTab;
    public string EditingEnvironmentName => EditingEnvironment?.Name ?? string.Empty;
    private VariableEnvironment? ActiveEnvironment => IsNoEnvironment(SelectedEnvironment) ? null : SelectedEnvironment;
    internal bool IsNoEnvironment(VariableEnvironment? env) => ReferenceEquals(env, _noEnvironment);
    public bool CanEditSelectedEnvironment => ActiveEnvironment is not null;
    public bool HasPendingCloseTab => PendingCloseTab is not null;
    public string PendingCloseMessage => PendingCloseTab is null
        ? string.Empty
        : (Language.IsChinese
            ? $"「{PendingCloseTab.Name}」包含未保存的更改。如果选择不保存并关闭，这些更改将永久丢失。"
            : $"This tab \"{PendingCloseTab.Name}\" has unsaved changes which will be lost if you choose to close it.");
    public IEnumerable<HistoryRow> VisibleHistory => SidebarFilter.Length == 0
        ? History
        : History.Where(row => Matches(row.Url) || Matches(row.Name) || Matches(row.Method));
    public IEnumerable<VariableEnvironment> VisibleEnvironments => SidebarFilter.Length == 0 ? Environments : Environments.Where(item => Matches(item.Name));
    public bool ShowHttpProtocol => Matches("HTTP");
    public bool ShowGraphQLProtocol => Matches("GraphQL");
    public bool ShowGrpcProtocol => Matches("gRPC");
    public bool ShowWsProtocol => Matches("WebSocket");
    public bool ShowSocketIOProtocol => Matches("Socket.IO");
    public bool ShowSseProtocol => Matches("SSE");
    public bool ShowMqttProtocol => Matches("MQTT");
    public bool ShowSoapProtocol => Matches("SOAP");
    public bool ShowKafkaProtocol => Matches("Kafka");
    public bool ShowMcpProtocol => Matches("MCP");
    private bool Matches(string text) => text.Contains(SidebarFilter, StringComparison.OrdinalIgnoreCase);

    public string ProxyLabel => Preferences.ProxyModes.Value == "Off" ? Language.Text("ProxyOff", "Proxy Off") : Language.Text("ProxyOn", "Proxy On");
    public bool HasUpdateAvailable => Preferences.HasUpdateAvailable;
    public string UpdateBadgeText => Preferences.UpdatePillText;
    public string UpdateBannerTitle => Language.IsChinese
        ? $"发现新版本 {Preferences.AvailableVersion}"
        : $"Update available: {Preferences.AvailableVersion}";
    public string UpdateBannerSubtitle => Language.IsChinese
        ? $"当前版本 v{Preferences.CurrentVersion}，点击即可一键下载并重启更新。"
        : $"Current v{Preferences.CurrentVersion}. Download and restart to update.";
    public string ConsoleLabel => _logs.Count > 0 ? $"{Language.Text("Console", "Console")} ({_logs.Count})" : Language.Text("Console", "Console");
    public string CopyLabel => CopiedSnippet ? Language.Text("Copied", "Copied") : Language.Text("Copy", "Copy");
    public string SnippetSyntax => SnippetTarget.Language;
    public string? EnvironmentName => IsNoEnvironment(SelectedEnvironment) ? Language.Text("NoEnvironment", "No Environment") : SelectedEnvironment?.Name;
    public IReadOnlyList<KeyValueRow> EnvironmentValues => SelectedEnvironment?.Values
        .Select(item => new KeyValueRow(item.Type is "secret" ? DemoRequests.Item(item.Key, "••••••••") : item)).ToArray() ?? [];
    public event Action? SettingsRequested;
    public event Action<ImportViewModel>? ImportRequested;
    public event Action<SaveRequestViewModel>? SaveRequested;
    public event Action<WorkspaceManagerViewModel>? WorkspaceManagerRequested;
    public event Action<ToolboxViewModel>? ToolboxRequested;
    public Func<string, Task>? ClipboardWriter { get; set; }
    public Func<Task<string?>>? BinaryFilePicker { get; set; }
    public Func<string, Task>? ExportWriter { get; set; }
    public Func<string, byte[], Task<string?>>? ResponseDownloadSaver { get; set; }
    public Action<string>? FolderOpener { get; set; }

    private void AddDemoContent(bool persist = false)
    {
        var quote = new RequestTabViewModel(this, DemoRequests.Quote(), "CMA CGM APIs  /  Pricing  /  SpotOn", DemoRequests.Response(DemoRequests.QuoteJson));
        var retrieve = Sample("Retrieve quote", "{{baseUrl}}/instantquote/v1/quotes/:quoteReference", "Pricing  /  SpotOn", """{ "quoteReference": "SPOT-260914-08142", "status": "AVAILABLE" }""");
        var track = Sample("Track shipment", "{{baseUrl}}/visibility/v1/shipments/:shipmentId", "Visibility", """{ "shipmentId": "CMDU-008142", "event": "LOADED", "port": "CNSHA" }""");
        var search = Sample("Search services", "{{baseUrl}}/schedules/v1/services", "Schedules", """{ "services": [{ "code": "FAL1", "name": "French Asia Line" }] }""", true);
        var token = Sample("Get OAuth token", "{{baseUrl}}/oauth/token", "OAuth Token", """{ "token_type": "Bearer", "expires_in": 300 }""");
        var booking = Sample("List bookings", "{{baseUrl}}/booking/v1/bookings", "Booking", """{ "bookings": [] }""");
        var release = Sample("Shipment documents", "{{baseUrl}}/release/v1/shipments", "Shipment Release", """{ "documents": [] }""");
        var allocations = Sample("List allocations", "{{baseUrl}}/allocation/v1/allocations", "Allocation", """{ "allocations": [] }""");
        var ports = Sample("List port codes", "{{baseUrl}}/referential/v1/ports", "Referential", """{ "ports": ["CNSHA", "NLRTM"] }""");
        NavigationRow Entry(RequestTabViewModel tab, int depth = 2) => new(this, tab.Name, depth, tab);
        NavigationRow Folder(string name, bool open, params NavigationRow[] children) => new(this, name, 1, null, open, children);
        var demoRoot = new NavigationRow(this, "CMA CGM APIs", 0, null, true,
            Folder("OAuth Token", false, Entry(token)),
            Folder("Pricing", true, new NavigationRow(this, "SpotOn · Instant Quote", 2, null, true, Entry(quote, 3), Entry(retrieve, 3))),
            Folder("Booking", false, Entry(booking)), Folder("Shipment Release", false, Entry(release)),
            Folder("Visibility", true, Entry(track)), Folder("Allocation", false, Entry(allocations)),
            Folder("Schedules", true, Entry(search)), Folder("Referential", false, Entry(ports)));
        ActiveWorkspace.Collections.Add(demoRoot);
        if (persist)
            PersistRootCollection(demoRoot);
        quote.IsDirty = true;
        _requests.Insert(0, quote);
        Tabs.Add(search);
        Tabs.Add(quote);
        if (ButtonsOnLeft) Tabs.Add(track);
        Activate(quote);
    }

    private RequestTabViewModel Sample(string name, string url, string breadcrumb, string json, bool failed = false)
    {
        var tab = new RequestTabViewModel(this, new RequestDefinition { Name = name, Url = url },
            $"CMA CGM APIs  /  {breadcrumb}", DemoRequests.Response(json, failed));
        _requests.Add(tab);
        return tab;
    }

    public void Activate(RequestTabViewModel tab)
    {
        if (EditingEnvironment is not null) EditingEnvironment = null;
        if (ActiveTab is { } old) old.IsActive = false;
        if (!Tabs.Contains(tab)) Tabs.Add(tab);
        tab.IsActive = true;
        ActiveTab = tab;
        IsSearchOpen = false;
        RefreshCollection();
        SaveSession();
    }

    internal void OpenCollectionRequest(RequestTabViewModel tab)
    {
        if (!Tabs.Contains(tab))
            tab.SelectDefaultRequestPane();
        Activate(tab);
    }

    public void Close(RequestTabViewModel tab, bool force = false)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0) return;

        // 对齐 Postman：用户主动关闭未保存的 Tab 时弹窗确认；退出整个应用则静默自动保存会话
        if (!force && tab.IsDirty)
        {
            PendingCloseTab = tab;
            return;
        }

        Tabs.RemoveAt(index);
        tab.IsActive = false;
        // 临时未保存 Tab 确认关闭后从内存列表清理，不再残留于会话或搜索结果
        if (FindNavigationRow(tab) is null)
            _requests.Remove(tab);

        if (ReferenceEquals(ActiveTab, tab))
        {
            if (Tabs.Count > 0) Activate(Tabs[Math.Min(index, Tabs.Count - 1)]);
            else { ActiveTab = null; RefreshCollection(); }
        }
        SaveSession();
    }

    internal void DuplicateTab(RequestTabViewModel source)
    {
        var snap = source.Snapshot();
        var json = System.Text.Json.JsonSerializer.Serialize(snap, PostDeskJsonContext.Default.RequestDefinition);
        var clone = System.Text.Json.JsonSerializer.Deserialize(json, PostDeskJsonContext.Default.RequestDefinition) ?? new RequestDefinition();
        clone.Id = Guid.NewGuid().ToString("N");
        var suffix = Language.IsChinese ? "副本" : "Copy";
        clone.Name = string.IsNullOrWhiteSpace(clone.Name) ? $"Untitled Request {suffix}" : $"{clone.Name} {suffix}";

        var duplicated = new RequestTabViewModel(this, clone, WorkspaceLabel);
        duplicated.IsDirty = true;
        _requests.Add(duplicated);
        var insertAt = Tabs.IndexOf(source);
        if (insertAt >= 0 && insertAt + 1 <= Tabs.Count)
            Tabs.Insert(insertAt + 1, duplicated);
        Activate(duplicated);
    }

    internal void CloseOtherTabs(RequestTabViewModel keep)
    {
        var others = Tabs.Where(t => !ReferenceEquals(t, keep)).ToList();
        foreach (var tab in others)
        {
            if (tab.IsDirty)
            {
                Activate(tab);
                PendingCloseTab = tab;
                return;
            }
            Close(tab, force: true);
        }
        Activate(keep);
    }

    internal void CloseAllTabs(bool force)
    {
        var all = Tabs.ToList();
        foreach (var tab in all)
        {
            if (!force && tab.IsDirty)
            {
                Activate(tab);
                PendingCloseTab = tab;
                return;
            }
            Close(tab, force: true);
        }
    }

    public void MoveTab(int fromIndex, int toIndex)
    {
        if (fromIndex == toIndex || fromIndex < 0 || toIndex < 0 || fromIndex >= Tabs.Count || toIndex >= Tabs.Count)
            return;
        Tabs.Move(fromIndex, toIndex);
        SaveSession();
    }

    public void SaveSession()
    {
        if (_store is null || _isRestoringSession) return;
        try
        {
            var session = new WorkspaceSession
            {
                ActiveTabIndex = ActiveTab is null ? -1 : Tabs.IndexOf(ActiveTab),
                SelectedEnvironmentId = SelectedEnvironment?.Id,
                OpenTabs = Tabs.Select(t => new PersistedTabEntry
                {
                    Request = t.Snapshot(),
                    OwnerCollectionId = FindNavigationRow(t) is { } row ? GetRootRow(row).OwnerCollection?.Id : t.OwnerCollection?.Id,
                    Breadcrumb = t.Breadcrumb,
                    IsDirty = t.IsDirty
                }).ToList()
            };
            _store.SaveSession(session);
        }
        catch
        {
        }
    }

    private bool TryRestoreSession()
    {
        if (_store is null) return false;
        WorkspaceSession? session;
        try
        {
            session = _store.LoadSession();
        }
        catch
        {
            return false;
        }
        if (session is null) return false;

        _isRestoringSession = true;
        try
        {
            if (!string.IsNullOrEmpty(session.SelectedEnvironmentId))
            {
                SelectedEnvironment = Environments.FirstOrDefault(e => e.Id == session.SelectedEnvironmentId)
                    ?? Environments.FirstOrDefault();
            }

            RequestTabViewModel? restoredActiveTab = null;
            for (var index = 0; index < session.OpenTabs.Count; index++)
            {
                var entry = session.OpenTabs[index];
                var ownerCollection = entry.OwnerCollectionId is { } collectionId
                    ? _importedCollections.FirstOrDefault(c => c.Id == collectionId)
                    : null;
                if (entry.OwnerCollectionId is not null && ownerCollection is null)
                    continue;

                var existing = _requests.FirstOrDefault(r => r.Id == entry.Request.Id
                    && (ownerCollection is null || ReferenceEquals(r.OwnerCollection, ownerCollection)));
                RequestTabViewModel restoredTab;
                if (existing is not null && !entry.IsDirty)
                {
                    restoredTab = existing;
                }
                else
                {
                    restoredTab = new RequestTabViewModel(this, entry.Request, entry.Breadcrumb,
                        ownerCollection: ownerCollection ?? existing?.OwnerCollection, folderChain: existing?.FolderChain)
                    {
                        IsDirty = entry.IsDirty
                    };
                    if (existing is not null)
                    {
                        // 用退出前未保存的草稿替换原集合节点的 Tab 引用，确保侧边栏点击与 Tab 同步
                        var idx = _requests.IndexOf(existing);
                        if (idx >= 0) _requests[idx] = restoredTab;
                        if (FindNavigationRow(existing) is { } navRow)
                            navRow.Request = restoredTab;
                    }
                    else
                    {
                        _requests.Add(restoredTab);
                    }
                }

                if (!Tabs.Contains(restoredTab))
                    Tabs.Add(restoredTab);
                if (index == session.ActiveTabIndex)
                    restoredActiveTab = restoredTab;
            }

            if (Tabs.Count > 0)
                Activate(restoredActiveTab ?? Tabs[0]);
            return true;
        }
        finally
        {
            _isRestoringSession = false;
        }
    }

    public void UpdateTabWidth(double availableWidth)
    {
        // 参考 Postman (.requester-tab): 理想宽度 172px，随选项卡增多弹性收缩至最小 76px，超出后再横向滚动
        const double maxTabWidth = 172;
        const double minTabWidth = 76;
        const double tabSpacing = 3;
        if (Tabs.Count <= 0 || availableWidth <= 0)
        {
            TabWidth = maxTabWidth;
            return;
        }
        var ideal = (availableWidth - (Tabs.Count - 1) * tabSpacing) / Tabs.Count;
        TabWidth = Math.Clamp(Math.Floor(ideal), minTabWidth, maxTabWidth);
    }

    internal void RefreshCollection()
    {
        var roots = ActiveWorkspace.Collections;
        var hasFilter = SidebarFilter.Length > 0;

        bool UpdateVisibility(NavigationRow row, bool parentMatches)
        {
            row.IsActive = row.Request is not null && ReferenceEquals(row.Request, ActiveTab);
            var selfMatches = !hasFilter || parentMatches || row.Title.Contains(SidebarFilter, StringComparison.OrdinalIgnoreCase);
            var anyChildMatches = false;
            foreach (var child in row.Children)
            {
                if (UpdateVisibility(child, selfMatches))
                    anyChildMatches = true;
            }
            row.ForceExpanded = hasFilter && anyChildMatches;
            row.IsRowVisible = selfMatches || anyChildMatches;
            return row.IsRowVisible;
        }

        foreach (var root in roots)
            UpdateVisibility(root, false);

        // 仅在根节点列表本身发生变化时更新 VisibleNavigation，避免重建树控件打断折叠/展开动画
        var same = VisibleNavigation.Count == roots.Count
                   && !roots.Where((r, idx) => !ReferenceEquals(VisibleNavigation[idx], r)).Any();
        if (!same)
        {
            VisibleNavigation.Clear();
            foreach (var root in roots) VisibleNavigation.Add(root);
        }
    }

    internal void RequestEdited(RequestTabViewModel request)
    {
        if (ReferenceEquals(request, ActiveTab)) UpdateSnippet();
    }

    internal IReadOnlyList<string> SuggestHeaderKeys(string query)
    {
        var history = _requests
            .SelectMany(r => r.Headers.Rows)
            .Select(row => row.Key)
            .Where(k => !string.IsNullOrWhiteSpace(k));
        return HttpHeaderCatalog.SuggestKeys(query, history);
    }

    internal IReadOnlyList<string> SuggestHeaderValues(string headerKey, string query)
    {
        var history = _requests
            .SelectMany(r => r.Headers.Rows)
            .Where(row => string.Equals(row.Key.Trim(), headerKey.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(row => row.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v));
        return HttpHeaderCatalog.SuggestValues(headerKey, query, history);
    }

    internal async Task SendAndDownloadAsync(RequestTabViewModel request)
    {
        if (await SendAsync(request))
            await SaveResponseAsync(request);
    }

    internal async Task SaveResponseAsync(RequestTabViewModel request)
    {
        var response = request.Response;
        if (response is null || !string.IsNullOrEmpty(response.ErrorMessage) || ResponseDownloadSaver is null)
            return;

        var bytes = response.RawBytes.Length > 0
            ? response.RawBytes
            : System.Text.Encoding.UTF8.GetBytes(response.BodyText);
        var suggestedName = ResolveDownloadFileName(request.Url, response);
        var savedPath = await ResponseDownloadSaver(suggestedName, bytes);
        if (!string.IsNullOrWhiteSpace(savedPath))
            AddLog("HTTP", $"Saved response ({bytes.Length} bytes) → {savedPath}");
    }

    internal static string ResolveDownloadFileName(string url, HttpResponseSnapshot response)
    {
        // 优先从 Content-Disposition 提取文件名（支持 filename*=UTF-8''... 与 filename="..."）
        var disposition = response.Headers
            .FirstOrDefault(h => string.Equals(h.Key, "Content-Disposition", StringComparison.OrdinalIgnoreCase))?.Value;
        if (!string.IsNullOrWhiteSpace(disposition))
        {
            var utf8Match = System.Text.RegularExpressions.Regex.Match(disposition, @"filename\*\s*=\s*UTF-8''([^;\r\n]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (utf8Match.Success)
                return Path.GetFileName(Uri.UnescapeDataString(utf8Match.Groups[1].Value.Trim().Trim('"')));

            var plainMatch = System.Text.RegularExpressions.Regex.Match(disposition, @"filename\s*=\s*""?([^"";\r\n]+)""?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (plainMatch.Success)
                return Path.GetFileName(plainMatch.Groups[1].Value.Trim());
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var lastSegment = Path.GetFileName(uri.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(lastSegment) && Path.HasExtension(lastSegment))
                return lastSegment;
        }

        var mediaType = response.ContentType.Split(';', 2)[0].Trim().ToLowerInvariant();
        var ext = mediaType switch
        {
            "application/json" or "text/json" => ".json",
            "text/html" => ".html",
            "application/xml" or "text/xml" => ".xml",
            "application/pdf" => ".pdf",
            "application/zip" => ".zip",
            "application/gzip" => ".gz",
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/gif" => ".gif",
            "image/webp" => ".webp",
            "image/svg+xml" => ".svg",
            "text/csv" => ".csv",
            "text/plain" => ".txt",
            _ => ".bin"
        };
        return $"response{ext}";
    }

    internal async Task<bool> SendAsync(RequestTabViewModel request)
    {
        if (request.IsSending || string.IsNullOrWhiteSpace(request.Url)) return false;
        var token = request.BeginSend();
        var environment = ActiveEnvironment;
        try
        {
            var definition = request.Snapshot();
            var response = _sendRequest is not null
                ? await _sendRequest(definition)
                : await _pipeline.ExecuteHttpAsync(
                    definition,
                    request.OwnerCollection,
                    request.FolderChain,
                    environment,
                    _globals,
                    cancellationToken: token);

            if (token.IsCancellationRequested)
            {
                AddLog("HTTP", $"{definition.Method} {definition.Url}  →  Cancelled");
                return false;
            }

            request.Response = response;
            OnPropertyChanged(nameof(EnvironmentValues));
            RecordHistory(definition, response.StatusCode);
            AddLog("HTTP", $"{definition.Method} {definition.Url}  →  {request.ResponseStatus}");
            foreach (var log in response.ConsoleLogs)
                AddLog(log.Level.ToUpperInvariant(), log.Message, log.Timestamp.ToString("HH:mm:ss.fff"));
            if (response.TestResults.Count > 0)
                AddLog("TEST", $"{response.TestResults.Count(result => result.Passed)}/{response.TestResults.Count} passed");

            if (request.OwnerCollection is not null && FindNavigationRow(request) is not null)
                _store?.SaveCollection(request.OwnerCollection);
            if (environment is not null && Environments.Contains(environment))
                _store?.SaveEnvironment(environment);
            _store?.SaveGlobals(_globals);
            return true;
        }
        catch (OperationCanceledException)
        {
            AddLog("HTTP", $"{request.Method} {request.Url}  →  Cancelled");
            return false;
        }
        finally { request.EndSend(); }
    }

    internal void NotifyProxy() => OnPropertyChanged(nameof(ProxyLabel));
    internal void NotifyUpdateAvailable(bool triggerBanner = false)
    {
        OnPropertyChanged(nameof(HasUpdateAvailable));
        OnPropertyChanged(nameof(UpdateBadgeText));
        OnPropertyChanged(nameof(UpdateBannerTitle));
        OnPropertyChanged(nameof(UpdateBannerSubtitle));
        if (!HasUpdateAvailable) IsUpdateBannerVisible = false;
        if (triggerBanner && HasUpdateAvailable && !_updateBannerDismissed)
            IsUpdateBannerVisible = true;
    }

    internal void NotifyUpdateProgress()
    {
        OnPropertyChanged(nameof(UpdateBadgeText));
    }

    [RelayCommand]
    private void DismissUpdateBanner()
    {
        _updateBannerDismissed = true;
        IsUpdateBannerVisible = false;
    }
    internal Task CopyTextAsync(string text) => ClipboardWriter?.Invoke(text) ?? Task.CompletedTask;
    internal Task<string?> PickBinaryFileAsync() => BinaryFilePicker?.Invoke() ?? Task.FromResult<string?>(null);
    internal void OpenFolder(string path) => FolderOpener?.Invoke(path);

    internal Task ExportCollectionsAsync()
    {
        var collection = _importedCollections.LastOrDefault() ?? new ApiCollection
        {
            Name = "CMA CGM APIs", Requests = _requests.Where(tab => tab.Breadcrumb.StartsWith("CMA CGM APIs", StringComparison.Ordinal)).Select(tab => tab.Snapshot()).ToList()
        };
        return ExportWriter?.Invoke(PostmanExporter.ExportCollectionV21(collection)) ?? Task.CompletedTask;
    }

    internal void AddImportedRequest(RequestDefinition request)
    {
        var tab = new RequestTabViewModel(this, request, WorkspaceLabel);
        _requests.Add(tab);
        ActiveWorkspace.Collections.Add(new NavigationRow(this, request.Name, 0, tab));
        Activate(tab);
    }

    private void LoadPersistedWorkspace()
    {
        if (_store is null) return;
        var savedGlobals = _store.LoadGlobals();
        if (savedGlobals.Count > 0) _globals.AddRange(savedGlobals);

        foreach (var env in _store.LoadEnvironments())
            Environments.Insert(Environments.Count - 1, env);

        foreach (var workspace in Workspaces)
        {
            foreach (var collection in _store.LoadCollections(workspace.Id))
            {
                _importedCollections.Add(collection);
                workspace.Collections.Add(BuildCollectionNavigation(collection));
            }
        }

        History.Clear();
        foreach (var entry in _store.LoadHistory(Preferences.RetentionDays))
            History.Add(new HistoryRow(this, entry));
        OnPropertyChanged(nameof(VisibleHistory));
    }

    private void RecordHistory(RequestDefinition snapshot, int statusCode)
    {
        var entry = new HistoryEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            Request = snapshot,
            StatusCode = statusCode,
            ExecutedAt = DateTimeOffset.UtcNow
        };
        History.Insert(0, new HistoryRow(this, entry));
        while (History.Count > 200)
            History.RemoveAt(History.Count - 1);
        OnPropertyChanged(nameof(VisibleHistory));
        _store?.SaveHistoryEntry(entry);
    }

    internal void OpenHistoryEntry(HistoryRow row)
    {
        // 用序列化深拷贝快照打开新标签，避免后续编辑或重放污染已保存的历史记录
        var json = System.Text.Json.JsonSerializer.Serialize(row.Entry.Request, PostDeskJsonContext.Default.RequestDefinition);
        var clone = System.Text.Json.JsonSerializer.Deserialize(json, PostDeskJsonContext.Default.RequestDefinition) ?? new RequestDefinition();
        clone.Id = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(clone.Name) || clone.Name == "Untitled Request")
            clone.Name = clone.Url;

        var tab = new RequestTabViewModel(this, clone, Language.Text("History", "History"));
        _requests.Add(tab);
        Activate(tab);
    }

    internal void DeleteHistoryEntry(HistoryRow row)
    {
        if (!History.Remove(row)) return;
        OnPropertyChanged(nameof(VisibleHistory));
        _store?.DeleteHistoryEntry(row.Entry.Id);
    }

    internal void ClearHistory()
    {
        if (History.Count == 0) return;
        History.Clear();
        OnPropertyChanged(nameof(VisibleHistory));
        _store?.ClearHistory();
    }

    internal void AddImported(PostmanImportResult imported)
    {
        foreach (var environment in imported.Environments)
        {
            _store?.SaveEnvironment(environment);
            var existing = Environments.FirstOrDefault(env => !IsNoEnvironment(env) && env.Id == environment.Id);
            if (existing is null)
                Environments.Insert(Environments.Count - 1, environment);
            else
            {
                Environments[Environments.IndexOf(existing)] = environment;
                if (ReferenceEquals(EditingEnvironment, existing))
                    OpenEnvironmentEditor(environment);
                else if (ReferenceEquals(SelectedEnvironment, existing))
                    SelectedEnvironment = environment;
            }
        }
        if (imported.Globals.Count > 0)
        {
            _globals.AddRange(imported.Globals);
            _store?.SaveGlobals(_globals);
        }
        var roots = ActiveWorkspace.Collections;
        foreach (var collection in imported.Collections)
        {
            if (_importedCollections.Any(existing => existing.Id == collection.Id))
                collection.Id = Guid.NewGuid().ToString("N");
            _store?.SaveCollection(collection, ActiveWorkspace.Id);
            _importedCollections.Add(collection);
            roots.Add(BuildCollectionNavigation(collection));
        }
        RefreshCollection();
        RefreshEnvironments();
    }

    /// <summary>
    /// 同步侧边栏环境列表（过滤 + 选中态 + 保护内置 No Environment 不可编辑/删除）。
    /// </summary>
    internal void RefreshEnvironments()
    {
        VisibleEnvironmentRows.Clear();
        foreach (var env in Environments)
        {
            if (SidebarFilter.Length > 0 && !Matches(env.Name)) continue;
            VisibleEnvironmentRows.Add(new EnvironmentRow(this, env, ReferenceEquals(env, SelectedEnvironment)));
        }
    }

    [RelayCommand]
    private void NewEnvironment()
    {
        var name = Language.IsChinese ? "新建环境" : "New Environment";
        var env = new VariableEnvironment { Name = name };
        var insertAt = Math.Max(0, Environments.Count - 1);
        Environments.Insert(insertAt, env);
        _store?.SaveEnvironment(env);
        Activity.Set("Environments");
        IsSidebarOpen = true;
        SelectedEnvironment = env;
        RefreshEnvironments();
        VisibleEnvironmentRows.FirstOrDefault(r => ReferenceEquals(r.Model, env))?.BeginRenameCommand.Execute(null);
    }

    internal void RenameEnvironment(VariableEnvironment env, string newName)
    {
        if (IsNoEnvironment(env) || !Environments.Contains(env)) return;
        env.Name = newName;
        _store?.SaveEnvironment(env);
        // 触发下拉列表项文本刷新
        var idx = Environments.IndexOf(env);
        if (idx >= 0)
        {
            Environments.RemoveAt(idx);
            Environments.Insert(idx, env);
        }
        OnPropertyChanged(nameof(EnvironmentName));
        if (ReferenceEquals(EditingEnvironment, env))
            OnPropertyChanged(nameof(EditingEnvironmentName));
        RefreshEnvironments();
    }

    internal void DuplicateEnvironment(VariableEnvironment env)
    {
        if (IsNoEnvironment(env) || !Environments.Contains(env)) return;
        var suffix = Language.IsChinese ? "副本" : "Copy";
        var copy = new VariableEnvironment
        {
            Name = $"{env.Name} {suffix}",
            Values = env.Values.Select(v => new KeyValueItem
            {
                Key = v.Key, Value = v.Value, Description = v.Description, Enabled = v.Enabled, Type = v.Type
            }).ToList()
        };
        var idx = Environments.IndexOf(env);
        Environments.Insert(idx >= 0 ? idx + 1 : Math.Max(0, Environments.Count - 1), copy);
        _store?.SaveEnvironment(copy);
        SelectedEnvironment = copy;
        RefreshEnvironments();
    }

    internal void DeleteEnvironment(VariableEnvironment env)
    {
        if (IsNoEnvironment(env) || !Environments.Contains(env)) return;
        _store?.DeleteEnvironment(env.Id);
        if (ReferenceEquals(EditingEnvironment, env))
            EditingEnvironment = null;
        Environments.Remove(env);
        if (ReferenceEquals(SelectedEnvironment, env))
            SelectedEnvironment = Environments.FirstOrDefault();
        RefreshEnvironments();
    }

    internal void OpenEnvironmentEditor(VariableEnvironment env)
    {
        if (IsNoEnvironment(env) || !Environments.Contains(env)) return;
        IsEnvironmentOpen = false;
        SelectedEnvironment = env;
        _loadingEnvironmentEditor = true;
        try
        {
            EnvironmentEditor.Load(env.Values);
        }
        finally
        {
            _loadingEnvironmentEditor = false;
        }
        EditingEnvironment = env;
        OnPropertyChanged(nameof(EditingEnvironmentName));
    }

    private void OnEnvironmentEditorChanged()
    {
        if (_loadingEnvironmentEditor || EditingEnvironment is null) return;
        EditingEnvironment.Values = EnvironmentEditor.GetItems();
        _store?.SaveEnvironment(EditingEnvironment);
        if (ReferenceEquals(SelectedEnvironment, EditingEnvironment))
        {
            OnPropertyChanged(nameof(EnvironmentValues));
            UpdateSnippet();
        }
    }

    private NavigationRow BuildCollectionNavigation(ApiCollection collection)
    {
        var root = new NavigationRow(this, collection.Name, 0, null, true,
            Children(collection.Folders, collection.Requests, collection.Name, 1, []))
        {
            OwnerCollection = collection
        };
        return root;

        NavigationRow[] Children(
            IEnumerable<CollectionFolder> folders,
            IEnumerable<RequestDefinition> requests,
            string path,
            int depth,
            IReadOnlyList<CollectionFolder> chain) =>
            folders.Select(folder =>
                {
                    var nextChain = chain.Append(folder).ToList();
                    return new NavigationRow(this, folder.Name, depth, null, false,
                        Children(folder.Folders, folder.Requests, $"{path}  /  {folder.Name}", depth + 1, nextChain));
                })
                .Concat(requests.Select(request =>
                {
                    var tab = new RequestTabViewModel(this, request, path, response: null, ownerCollection: collection, folderChain: chain);
                    _requests.Add(tab);
                    return new NavigationRow(this, request.Name, depth, tab);
                })).ToArray();
    }

    private string BuildBreadcrumbPath(NavigationRow row)
    {
        var segments = new Stack<string>();
        var current = row;
        while (current is not null)
        {
            segments.Push(current.Title);
            current = current.Parent;
        }
        return string.Join("  /  ", segments);
    }

    private ApiCollection SnapshotCollection(NavigationRow root)
    {
        var collection = new ApiCollection
        {
            Id = root.OwnerCollection?.Id ?? Guid.NewGuid().ToString("N"),
            Name = root.Title,
            Variables = root.OwnerCollection?.Variables ?? [],
            Auth = root.OwnerCollection?.Auth ?? new AuthConfig(),
            Scripts = root.OwnerCollection?.Scripts ?? new ScriptBlock()
        };

        void Collect(NavigationRow node, List<CollectionFolder> folders, List<RequestDefinition> requests)
        {
            foreach (var child in node.Children)
            {
                if (child.Request is { } tab)
                {
                    requests.Add(tab.Snapshot());
                }
                else
                {
                    var folder = new CollectionFolder { Name = child.Title };
                    Collect(child, folder.Folders, folder.Requests);
                    folders.Add(folder);
                }
            }
        }

        Collect(root, collection.Folders, collection.Requests);
        return collection;
    }

    private NavigationRow GetRootRow(NavigationRow row)
    {
        var current = row;
        while (current.Parent is not null)
            current = current.Parent;
        return current;
    }

    private void PersistRootCollection(NavigationRow root)
    {
        var newCollection = root.OwnerCollection is null;
        var snapshot = SnapshotCollection(root);
        root.OwnerCollection = snapshot;
        if (!_importedCollections.Any(c => c.Id == snapshot.Id))
            _importedCollections.Add(snapshot);
        _store?.SaveCollection(snapshot, newCollection ? ActiveWorkspace.Id : null);
    }

    internal void AddRequestToRow(NavigationRow parent)
    {
        if (!parent.IsFolder) return;
        parent.IsExpanded = true;
        var definition = DemoRequests.New(Preferences.NewProtocol);
        definition.Name = Language.IsChinese ? "新建请求" : "New Request";
        var tab = new RequestTabViewModel(this, definition, BuildBreadcrumbPath(parent));
        _requests.Add(tab);
        var child = new NavigationRow(this, tab.Name, parent.Depth + 1, tab) { Parent = parent };
        parent.Children.Add(child);
        PersistRootCollection(GetRootRow(parent));
        Activate(tab);
    }

    internal void AddFolderToRow(NavigationRow parent)
    {
        if (!parent.IsFolder) return;
        parent.IsExpanded = true;
        var name = Language.IsChinese ? "新建文件夹" : "New Folder";
        var folder = new NavigationRow(this, name, parent.Depth + 1, null, true) { Parent = parent };
        parent.Children.Add(folder);
        PersistRootCollection(GetRootRow(parent));
        RefreshCollection();
        folder.BeginRenameCommand.Execute(null);
    }

    internal void RenameRow(NavigationRow row, string newName)
    {
        row.Title = newName;
        PersistRootCollection(GetRootRow(row));
        RefreshCollection();
    }

    /// <summary>
    /// 从请求页顶部标题栏原地重命名后，同步更新侧边栏集合节点标题并持久化。
    /// </summary>
    internal void SyncRequestName(RequestTabViewModel tab, string newName)
    {
        if (FindNavigationRow(tab) is { } row)
        {
            row.Title = newName;
            PersistRootCollection(GetRootRow(row));
            RefreshCollection();
        }
        SaveSession();
    }

    internal void DuplicateRow(NavigationRow row)
    {
        NavigationRow CloneNode(NavigationRow source, int depth, string nameSuffix)
        {
            var clonedName = string.IsNullOrEmpty(nameSuffix) ? source.Title : $"{source.Title} {nameSuffix}";
            if (source.Request is { } tab)
            {
                var snap = tab.Snapshot();
                snap.Id = Guid.NewGuid().ToString("N");
                snap.Name = clonedName;
                var newTab = new RequestTabViewModel(this, snap, tab.Breadcrumb);
                _requests.Add(newTab);
                return new NavigationRow(this, newTab.Name, depth, newTab);
            }

            var clonedChildren = source.Children.Select(c => CloneNode(c, depth + 1, string.Empty)).ToArray();
            return new NavigationRow(this, clonedName, depth, null, source.IsExpanded, clonedChildren);
        }

        var suffix = Language.IsChinese ? "副本" : "Copy";
        var copy = CloneNode(row, row.Depth, suffix);
        if (row.Parent is { } parent)
        {
            copy.Parent = parent;
            var idx = parent.Children.IndexOf(row);
            parent.Children.Insert(idx >= 0 ? idx + 1 : parent.Children.Count, copy);
            PersistRootCollection(GetRootRow(parent));
        }
        else
        {
            var roots = ActiveWorkspace.Collections;
            var idx = roots.IndexOf(row);
            roots.Insert(idx >= 0 ? idx + 1 : roots.Count, copy);
            PersistRootCollection(copy);
        }
        RefreshCollection();
        if (copy.Request is { } duplicatedTab)
            Activate(duplicatedTab);
    }

    private void CloseNavigationRequests(NavigationRow row)
    {
        if (row.Request is { } tab)
        {
            if (ReferenceEquals(PendingCloseTab, tab)) PendingCloseTab = null;
            if (ReferenceEquals(_closeAfterSaveTab, tab)) _closeAfterSaveTab = null;
            Close(tab, force: true);
            _requests.Remove(tab);
            SearchResults.Remove(tab);
        }
        foreach (var child in row.Children)
            CloseNavigationRequests(child);
    }

    internal void DeleteRow(NavigationRow row)
    {
        if (row.Parent is { } parent)
        {
            var root = GetRootRow(parent);
            CloseNavigationRequests(row);
            parent.Children.Remove(row);
            PersistRootCollection(root);
        }
        else
        {
            var workspace = Workspaces.FirstOrDefault(ws => ws.Collections.Contains(row));
            if (workspace is null) return;
            if (row.OwnerCollection is { } col)
            {
                _store?.DeleteCollection(col.Id);
                _importedCollections.RemoveAll(c => c.Id == col.Id);
            }
            CloseNavigationRequests(row);
            workspace.Collections.Remove(row);
            workspace.NotifyMetadata();
        }
        RefreshCollection();
    }

    internal async Task RunCollectionRowAsync(NavigationRow row)
    {
        var root = GetRootRow(row);
        var collection = SnapshotCollection(root);
        IsConsoleOpen = true;
        AddLog("RUNNER", $"Starting Collection Runner · {collection.Name}");
        var runner = new CollectionRunner();
        var progress = new Progress<RunnerStepResult>(step =>
            AddLog(step.Succeeded ? "TEST" : "ERROR",
                $"[#{step.Iteration}] {step.Method} {step.RequestName} → {step.StatusCode} ({step.DurationMs:0} ms) · {step.TestsPassed} passed, {step.TestsFailed} failed"));
        var report = await runner.RunAsync(
            collection,
            ActiveEnvironment,
            _globals,
            progress: progress);
        AddLog("RUNNER", $"Completed {report.CollectionName}: {report.PassedRequests}/{report.TotalRequests} passed ({report.TotalDurationMs:0} ms)");
    }

    internal Task ExportCollectionRowAsync(NavigationRow row)
    {
        var collection = SnapshotCollection(GetRootRow(row));
        return ExportWriter?.Invoke(PostmanExporter.ExportCollectionV21(collection)) ?? Task.CompletedTask;
    }

    internal async Task CopyRowAsCurlAsync(NavigationRow row)
    {
        if (row.Request is not { } tab) return;
        var request = tab.Snapshot();
        var scope = VariableScope.FromSources(
            globals: _globals,
            collection: tab.OwnerCollection?.Variables,
            environment: SelectedEnvironment?.Values.Where(item => item.Type != "secret"));
        var resolved = ResolvedHttpRequest.Build(request, scope, new AuthConfig { Type = AuthType.NoAuth }, !SnippetPlaceholders);
        var curl = CodeGeneratorRegistry.Generate("curl", resolved,
            new CodeGenOptions(IndentCount: SnippetIndent, FollowRedirects: SnippetRedirects, LongFormFlags: SnippetLongFlags,
                ResolveVariables: !SnippetPlaceholders));
        await CopyTextAsync(curl);
    }

    internal IReadOnlyList<NavigationRow> GetRootCollections() => ActiveWorkspace.Collections;

    /// <summary>
    /// 地址栏智能联想（对齐主流 API 客户端逻辑）：
    /// 1) 光标位于未闭合的 "{{" 后时，联想当前环境变量与内置动态变量（带值预览）；
    /// 2) 否则从最近发送历史（优先）与当前工作区集合中收集 URL 候选：支持空输入直接展示最近记录、自动过滤与当前完全一致的 URL，并按去协议前缀匹配 > 子串匹配排序。
    /// </summary>
    internal IReadOnlyList<UrlSuggestionItem> SuggestUrls(string? query, int caretIndex = -1)
    {
        var raw = query ?? string.Empty;
        if (CurlImporter.LooksLikeCurl(raw.Trim())) return [];

        // 1) 检测光标前是否处于未闭合的 "{{" 变量输入上下文
        var caret = caretIndex < 0 ? raw.Length : Math.Clamp(caretIndex, 0, raw.Length);
        var beforeCaret = raw[..caret];
        var openIdx = beforeCaret.LastIndexOf("{{", StringComparison.Ordinal);
        if (openIdx >= 0 && beforeCaret.IndexOf("}}", openIdx + 2, StringComparison.Ordinal) < 0)
        {
            var varQuery = beforeCaret[(openIdx + 2)..];
            return SuggestUrlVariables(varQuery, openIdx, caret - openIdx);
        }

        // 2) URL 联想：历史优先（最新发送在前），再补充工作区集合，按 URL 去重
        var q = raw.Trim();
        var qNoScheme = StripUrlScheme(q);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scored = new List<(int Score, int Order, UrlSuggestionItem Item)>();
        var order = 0;

        void Consider(string method, string? rawUrl, string? name)
        {
            var url = rawUrl?.Trim();
            if (string.IsNullOrEmpty(url)) return;
            // 与当前输入完全相同时不再重复弹出自身
            if (q.Length > 0 && string.Equals(url, q, StringComparison.OrdinalIgnoreCase)) return;
            if (!seen.Add(url)) return;

            int score;
            if (q.Length == 0)
            {
                score = 100;
            }
            else
            {
                var urlNoScheme = StripUrlScheme(url);
                if (url.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                    score = 400;
                else if (qNoScheme.Length > 0 && urlNoScheme.StartsWith(qNoScheme, StringComparison.OrdinalIgnoreCase))
                    score = 350;
                else if (url.Contains(q, StringComparison.OrdinalIgnoreCase))
                    score = 250 - Math.Min(100, url.IndexOf(q, StringComparison.OrdinalIgnoreCase));
                else if (!string.IsNullOrEmpty(name) && name.Contains(q, StringComparison.OrdinalIgnoreCase))
                    score = 120;
                else
                    return;
            }

            scored.Add((score, order++, new UrlSuggestionItem(method, url, name ?? string.Empty)));
        }

        void Walk(NavigationRow row)
        {
            if (row.Request is { } tab) Consider(tab.Method, tab.Url, tab.Name);
            foreach (var child in row.Children) Walk(child);
        }

        foreach (var item in History) Consider(item.Method, item.Url, item.Name);
        foreach (var root in ActiveWorkspace.Collections) Walk(root);

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Order)
            .Take(8)
            .Select(x => x.Item)
            .ToList();
    }

    private IReadOnlyList<UrlSuggestionItem> SuggestUrlVariables(string varQuery, int replaceStart, int replaceLength)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scored = new List<(int Score, int Order, UrlSuggestionItem Item)>();
        var order = 0;

        void ConsiderVar(string name, string value, string scopeTag)
        {
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) return;
            int score;
            if (varQuery.Length == 0)
                score = 100;
            else if (name.StartsWith(varQuery, StringComparison.OrdinalIgnoreCase))
                score = 300;
            else if (name.Contains(varQuery, StringComparison.OrdinalIgnoreCase))
                score = 200;
            else
                return;

            scored.Add((score, order++, UrlSuggestionItem.ForVariable(scopeTag, name, value, replaceStart, replaceLength)));
        }

        if (ActiveEnvironment is { } env)
        {
            foreach (var kv in env.Values)
            {
                if (kv.Enabled && !string.IsNullOrWhiteSpace(kv.Key))
                    ConsiderVar(kv.Key.Trim(), kv.Value ?? string.Empty, "ENV");
            }
        }

        ConsiderVar("$guid", "UUID v4", "DYN");
        ConsiderVar("$timestamp", "Unix seconds", "DYN");
        ConsiderVar("$isoTimestamp", "ISO-8601 UTC", "DYN");
        ConsiderVar("$randomInt", "0..1000", "DYN");
        ConsiderVar("$randomBoolean", "true / false", "DYN");

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Order)
            .Take(8)
            .Select(x => x.Item)
            .ToList();
    }

    private static string StripUrlScheme(string url)
    {
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return url[8..];
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return url[7..];
        return url;
    }

    private NavigationRow? FindNavigationRow(RequestTabViewModel tab)
    {
        NavigationRow? Search(IEnumerable<NavigationRow> nodes)
        {
            foreach (var node in nodes)
            {
                if (ReferenceEquals(node.Request, tab)) return node;
                if (Search(node.Children) is { } found) return found;
            }
            return null;
        }
        foreach (var ws in Workspaces)
        {
            if (Search(ws.Collections) is { } found) return found;
        }
        return null;
    }

    internal void SwitchWorkspace(WorkspaceItem target)
    {
        if (ReferenceEquals(ActiveWorkspace, target) || !Workspaces.Contains(target)) return;
        _store?.SetSetting("active_workspace", target.Id);
        foreach (var ws in Workspaces)
            ws.IsActive = ReferenceEquals(ws, target);
        ActiveWorkspace = target;
        OnPropertyChanged(nameof(WorkspaceLabel));
        RefreshCollection();
    }

    internal WorkspaceItem CreateWorkspace(string name, string description, bool switchToNew = true)
    {
        var ws = new WorkspaceItem(this, Guid.NewGuid().ToString("N"), name, description);
        _store?.SaveWorkspace(ws.Id, name, description);
        Workspaces.Add(ws);
        if (switchToNew)
            SwitchWorkspace(ws);
        foreach (var item in Workspaces)
            item.NotifyMetadata();
        return ws;
    }

    internal void RenameWorkspace(WorkspaceItem ws, string name, string description)
    {
        if (!Workspaces.Contains(ws)) return;
        _store?.SaveWorkspace(ws.Id, name, description);
        ws.Name = name;
        ws.Description = description;
        if (ReferenceEquals(ws, ActiveWorkspace))
            OnPropertyChanged(nameof(WorkspaceLabel));
        ws.NotifyMetadata();
    }

    internal void DeleteWorkspace(WorkspaceItem ws)
    {
        var idx = Workspaces.IndexOf(ws);
        if (idx < 0 || Workspaces.Count <= 1) return;

        _store?.DeleteWorkspace(ws.Id);
        foreach (var root in ws.Collections)
        {
            if (root.OwnerCollection is { } collection)
                _importedCollections.RemoveAll(c => c.Id == collection.Id);
            CloseNavigationRequests(root);
        }
        ws.Collections.Clear();
        Workspaces.RemoveAt(idx);
        if (ReferenceEquals(ActiveWorkspace, ws))
            SwitchWorkspace(Workspaces[Math.Clamp(idx, 0, Workspaces.Count - 1)]);
        foreach (var item in Workspaces)
            item.NotifyMetadata();
        SaveSession();
    }

    internal void RequestSave(RequestTabViewModel tab)
    {
        if (FindNavigationRow(tab) is { } existing)
        {
            tab.IsDirty = false;
            var root = GetRootRow(existing);
            if (root.OwnerCollection is not null)
                _store?.SaveCollection(SnapshotCollection(root));
            return;
        }
        SaveRequested?.Invoke(new SaveRequestViewModel(this, tab, saveAsCopy: false));
    }

    internal void RequestSaveAs(RequestTabViewModel tab)
    {
        SaveRequested?.Invoke(new SaveRequestViewModel(this, tab, saveAsCopy: FindNavigationRow(tab) is not null));
    }

    internal NavigationRow CreateCollectionForSave(string name)
    {
        var collection = new ApiCollection { Name = name };
        _importedCollections.Add(collection);
        var row = new NavigationRow(this, name, 0, null, true) { OwnerCollection = collection };
        ActiveWorkspace.Collections.Add(row);
        _store?.SaveCollection(collection, ActiveWorkspace.Id);
        RefreshCollection();
        ActiveWorkspace.NotifyMetadata();
        return row;
    }

    internal NavigationRow CreateFolderForSave(NavigationRow parent, string name)
    {
        parent.IsExpanded = true;
        var folder = new NavigationRow(this, name, parent.Depth + 1, null, true) { Parent = parent };
        parent.Children.Add(folder);
        var root = GetRootRow(parent);
        if (root.OwnerCollection is not null)
            _store?.SaveCollection(SnapshotCollection(root));
        RefreshCollection();
        return folder;
    }

    internal void SaveTabToFolder(RequestTabViewModel tab, string newName, NavigationRow targetFolder, bool saveAsCopy)
    {
        targetFolder.IsExpanded = true;
        var breadcrumb = BuildBreadcrumbPath(targetFolder);
        var root = GetRootRow(targetFolder);

        if (saveAsCopy)
        {
            var snap = tab.Snapshot();
            snap.Id = Guid.NewGuid().ToString("N");
            snap.Name = newName;
            var copyTab = new RequestTabViewModel(this, snap, breadcrumb, ownerCollection: root.OwnerCollection);
            _requests.Add(copyTab);
            var copyRow = new NavigationRow(this, copyTab.Name, targetFolder.Depth + 1, copyTab) { Parent = targetFolder };
            targetFolder.Children.Add(copyRow);
            copyTab.IsDirty = false;
            Activate(copyTab);
        }
        else
        {
            tab.Name = newName;
            tab.Breadcrumb = breadcrumb;
            tab.OwnerCollection = root.OwnerCollection;
            var row = new NavigationRow(this, tab.Name, targetFolder.Depth + 1, tab) { Parent = targetFolder };
            targetFolder.Children.Add(row);
            tab.IsDirty = false;
            RefreshCollection();
        }

        PersistRootCollection(root);
        if (ReferenceEquals(_closeAfterSaveTab, tab))
        {
            _closeAfterSaveTab = null;
            Close(tab, force: true);
        }
        else
        {
            SaveSession();
        }
    }

    [RelayCommand]
    private void NewCollection()
    {
        var name = Language.IsChinese ? "新建集合" : "New Collection";
        var collection = new ApiCollection { Name = name };
        _importedCollections.Add(collection);
        var row = new NavigationRow(this, name, 0, null, true) { OwnerCollection = collection };
        ActiveWorkspace.Collections.Add(row);
        _store?.SaveCollection(collection, ActiveWorkspace.Id);
        Activity.Set("Collections");
        IsSidebarOpen = true;
        RefreshCollection();
        ActiveWorkspace.NotifyMetadata();
        row.BeginRenameCommand.Execute(null);
    }

    private CodeGenOptions BuildCurrentSnippetOptions() => new(
        IndentChar: SnippetIndentType == "Tab" ? "\t" : " ",
        IndentCount: SnippetIndent,
        FollowRedirects: SnippetRedirects,
        TrimRequestBody: SnippetTrimBody,
        IncludeBoilerplate: SnippetIncludeBoilerplate,
        LongFormFlags: SnippetLongFlags,
        Multiline: SnippetMultiline,
        TimeoutSeconds: Math.Clamp((int)(SnippetTimeoutSeconds ?? 0), 0, 600),
        ResolveVariables: !SnippetPlaceholders,
        LineContinuation: SnippetLineContinuation,
        QuoteType: SnippetQuoteType,
        FollowOriginalHttpMethod: SnippetFollowOriginalMethod,
        SilentMode: SnippetSilentMode,
        UseEs6: SnippetUseEs6);

    private void LoadSnippetOptionsForTarget(string targetId)
    {
        if (!_snippetOptionsByTarget.TryGetValue(targetId, out var opt))
        {
            var json = _store?.GetSetting($"preferences.snippet_options.{targetId}");
            if (!string.IsNullOrEmpty(json))
            {
                try { opt = JsonSerializer.Deserialize(json, PostDeskJsonContext.Default.CodeGenOptions); }
                catch (JsonException) { }
            }
            opt ??= new CodeGenOptions();
            _snippetOptionsByTarget[targetId] = opt;
        }
        _loadingSnippetOptions = true;
        try
        {
            SnippetIndentType = opt.IndentChar == "\t" ? "Tab" : "Space";
            SnippetIndent = opt.IndentCount;
            SnippetRedirects = opt.FollowRedirects;
            SnippetTrimBody = opt.TrimRequestBody;
            SnippetIncludeBoilerplate = opt.IncludeBoilerplate;
            SnippetLongFlags = opt.LongFormFlags;
            SnippetMultiline = opt.Multiline;
            SnippetTimeoutSeconds = opt.TimeoutSeconds;
            SnippetPlaceholders = !opt.ResolveVariables;
            SnippetLineContinuation = opt.LineContinuation;
            SnippetQuoteType = opt.QuoteType;
            SnippetFollowOriginalMethod = opt.FollowOriginalHttpMethod;
            SnippetSilentMode = opt.SilentMode;
            SnippetUseEs6 = opt.UseEs6;
        }
        finally
        {
            _loadingSnippetOptions = false;
        }
    }

    private void SaveAndRefreshSnippetOptions()
    {
        if (_loadingSnippetOptions) return;
        var options = BuildCurrentSnippetOptions();
        _snippetOptionsByTarget[SnippetTarget.Id] = options;
        _store?.SetSetting($"preferences.snippet_options.{SnippetTarget.Id}", JsonSerializer.Serialize(options, PostDeskJsonContext.Default.CodeGenOptions));
        UpdateSnippet();
    }

    private void UpdateSnippet()
    {
        CopiedSnippet = false;
        if (ActiveTab?.Snapshot() is not { } request) { Snippet = string.Empty; return; }
        var scope = VariableScope.FromSources(
            globals: _globals,
            collection: ActiveTab.OwnerCollection?.Variables,
            environment: SelectedEnvironment?.Values.Where(item => item.Type != "secret"));
        foreach (var item in request.Headers.Where(item => item.Key.Equals("authorization", StringComparison.OrdinalIgnoreCase)
                     || item.Key.Equals("cookie", StringComparison.OrdinalIgnoreCase))) item.Value = "••••••••";
        foreach (var item in request.Headers.Where(item => item.Type == "secret")) item.Value = "••••••••";
        var options = BuildCurrentSnippetOptions();
        var resolved = ResolvedHttpRequest.Build(request, scope, new AuthConfig { Type = AuthType.NoAuth }, options.ResolveVariables);
        Snippet = CodeGeneratorRegistry.Generate(SnippetTarget.Id, resolved, options);
    }

    private void RefreshConsole()
    {
        ConsoleRows.Clear();
        foreach (var row in _logs.Where(row => ConsoleLevels.Value == "All" || row.Level == ConsoleLevels.Value)) ConsoleRows.Add(row);
        OnPropertyChanged(nameof(ConsoleLabel));
    }

    private void AddLog(string level, string message, string? time = null)
    {
        _logs.Add(new ConsoleRow(time ?? DateTime.Now.ToString("HH:mm:ss.fff"), level, message));
        RefreshConsole();
    }

    private void Translate()
    {
        Activity.Translate();
        ConsoleLevels.Translate();
        Preferences.Translate();
        EnvironmentEditor.Translate();
        Toolbox.Translate();
        foreach (var tab in _requests) tab.Translate();
        foreach (var property in new[] { nameof(WorkspaceLabel), nameof(ActivityTitle), nameof(SidebarWatermark), nameof(LocalLabel),
                     nameof(ConsoleLabel), nameof(ProxyLabel), nameof(CopyLabel), nameof(EnvironmentName) }) OnPropertyChanged(property);
    }

    partial void OnSidebarFilterChanged(string value)
    {
        RefreshCollection();
        RefreshEnvironments();
        foreach (var property in new[] { nameof(VisibleHistory), nameof(VisibleEnvironments),
                     nameof(ShowHttpProtocol), nameof(ShowGraphQLProtocol), nameof(ShowGrpcProtocol),
                     nameof(ShowWsProtocol), nameof(ShowSocketIOProtocol), nameof(ShowSseProtocol),
                     nameof(ShowMqttProtocol), nameof(ShowSoapProtocol), nameof(ShowKafkaProtocol), nameof(ShowMcpProtocol) })
            OnPropertyChanged(property);
    }
    partial void OnSearchTextChanged(string value)
    {
        SearchResults.Clear();
        foreach (var tab in _requests.Where(tab => tab.Name.Contains(value, StringComparison.OrdinalIgnoreCase)
                     || tab.Url.Contains(value, StringComparison.OrdinalIgnoreCase))) SearchResults.Add(tab);
    }
    partial void OnActiveTabChanged(RequestTabViewModel? value)
    {
        OnPropertyChanged(nameof(HasActiveTab));
        OnPropertyChanged(nameof(HasHttpTab));
        OnPropertyChanged(nameof(HasProtocolTab));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowHttpWorkspace));
        OnPropertyChanged(nameof(ShowProtocolWorkspace));
        UpdateSnippet();
    }

    partial void OnEditingEnvironmentChanged(VariableEnvironment? value)
    {
        OnPropertyChanged(nameof(IsEditingEnvironment));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowHttpWorkspace));
        OnPropertyChanged(nameof(ShowProtocolWorkspace));
        OnPropertyChanged(nameof(EditingEnvironmentName));
    }

    partial void OnPendingCloseTabChanged(RequestTabViewModel? value)
    {
        OnPropertyChanged(nameof(HasPendingCloseTab));
        OnPropertyChanged(nameof(PendingCloseMessage));
        ActiveTab?.NotifyOverlayVisibilityChanged();
    }

    partial void OnSelectedEnvironmentChanged(VariableEnvironment? value)
    {
        OnPropertyChanged(nameof(EnvironmentValues));
        OnPropertyChanged(nameof(EnvironmentName));
        OnPropertyChanged(nameof(CanEditSelectedEnvironment));
        foreach (var row in VisibleEnvironmentRows)
            row.IsActive = ReferenceEquals(row.Model, value);
        UpdateSnippet();
        SaveSession();
    }
    partial void OnIsSearchOpenChanged(bool value) => ActiveTab?.NotifyOverlayVisibilityChanged();
    partial void OnIsEnvironmentOpenChanged(bool value) => ActiveTab?.NotifyOverlayVisibilityChanged();
    partial void OnIsSnippetSettingsOpenChanged(bool value) => ActiveTab?.NotifyOverlayVisibilityChanged();
    partial void OnIsSideBySideChanged(bool value) => Preferences.Layout.Set(value ? "Side by side" : "Stacked");
    partial void OnCopiedSnippetChanged(bool value) => OnPropertyChanged(nameof(CopyLabel));
    partial void OnSnippetTargetChanged(CodeGenTarget value)
    {
        _store?.SetSetting(SnippetTargetSetting, value.Id);
        LoadSnippetOptionsForTarget(value.Id);
        foreach (var p in new[]
        {
            nameof(SnippetSyntax), nameof(SnippetSettingsTitle),
            nameof(SnippetShowMultiline), nameof(SnippetShowLongFlags), nameof(SnippetShowLineContinuation),
            nameof(SnippetShowQuoteType), nameof(SnippetShowFollowRedirects), nameof(SnippetShowFollowOriginalMethod),
            nameof(SnippetShowSilentMode), nameof(SnippetShowIncludeBoilerplate), nameof(SnippetShowUseEs6),
            nameof(SnippetShowIndent), nameof(SnippetShowTrimBody), nameof(SnippetShowTimeout),
            nameof(SnippetShowKeepPlaceholders)
        }) OnPropertyChanged(p);
        UpdateSnippet();
    }
    partial void OnSnippetIndentChanged(int value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetIndentTypeChanged(string value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetMultilineChanged(bool value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetRedirectsChanged(bool value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetLongFlagsChanged(bool value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetFollowOriginalMethodChanged(bool value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetSilentModeChanged(bool value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetIncludeBoilerplateChanged(bool value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetUseEs6Changed(bool value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetTrimBodyChanged(bool value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetPlaceholdersChanged(bool value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetLineContinuationChanged(string value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetQuoteTypeChanged(string value) => SaveAndRefreshSnippetOptions();
    partial void OnSnippetTimeoutSecondsChanged(decimal? value) => SaveAndRefreshSnippetOptions();

    [RelayCommand] private void ToggleSnippetSettings() => IsSnippetSettingsOpen = !IsSnippetSettingsOpen;
    [RelayCommand] private void CloseSnippetSettings() => IsSnippetSettingsOpen = false;
    [RelayCommand]
    private void ResetSnippetOptions()
    {
        _snippetOptionsByTarget.Remove(SnippetTarget.Id);
        _store?.SetSetting($"preferences.snippet_options.{SnippetTarget.Id}", string.Empty);
        LoadSnippetOptionsForTarget(SnippetTarget.Id);
        UpdateSnippet();
    }
    partial void OnUtilityChanged(string value)
    {
        foreach (var property in new[] { nameof(HasUtility), nameof(ShowSnippet), nameof(ShowDocs), nameof(ShowInfo) }) OnPropertyChanged(property);
    }

    [RelayCommand] private void ToggleSidebar() => IsSidebarOpen = !IsSidebarOpen;
    [RelayCommand] private void ToggleSplit() => IsSideBySide = !IsSideBySide;
    [RelayCommand] private void ToggleConsole() => IsConsoleOpen = !IsConsoleOpen;
    [RelayCommand] private void ClearConsole() { _logs.Clear(); RefreshConsole(); }
    [RelayCommand] private void ToggleEnvironment() => IsEnvironmentOpen = !IsEnvironmentOpen;
    [RelayCommand] private void ToggleUtility(string? drawer) => Utility = drawer == Utility ? string.Empty : drawer ?? string.Empty;
    [RelayCommand] private void OpenWorkspaceManager() => WorkspaceManagerRequested?.Invoke(new WorkspaceManagerViewModel(this));
    [RelayCommand] private void ToggleToolboxEncoding() => ToolboxEncodingExpanded = !ToolboxEncodingExpanded;
    [RelayCommand] private void ToggleToolboxCrypto() => ToolboxCryptoExpanded = !ToolboxCryptoExpanded;
    [RelayCommand] private void ToggleToolboxFormat() => ToolboxFormatExpanded = !ToolboxFormatExpanded;
    [RelayCommand] private void ToggleToolboxUtilities() => ToolboxUtilitiesExpanded = !ToolboxUtilitiesExpanded;
    [RelayCommand]
    private void OpenToolboxTool(string? toolName)
    {
        if (Enum.TryParse<ToolboxKind>(toolName, ignoreCase: true, out var kind))
            Toolbox.SelectTool(kind);
        ToolboxRequested?.Invoke(Toolbox);
    }
    [RelayCommand] private void SelectActivity(string id) { Activity.Set(id); SidebarFilter = string.Empty; IsSidebarOpen = true; OnPropertyChanged(nameof(SidebarWatermark)); }
    [RelayCommand] private void SetEnvironment(VariableEnvironment environment) { if (Environments.Contains(environment)) SelectedEnvironment = environment; }
    [RelayCommand]
    private void SelectEnvironment(VariableEnvironment environment)
    {
        if (!Environments.Contains(environment)) return;
        SelectedEnvironment = environment;
        if (IsNoEnvironment(environment)) EditingEnvironment = null;
        else OpenEnvironmentEditor(environment);
    }
    [RelayCommand] private void EditSelectedEnvironment() { if (ActiveEnvironment is { } env) OpenEnvironmentEditor(env); }
    [RelayCommand] private void CloseEnvironmentEditor() => EditingEnvironment = null;
    [RelayCommand] private void OpenSettings() => SettingsRequested?.Invoke();
    [RelayCommand] private void OpenAbout() { Preferences.Sections.Set("About PostDesk"); SettingsRequested?.Invoke(); }
    [RelayCommand] private Task CheckForUpdatesAsync() => Preferences.CheckForUpdatesAsync();
    [RelayCommand] private Task CopyActiveResponseAsync() => ActiveTab?.CopyResponseCommand.ExecuteAsync(null) ?? Task.CompletedTask;
    [RelayCommand] private void ToggleActiveResponseSearch() => ActiveTab?.ToggleResponseSearchCommand.Execute(null);
    [RelayCommand] private void OpenImport() => ImportRequested?.Invoke(new ImportViewModel(this));
    [RelayCommand]
    private void OpenSearch()
    {
        if (SearchText.Length == 0)
            OnSearchTextChanged(string.Empty);
        else
            SearchText = string.Empty;
        IsSearchOpen = true;
    }
    [RelayCommand] private void CloseSearch() { IsSearchOpen = false; IsSnippetSettingsOpen = false; PendingCloseTab = null; }
    [RelayCommand]
    private void ConfirmCloseDiscard()
    {
        if (PendingCloseTab is not { } tab) return;
        PendingCloseTab = null;
        tab.IsDirty = false;
        Close(tab, force: true);
    }

    [RelayCommand]
    private void ConfirmCloseSave()
    {
        if (PendingCloseTab is not { } tab) return;
        PendingCloseTab = null;
        if (FindNavigationRow(tab) is not null)
        {
            RequestSave(tab);
            Close(tab, force: true);
        }
        else
        {
            // 未归属集合的临时 Tab：先弹出保存请求窗口，保存完成后自动关闭
            _closeAfterSaveTab = tab;
            RequestSave(tab);
        }
    }

    [RelayCommand] private void CancelCloseTab() => PendingCloseTab = null;
    [RelayCommand] private void OpenCookies() => ActiveTab?.ResponseTabs.Set("Cookies");
    [RelayCommand] private void CloseActive() { if (ActiveTab is { } tab) Close(tab); }
    [RelayCommand] private void SaveActive() => ActiveTab?.SaveCommand.Execute(null);
    [RelayCommand] private void SaveActiveAs() => ActiveTab?.SaveAsCommand.Execute(null);
    [RelayCommand] private Task SendActiveAsync() => ActiveTab?.SendCommand.ExecuteAsync(null) ?? Task.CompletedTask;

    [RelayCommand]
    private async Task RunActiveCollectionAsync()
    {
        var collection = ActiveTab?.OwnerCollection ?? _importedCollections.LastOrDefault();
        if (collection is null) return;
        IsConsoleOpen = true;
        AddLog("RUNNER", $"Starting Collection Runner · {collection.Name}");
        var runner = new CollectionRunner();
        var progress = new Progress<RunnerStepResult>(step =>
            AddLog(step.Succeeded ? "TEST" : "ERROR",
                $"[#{step.Iteration}] {step.Method} {step.RequestName} → {step.StatusCode} ({step.DurationMs:0} ms) · {step.TestsPassed} passed, {step.TestsFailed} failed"));
        var report = await runner.RunAsync(
            collection,
            ActiveEnvironment,
            _globals,
            progress: progress);
        AddLog("RUNNER", $"Completed {report.CollectionName}: {report.PassedRequests}/{report.TotalRequests} passed ({report.TotalDurationMs:0} ms)");
    }
    [RelayCommand] private void NewRequest() => NewProtocol(Preferences.NewProtocol.ToString());
    [RelayCommand]
    private void NewProtocol(string protocol)
    {
        var kind = Enum.Parse<RequestProtocol>(protocol);
        var definition = DemoRequests.New(kind);
        var tab = new RequestTabViewModel(this, definition, kind switch
        {
            RequestProtocol.Grpc => "Shipment Streams", RequestProtocol.WebSocket => "Tracking Feed",
            RequestProtocol.Mqtt => "Shipment Telemetry", _ => WorkspaceLabel
        });
        _requests.Add(tab);
        Activate(tab);
    }

    private CancellationTokenSource? _snippetCopyCts;

    [RelayCommand]
    private async Task CopySnippetAsync()
    {
        if (string.IsNullOrEmpty(Snippet)) return;
        await CopyTextAsync(Snippet);
        _snippetCopyCts?.Cancel();
        var cts = new CancellationTokenSource();
        _snippetCopyCts = cts;
        CopiedSnippet = true;
        try
        {
            await Task.Delay(1400, cts.Token);
            CopiedSnippet = false;
        }
        catch (TaskCanceledException) { }
    }
}

public sealed record ConsoleRow(string Time, string Level, string Message);

/// <summary>
/// 侧边栏环境行视图模型：支持选中预览、行内重命名、复制副本与删除（内置 No Environment 受保护）。
/// </summary>
public sealed partial class EnvironmentRow : ObservableObject
{
    private readonly MainWindowViewModel _workspace;

    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isRenaming;
    [ObservableProperty] private string _editName = string.Empty;

    internal EnvironmentRow(MainWindowViewModel workspace, VariableEnvironment model, bool isActive)
    {
        _workspace = workspace;
        Model = model;
        _isActive = isActive;
    }

    public VariableEnvironment Model { get; }
    public string Name => _workspace.IsNoEnvironment(Model)
        ? _workspace.Language.Text("NoEnvironment", "No Environment")
        : Model.Name;
    public bool CanModify => !_workspace.IsNoEnvironment(Model);

    [RelayCommand]
    private void Select()
    {
        if (IsRenaming) return;
        _workspace.SelectEnvironmentCommand.Execute(Model);
    }

    [RelayCommand]
    private void EditVariables()
    {
        if (!CanModify) return;
        _workspace.OpenEnvironmentEditor(Model);
    }

    [RelayCommand]
    private void BeginRename()
    {
        if (!CanModify) return;
        EditName = Model.Name;
        IsRenaming = true;
    }

    [RelayCommand]
    private void CommitRename()
    {
        if (!IsRenaming) return;
        IsRenaming = false;
        var next = EditName.Trim();
        if (!string.IsNullOrEmpty(next) && !string.Equals(next, Model.Name, StringComparison.Ordinal))
            _workspace.RenameEnvironment(Model, next);
    }

    [RelayCommand]
    private void CancelRename() => IsRenaming = false;

    [RelayCommand]
    private void Duplicate() => _workspace.DuplicateEnvironment(Model);

    [RelayCommand]
    private void Delete() => _workspace.DeleteEnvironment(Model);
}

/// <summary>
/// 地址栏联想下拉候选项（同时支持 URL 历史/集合联想与 "{{" 环境变量联想）。
/// </summary>
public sealed partial class UrlSuggestionItem(
    string method,
    string url,
    string name,
    bool isVariable = false,
    int replaceStart = 0,
    int replaceLength = 0) : ObservableObject
{
    [ObservableProperty] private bool _isHighlighted;

    public string Method { get; } = method;
    public string Url { get; } = url;
    public string Name { get; } = name;
    public bool IsVariable { get; } = isVariable;
    public int ReplaceStart { get; } = replaceStart;
    public int ReplaceLength { get; } = replaceLength;
    public bool HasPreview => IsVariable && !string.IsNullOrEmpty(Name);
    public bool IsGet => !IsVariable && Method is "GET" or "HEAD" or "OPTIONS";
    public bool IsPost => !IsVariable && Method == "POST";
    public bool IsDelete => !IsVariable && Method == "DELETE";
    public bool IsSpecial => IsVariable || (!IsGet && !IsPost && !IsDelete);

    public static UrlSuggestionItem ForVariable(string scopeTag, string varName, string previewValue, int replaceStart, int replaceLength) =>
        new(scopeTag, $"{{{{{varName}}}}}", previewValue, isVariable: true, replaceStart, replaceLength);
}

/// <summary>
/// 侧边栏历史记录单条视图项：展示 Method 与实际请求 URL，支持点击重放、单条删除与清空历史。
/// </summary>
public sealed partial class HistoryRow(MainWindowViewModel workspace, HistoryEntry entry) : ObservableObject
{
    public HistoryEntry Entry { get; } = entry;
    public string Method => string.IsNullOrWhiteSpace(Entry.Request.Method) ? "GET" : Entry.Request.Method;
    public string Url => Entry.Request.Url ?? string.Empty;
    public string Name => Entry.Request.Name ?? string.Empty;
    public string DisplayTitle => string.IsNullOrWhiteSpace(Url) ? Name : Url;
    public string Badge => Method switch { "DELETE" => "DEL", "OPTIONS" => "OPT", "CONNECT" => "CON", _ => Method };
    public bool IsGet => Method is "GET" or "HEAD" or "OPTIONS";
    public bool IsPost => Method == "POST";
    public bool IsDelete => Method == "DELETE";
    public bool IsSpecial => !IsGet && !IsPost && !IsDelete;
    public string Tooltip
    {
        get
        {
            var status = Entry.StatusCode > 0 ? $" · {Entry.StatusCode}" : string.Empty;
            var time = Entry.ExecutedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            return $"{Method} {Url}{status}\n{time}";
        }
    }

    [RelayCommand] private void Open() => workspace.OpenHistoryEntry(this);
    [RelayCommand] private void Delete() => workspace.DeleteHistoryEntry(this);
    [RelayCommand] private void ClearAll() => workspace.ClearHistory();
}
