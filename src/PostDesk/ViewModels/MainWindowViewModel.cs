using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.CodeGen;
using PostDesk.Core.Exporters;
using PostDesk.Core.Importers;
using PostDesk.Core.Models;
using PostDesk.Core.Storage;
using PostDesk.Core.Variables;
using PostDesk.Helpers;
using PostDesk.Protocols;
using PostDesk.Protocols.Runner;

namespace PostDesk.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly List<NavigationRow> _logistics = [];
    private readonly List<NavigationRow> _personal = [];
    private readonly List<RequestTabViewModel> _requests = [];
    private readonly List<ApiCollection> _importedCollections = [];
    private readonly List<KeyValueItem> _globals = [];
    private readonly List<ConsoleRow> _logs = [];
    private readonly Func<RequestDefinition, Task<HttpResponseSnapshot>>? _sendRequest;
    private readonly RequestExecutionPipeline _pipeline = new();
    private readonly PostDeskStore? _store;

    [ObservableProperty] private RequestTabViewModel? _activeTab;
    [ObservableProperty] private VariableEnvironment? _selectedEnvironment;
    [ObservableProperty] private bool _isSidebarOpen = true;
    [ObservableProperty] private bool _isSideBySide;
    [ObservableProperty] private bool _isConsoleOpen;
    [ObservableProperty] private bool _isSearchOpen;
    [ObservableProperty] private bool _isEnvironmentOpen;
    [ObservableProperty] private bool _isPersonalWorkspace;
    [ObservableProperty] private bool _copiedSnippet;
    [ObservableProperty] private bool _snippetRedirects = true;
    [ObservableProperty] private bool _snippetLongFlags = true;
    [ObservableProperty] private bool _snippetPlaceholders;
    [ObservableProperty] private string _sidebarFilter = string.Empty;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _utility = string.Empty;
    [ObservableProperty] private int _snippetIndent = 2;
    [ObservableProperty] private CodeGenTarget _snippetTarget = CodeGeneratorRegistry.Targets[0];
    [ObservableProperty] private string _snippet = string.Empty;

    public MainWindowViewModel(UiLocalization? language = null, Func<RequestDefinition, Task<HttpResponseSnapshot>>? sendRequest = null)
    {
        _sendRequest = sendRequest;
        Language = language ?? new UiLocalization();
        Preferences = new SettingsWindowViewModel(this);
        Activity = ChoiceGroup.From(Language, "Collections", "Environments", "History", "Protocols");
        Activity.Changed += () =>
        {
            RefreshCollection();
            OnPropertyChanged(nameof(ActivityTitle));
            OnPropertyChanged(nameof(ShowCollections));
            OnPropertyChanged(nameof(ShowEnvironments));
            OnPropertyChanged(nameof(ShowHistory));
            OnPropertyChanged(nameof(ShowProtocols));
            OnPropertyChanged(nameof(SidebarWatermark));
        };
        ConsoleLevels = new(Language, ("All", "All Levels"), ("SCRIPT", "Script"), ("HTTP", "HTTP"), ("TEST", "Test"), ("ERROR", "Error"));
        ConsoleLevels.Changed += RefreshConsole;
        Environments.Add(new VariableEnvironment { Name = "CMA Sandbox", Values =
        [DemoRequests.Item("baseUrl", "https://api.example.test"), DemoRequests.Item("correlationId", "pd-sandbox-8142"),
            new KeyValueItem { Key = "accessToken", Value = "sandbox-demo", Type = "secret" }] });
        Environments.Add(new VariableEnvironment { Name = "CMA Production", Values = [DemoRequests.Item("baseUrl", "https://api.example.test")] });
        Environments.Add(new VariableEnvironment { Name = "No Environment" });
        SelectedEnvironment = Environments[0];
        try
        {
            var dbPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "PostDesk", "postdesk.db");
            _store = new PostDeskStore(dbPath);
            LoadPersistedWorkspace();
        }
        catch
        {
            _store = null;
        }
        AddDemoContent();
        AddLog("SCRIPT", "Before request  ·  Using cached OAuth token", "14:28:31.008");
        AddLog("HTTP", "POST /instantquote/v1/quotes  →  200 OK  ·  184 ms", "14:28:31.192");
        AddLog("TEST", "2 passed  ·  Status is 200  ·  Quote reference is present", "14:28:31.195");
        Language.Changed += Translate;
    }

    public UiLocalization Language { get; }
    public SettingsWindowViewModel Preferences { get; }
    public ObservableCollection<RequestTabViewModel> Tabs { get; } = [];
    public ObservableCollection<RequestTabViewModel> SearchResults { get; } = [];
    public ObservableCollection<RequestTabViewModel> History { get; } = [];
    public ObservableCollection<NavigationRow> VisibleNavigation { get; } = [];
    public ObservableCollection<VariableEnvironment> Environments { get; } = [];
    public ObservableCollection<ConsoleRow> ConsoleRows { get; } = [];
    public ChoiceGroup Activity { get; }
    public ChoiceGroup ConsoleLevels { get; }
    public IReadOnlyList<CodeGenTarget> SnippetTargets => CodeGeneratorRegistry.Targets;
    public int[] IndentOptions { get; } = [2, 4, 8];
    public bool ButtonsOnLeft => DesktopWindowChrome.ButtonsOnLeft;
    public string SearchShortcut => OperatingSystem.IsMacOS() ? "⌘K" : "Ctrl K";
    public string LocalLabel => OperatingSystem.IsMacOS() ? Language.Text("OnThisMac", "On this Mac") : Language.Text("LocalWorkspace", "Local workspace");
    public string WorkspaceLabel => IsPersonalWorkspace ? Language.Text("PersonalWorkspace", "Personal Workspace") : Language.Text("LogisticsWorkspace", "Logistics Workspace");
    public string ActivityTitle => Activity.Selected.Label;
    public string SidebarWatermark => ShowCollections ? Language.Text("FilterCollections", "Filter collections") : Language.Text("FilterWorkspace", "Filter workspace");
    public bool ShowCollections => Activity.Value == "Collections";
    public bool ShowEnvironments => Activity.Value == "Environments";
    public bool ShowHistory => Activity.Value == "History";
    public bool ShowProtocols => Activity.Value == "Protocols";
    public bool ShowSnippet => Utility == "Code";
    public bool ShowDocs => Utility == "Docs";
    public bool ShowInfo => Utility == "Info";
    public bool HasUtility => Utility.Length != 0;
    public bool HasActiveTab => ActiveTab is not null;
    public bool HasProtocolTab => ActiveTab is { IsHttp: false };
    public IEnumerable<RequestTabViewModel> VisibleHistory => SidebarFilter.Length == 0 ? History : History.Where(tab => Matches(tab.Name));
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
    public string ConsoleLabel => _logs.Count > 0 ? $"{Language.Text("Console", "Console")} ({_logs.Count})" : Language.Text("Console", "Console");
    public string CopyLabel => CopiedSnippet ? Language.Text("Copied", "Copied") : Language.Text("Copy", "Copy");
    public string SnippetSyntax => SnippetTarget.Language;
    public string? EnvironmentName => SelectedEnvironment?.Name == "No Environment" ? Language.Text("NoEnvironment", "No Environment") : SelectedEnvironment?.Name;
    public IReadOnlyList<KeyValueRow> EnvironmentValues => SelectedEnvironment?.Values
        .Select(item => new KeyValueRow(item.Type is "secret" ? DemoRequests.Item(item.Key, "••••••••") : item)).ToArray() ?? [];
    public event Action? SettingsRequested;
    public event Action<ImportViewModel>? ImportRequested;
    public Func<string, Task>? ClipboardWriter { get; set; }
    public Func<Task<string?>>? BinaryFilePicker { get; set; }
    public Func<string, Task>? ExportWriter { get; set; }
    public Action<string>? FolderOpener { get; set; }

    private void AddDemoContent()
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
        _logistics.Add(new NavigationRow(this, "CMA CGM APIs", 0, null, true,
            Folder("OAuth Token", false, Entry(token)),
            Folder("Pricing", true, new NavigationRow(this, "SpotOn · Instant Quote", 2, null, true, Entry(quote, 3), Entry(retrieve, 3))),
            Folder("Booking", false, Entry(booking)), Folder("Shipment Release", false, Entry(release)),
            Folder("Visibility", true, Entry(track)), Folder("Allocation", false, Entry(allocations)),
            Folder("Schedules", true, Entry(search)), Folder("Referential", false, Entry(ports))));
        quote.IsDirty = true;
        _requests.Insert(0, quote);
        Tabs.Add(search);
        Tabs.Add(quote);
        if (ButtonsOnLeft) Tabs.Add(track);
        History.Add(quote);
        History.Add(track);
        History.Add(search);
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
        if (ActiveTab is { } old) old.IsActive = false;
        if (!Tabs.Contains(tab)) Tabs.Add(tab);
        tab.IsActive = true;
        ActiveTab = tab;
        IsSearchOpen = false;
        RefreshCollection();
    }

    public void Close(RequestTabViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0) return;
        Tabs.RemoveAt(index);
        tab.IsActive = false;
        if (!ReferenceEquals(ActiveTab, tab)) return;
        if (Tabs.Count > 0) Activate(Tabs[Math.Min(index, Tabs.Count - 1)]);
        else { ActiveTab = null; RefreshCollection(); }
    }

    internal void RefreshCollection()
    {
        VisibleNavigation.Clear();
        var roots = IsPersonalWorkspace ? _personal : _logistics;
        foreach (var root in roots) AddVisible(root, false);

        void AddVisible(NavigationRow row, bool parentMatches)
        {
            var matches = parentMatches || row.Title.Contains(SidebarFilter, StringComparison.OrdinalIgnoreCase);
            if (!matches && !row.Children.Any(ContainsFilter)) return;
            row.IsActive = row.Request is not null && ReferenceEquals(row.Request, ActiveTab);
            VisibleNavigation.Add(row);
            if (row.IsExpanded || SidebarFilter.Length > 0)
                foreach (var child in row.Children) AddVisible(child, matches);
        }

        bool ContainsFilter(NavigationRow row) => row.Title.Contains(SidebarFilter, StringComparison.OrdinalIgnoreCase) || row.Children.Any(ContainsFilter);
    }

    internal void RequestEdited(RequestTabViewModel request)
    {
        if (ReferenceEquals(request, ActiveTab)) UpdateSnippet();
    }

    internal async Task SendAsync(RequestTabViewModel request)
    {
        if (request.IsSending || string.IsNullOrWhiteSpace(request.Url)) return;
        request.IsSending = true;
        try
        {
            var definition = request.Snapshot();
            var response = _sendRequest is not null
                ? await _sendRequest(definition)
                : await _pipeline.ExecuteHttpAsync(
                    definition,
                    request.OwnerCollection,
                    request.FolderChain,
                    SelectedEnvironment?.Name == "No Environment" ? null : SelectedEnvironment,
                    _globals);

            request.Response = response;
            OnPropertyChanged(nameof(EnvironmentValues));
            History.Remove(request);
            History.Insert(0, request);
            AddLog("HTTP", $"{definition.Method} {definition.Url}  →  {request.ResponseStatus}");
            foreach (var log in response.ConsoleLogs)
                AddLog(log.Level.ToUpperInvariant(), log.Message, log.Timestamp.ToString("HH:mm:ss.fff"));
            if (response.TestResults.Count > 0)
                AddLog("TEST", $"{response.TestResults.Count(result => result.Passed)}/{response.TestResults.Count} passed");

            if (request.OwnerCollection is not null)
                _store?.SaveCollection(request.OwnerCollection);
            if (SelectedEnvironment is not null && SelectedEnvironment.Name != "No Environment")
                _store?.SaveEnvironment(SelectedEnvironment);
            _store?.SaveGlobals(_globals);
        }
        finally { request.IsSending = false; }
    }

    internal void NotifyProxy() => OnPropertyChanged(nameof(ProxyLabel));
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
        (IsPersonalWorkspace ? _personal : _logistics).Add(new NavigationRow(this, request.Name, 0, tab));
        Activate(tab);
    }

    private void LoadPersistedWorkspace()
    {
        if (_store is null) return;
        var savedGlobals = _store.LoadGlobals();
        if (savedGlobals.Count > 0) _globals.AddRange(savedGlobals);

        foreach (var env in _store.LoadEnvironments())
        {
            if (Environments.All(e => e.Id != env.Id && !string.Equals(e.Name, env.Name, StringComparison.OrdinalIgnoreCase)))
                Environments.Insert(Math.Max(0, Environments.Count - 1), env);
        }

        foreach (var collection in _store.LoadCollections())
        {
            _importedCollections.Add(collection);
            _logistics.Add(BuildCollectionNavigation(collection));
        }
    }

    internal void AddImported(PostmanImportResult imported)
    {
        foreach (var environment in imported.Environments)
        {
            Environments.Insert(Math.Max(0, Environments.Count - 1), environment);
            _store?.SaveEnvironment(environment);
        }
        if (imported.Globals.Count > 0)
        {
            _globals.AddRange(imported.Globals);
            _store?.SaveGlobals(_globals);
        }
        var roots = IsPersonalWorkspace ? _personal : _logistics;
        foreach (var collection in imported.Collections)
        {
            _importedCollections.Add(collection);
            _store?.SaveCollection(collection);
            roots.Add(BuildCollectionNavigation(collection));
        }
        RefreshCollection();
    }

    private NavigationRow BuildCollectionNavigation(ApiCollection collection)
    {
        return new NavigationRow(this, collection.Name, 0, null, true,
            Children(collection.Folders, collection.Requests, collection.Name, 1, []));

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
        var resolved = ResolvedHttpRequest.Build(request, scope, new AuthConfig { Type = AuthType.NoAuth }, !SnippetPlaceholders);
        Snippet = CodeGeneratorRegistry.Generate(SnippetTarget.Id, resolved,
            new CodeGenOptions(IndentCount: SnippetIndent, FollowRedirects: SnippetRedirects, LongFormFlags: SnippetLongFlags,
                ResolveVariables: !SnippetPlaceholders));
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
        foreach (var tab in _requests) tab.Translate();
        foreach (var property in new[] { nameof(WorkspaceLabel), nameof(ActivityTitle), nameof(SidebarWatermark), nameof(LocalLabel),
                     nameof(ConsoleLabel), nameof(ProxyLabel), nameof(CopyLabel), nameof(EnvironmentName) }) OnPropertyChanged(property);
    }

    partial void OnSidebarFilterChanged(string value)
    {
        RefreshCollection();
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
    partial void OnActiveTabChanged(RequestTabViewModel? value) { OnPropertyChanged(nameof(HasActiveTab)); OnPropertyChanged(nameof(HasProtocolTab)); UpdateSnippet(); }
    partial void OnSelectedEnvironmentChanged(VariableEnvironment? value)
    {
        OnPropertyChanged(nameof(EnvironmentValues));
        OnPropertyChanged(nameof(EnvironmentName));
        UpdateSnippet();
    }
    partial void OnIsSideBySideChanged(bool value) => Preferences.Layout.Set(value ? "Side by side" : "Stacked");
    partial void OnCopiedSnippetChanged(bool value) => OnPropertyChanged(nameof(CopyLabel));
    partial void OnSnippetIndentChanged(int value) => UpdateSnippet();
    partial void OnSnippetTargetChanged(CodeGenTarget value) { OnPropertyChanged(nameof(SnippetSyntax)); UpdateSnippet(); }
    partial void OnSnippetRedirectsChanged(bool value) => UpdateSnippet();
    partial void OnSnippetLongFlagsChanged(bool value) => UpdateSnippet();
    partial void OnSnippetPlaceholdersChanged(bool value) => UpdateSnippet();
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
    [RelayCommand] private void SelectWorkspace(string id) { IsPersonalWorkspace = id == "Personal"; OnPropertyChanged(nameof(WorkspaceLabel)); RefreshCollection(); }
    [RelayCommand] private void SelectActivity(string id) { Activity.Set(id); SidebarFilter = string.Empty; IsSidebarOpen = true; OnPropertyChanged(nameof(SidebarWatermark)); }
    [RelayCommand] private void SetEnvironment(VariableEnvironment environment) => SelectedEnvironment = environment;
    [RelayCommand] private void SelectEnvironment(VariableEnvironment environment) { SelectedEnvironment = environment; IsEnvironmentOpen = true; }
    [RelayCommand] private void OpenSettings() => SettingsRequested?.Invoke();
    [RelayCommand] private void OpenImport() => ImportRequested?.Invoke(new ImportViewModel(this));
    [RelayCommand] private void OpenSearch() { IsSearchOpen = true; SearchText = string.Empty; OnSearchTextChanged(string.Empty); }
    [RelayCommand] private void CloseSearch() => IsSearchOpen = false;
    [RelayCommand] private void OpenCookies() => ActiveTab?.ResponseTabs.Set("Cookies");
    [RelayCommand] private void CloseActive() { if (ActiveTab is { } tab) Close(tab); }
    [RelayCommand] private void SaveActive() => ActiveTab?.SaveCommand.Execute(null);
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
            SelectedEnvironment?.Name == "No Environment" ? null : SelectedEnvironment,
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

    [RelayCommand]
    private async Task CopySnippetAsync()
    {
        if (string.IsNullOrEmpty(Snippet)) return;
        await CopyTextAsync(Snippet);
        CopiedSnippet = true;
    }
}

public sealed record ConsoleRow(string Time, string Level, string Message);
