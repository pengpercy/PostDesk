using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.Importers;
using PostDesk.Core.Models;
using PostDesk.Core.Variables;
using PostDesk.Helpers;
using PostDesk.Protocols.Http;

namespace PostDesk.ViewModels;

public sealed partial class RequestTabViewModel : ObservableObject
{
    private readonly MainWindowViewModel _workspace;
    private readonly RequestDefinition _definition;
    private readonly UiLocalization _language;
    private readonly Dictionary<string, List<KeyValueItem>> _advancedParameters = new(StringComparer.Ordinal);
    private string _previousAuth;
    private bool _applyingCurl;

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _url;
    [ObservableProperty] private string _method;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private string _rawBody;
    [ObservableProperty] private string _graphQLQuery;
    [ObservableProperty] private string _graphQLVariables;
    [ObservableProperty] private string _binaryFilePath;
    [ObservableProperty] private string _beforeScript;
    [ObservableProperty] private string _afterScript;
    [ObservableProperty] private string _authToken;
    [ObservableProperty] private string _authUser;
    [ObservableProperty] private string _authPassword;
    [ObservableProperty] private RawBodyLanguage _rawLanguage;
    [ObservableProperty] private string _apiKeyName;
    [ObservableProperty] private string _apiKeyLocation = "header";
    [ObservableProperty] private bool _followRedirects;
    [ObservableProperty] private bool _verifySsl;
    [ObservableProperty] private bool _encodeUrl;
    [ObservableProperty] private int _timeout;
    [ObservableProperty] private string _httpVersion;
    [ObservableProperty] private HttpResponseSnapshot? _response;
    [ObservableProperty] private string _responseSearchText = string.Empty;
    [ObservableProperty] private bool _isResponseSearchOpen;
    [ObservableProperty] private bool _isSending;

    public RequestTabViewModel(MainWindowViewModel workspace, RequestDefinition definition, string breadcrumb,
        HttpResponseSnapshot? response = null, ApiCollection? ownerCollection = null, IReadOnlyList<CollectionFolder>? folderChain = null)
    {
        _workspace = workspace;
        _language = workspace.Language;
        _definition = definition;
        OwnerCollection = ownerCollection;
        FolderChain = folderChain;
        _name = definition.Name;
        _url = definition.Url;
        _method = definition.Method;
        Breadcrumb = breadcrumb;
        _rawBody = definition.Body.Raw;
        _rawLanguage = definition.Body.Mode == BodyMode.Raw ? definition.Body.RawLanguage : RawBodyLanguage.Json;
        _graphQLQuery = definition.Body.GraphQLQuery;
        _graphQLVariables = definition.Body.GraphQLVariables;
        _binaryFilePath = definition.Body.BinaryFilePath ?? string.Empty;
        _beforeScript = definition.Scripts.PreRequest;
        _afterScript = definition.Scripts.PostResponse;
        _authToken = AuthParameter("token", AuthParameter("accessToken", AuthParameter("value", "")));
        _authUser = AuthParameter("username", "");
        _authPassword = AuthParameter("password", "");
        _apiKeyName = AuthParameter("key", "X-API-Key");
        _apiKeyLocation = AuthParameter("in", "header");
        _followRedirects = definition.Settings.FollowRedirects;
        _verifySsl = definition.Settings.VerifySsl;
        _encodeUrl = definition.Settings.EncodeUrlAutomatically;
        _timeout = definition.Settings.TimeoutMs;
        _httpVersion = definition.Settings.HttpVersion;
        _response = response;

        Params = Editor("QueryParameters", "Query Parameters", "AddParameter", "Add parameter", definition.QueryParams);
        Headers = Editor("RequestHeaders", "Request Headers", "AddHeader", "Add header", definition.Headers);
        Headers.Changed += () => OnPropertyChanged(nameof(HeaderCount));
        _previousAuth = definition.Auth.Type.ToString();
        _advancedParameters[_previousAuth] = definition.Auth.Parameters;
        AdvancedAuth = Editor("Auth", "Auth", "AddVariable", "Add variable", definition.Auth.Parameters);
        PathVariables = Editor("PathVariables", "Path Variables", "AddVariable", "Add variable", definition.PathVariables);
        FormData = Editor("FormData", "Form Data", "AddParameter", "Add parameter", definition.Body.FormData);
        UrlEncoded = Editor("FormData", "Form Data", "AddParameter", "Add parameter", definition.Body.UrlEncoded);
        RequestTabs = ChoiceGroup.From(_language, "Params", "Auth", "Headers", "Body", "Scripts", "Settings");
        ResponseTabs = new(_language, ("Body", "Body"), ("Cookies", "Cookies"),
            ("Headers", "Response Headers"), ("Test Results", "Test Results"));
        ResponseModes = ChoiceGroup.From(_language, "Pretty", "Raw", "Preview");
        ScriptStages = ChoiceGroup.From(_language, "Before request", "After response");
        BodyModes = new(_language, ("None", "None"), ("FormData", "Form Data"), ("UrlEncoded", "x-www-form-urlencoded"),
            ("Raw", "Raw JSON"), ("Binary", "Binary"), ("GraphQL", "GraphQL"));
        BodyModes.Set(definition.Body.Mode.ToString());
        AuthTypes = new(_language, ("Inherit", "Inherit auth from parent"), ("NoAuth", "No authentication"),
            ("ApiKey", "API Key"), ("Bearer", "Bearer Token"), ("Basic", "Basic Auth"), ("OAuth2", "OAuth 2.0"),
            ("Digest", "Digest Auth"), ("OAuth1", "OAuth 1.0"), ("AwsSigV4", "AWS Signature"), ("Hawk", "Hawk"),
            ("Ntlm", "NTLM"), ("JwtBearer", "JWT Bearer"), ("AkamaiEdgeGrid", "Akamai EdgeGrid"));
        AuthTypes.Set(definition.Auth.Type.ToString());
        RequestTabs.Changed += NotifyPanes;
        ResponseTabs.Changed += NotifyPanes;
        ResponseModes.Changed += NotifyPanes;
        ScriptStages.Changed += NotifyPanes;
        BodyModes.Changed += () => { NotifyPanes(); Touch(); };
        AuthTypes.Changed += UpdateAuthentication;
        Protocol = new ProtocolViewModel(_language, definition.Protocol, () => Url, () => VerifySsl);
        SyncPathVariables();
    }

    public string Breadcrumb { get; }
    public ApiCollection? OwnerCollection { get; }
    public IReadOnlyList<CollectionFolder>? FolderChain { get; }
    public RequestProtocol Kind => _definition.Protocol;
    public bool IsHttp => Kind is RequestProtocol.Http or RequestProtocol.GraphQL or RequestProtocol.Soap;
    public string Badge => Kind switch
    {
        RequestProtocol.Grpc => "gRPC",
        RequestProtocol.WebSocket => "WS",
        RequestProtocol.SocketIO => "SIO",
        RequestProtocol.Sse => "SSE",
        RequestProtocol.Mqtt => "MQTT",
        RequestProtocol.GraphQL => "GQL",
        RequestProtocol.Soap => "SOAP",
        RequestProtocol.Kafka => "KAFKA",
        RequestProtocol.Mcp => "MCP",
        _ => Method
    };
    public bool IsGet => Badge is "GET" or "HEAD" or "OPTIONS";
    public bool IsPost => Badge == "POST";
    public bool IsDelete => Badge == "DELETE";
    public bool IsSpecial => !IsGet && !IsPost && !IsDelete;
    public IReadOnlyList<string> HttpVersions { get; } = ["auto", "1.1", "2", "3"];
    public IReadOnlyList<string> KeyLocations { get; } = ["header", "query"];
    public KeyValueEditorViewModel Params { get; }
    public KeyValueEditorViewModel Headers { get; }
    public KeyValueEditorViewModel PathVariables { get; }
    public KeyValueEditorViewModel FormData { get; }
    public KeyValueEditorViewModel UrlEncoded { get; }
    public KeyValueEditorViewModel AdvancedAuth { get; }
    public IReadOnlyList<RawBodyLanguage> RawLanguages { get; } = Enum.GetValues<RawBodyLanguage>();
    public ChoiceGroup RequestTabs { get; }
    public ChoiceGroup ResponseTabs { get; }
    public ChoiceGroup ResponseModes { get; }
    public ChoiceGroup ScriptStages { get; }
    public ChoiceGroup BodyModes { get; }
    public ChoiceGroup AuthTypes { get; }
    public ProtocolViewModel Protocol { get; }

    public bool ShowParams => RequestTabs.Value == "Params";
    public bool ShowAuth => RequestTabs.Value == "Auth";
    public bool ShowHeaders => RequestTabs.Value == "Headers";
    public bool ShowBody => RequestTabs.Value == "Body";
    public bool ShowScripts => RequestTabs.Value == "Scripts";
    public bool ShowSettings => RequestTabs.Value == "Settings";
    public bool ShowNoBody => BodyModes.Value == "None";
    public bool ShowFormData => BodyModes.Value == "FormData";
    public bool ShowUrlEncoded => BodyModes.Value == "UrlEncoded";
    public bool ShowRaw => BodyModes.Value == "Raw";
    public bool ShowBinary => BodyModes.Value == "Binary";
    public bool ShowGraphQL => BodyModes.Value == "GraphQL";
    public bool ShowBefore => ScriptStages.Value == "Before request";
    public bool ShowAfter => !ShowBefore;
    public bool ShowAuthToken => AuthTypes.Value is "Bearer" or "OAuth2" or "ApiKey";
    public bool ShowAuthCredentials => AuthTypes.Value is "Basic" or "Digest" or "Ntlm";
    public bool ShowAdvancedAuth => IsAdvancedAuth(AuthTypes.Value);
    public int HeaderCount => Headers.GetItems().Count(item => item.Enabled && !string.IsNullOrEmpty(item.Key));
    public bool ShowAuthInheritance => AuthTypes.Value == "Inherit";
    public bool ShowNoAuth => AuthTypes.Value == "NoAuth";
    public bool ShowApiKey => AuthTypes.Value == "ApiKey";
    public bool HasResponse => Response is not null;
    public bool HasResponseError => Response is { StatusCode: >= 400 } or { ErrorMessage: not null };
    public bool ShowResponseBody => ResponseTabs.Value == "Body";
    public bool ShowCookies => ResponseTabs.Value == "Cookies";
    public bool ShowResponseHeaders => ResponseTabs.Value == "Headers";
    public bool ShowTests => ResponseTabs.Value == "Test Results";
    public bool PrettyResponse => ResponseModes.Value == "Pretty";
    public bool RawResponse => ResponseModes.Value == "Raw";
    public bool PreviewResponse => ResponseModes.Value == "Preview";
    private const int MaxPrettyDisplayChars = 512 * 1024;

    public string ResponseText
    {
        get
        {
            if (Response is null) return string.Empty;
            var body = Response.BodyText;
            if (body.Length > MaxPrettyDisplayChars)
            {
                return $"/* Response is {Response.BodyBytes / 1024d:0.1} KB — showing first 512 KB preview to keep UI responsive. Use Copy to export full body. */\n"
                       + body[..MaxPrettyDisplayChars];
            }
            return Response.ContentType.Contains("json", StringComparison.OrdinalIgnoreCase)
                ? HttpRequestExecutor.TryPrettyFormatJson(body)
                : body;
        }
    }

    public string ResponseRawText => Response?.BodyText ?? string.Empty;
    public string ResponseFormat => Response?.ContentType.Contains("json", StringComparison.OrdinalIgnoreCase) == true ? "JSON" : "Text";
    public string ResponseStatus => Response is { } response
        ? response.ErrorMessage ?? string.Create(CultureInfo.InvariantCulture,
            $"{response.StatusCode} {response.ReasonPhrase} · {response.Timing.TotalMs:0} ms · {response.BodyBytes / 1024d:0.0} KB")
        : string.Empty;
    public string ResponseVersion => Response is { } response ? $"HTTP/{response.HttpVersion}" : string.Empty;

    public RequestDefinition Snapshot()
    {
        var authType = Enum.Parse<AuthType>(AuthTypes.Value);
        var authParameters = authType switch
        {
            AuthType.ApiKey => new List<KeyValueItem> { DemoRequests.Item("key", ApiKeyName), DemoRequests.Item("value", AuthToken), DemoRequests.Item("in", ApiKeyLocation) },
            AuthType.Bearer or AuthType.OAuth2 => [DemoRequests.Item("token", AuthToken)],
            AuthType.Basic or AuthType.Digest or AuthType.Ntlm => [DemoRequests.Item("username", AuthUser), DemoRequests.Item("password", AuthPassword)],
            AuthType.Inherit or AuthType.NoAuth => [],
            _ => AdvancedAuth.GetItems()
        };
        if (!ShowAdvancedAuth && authType == _definition.Auth.Type)
        {
            var editedKeys = authParameters.Select(item => item.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            authParameters.AddRange(_definition.Auth.Parameters.Where(item => !editedKeys.Contains(item.Key)));
        }
        return new RequestDefinition
        {
            Id = _definition.Id, Name = Name, Description = _definition.Description, Protocol = Kind, Method = Method, Url = Url,
            QueryParams = Params.GetItems(), Headers = Headers.GetItems(), PathVariables = PathVariables.GetItems(),
            Body = new RequestBodyConfig
            {
                Mode = Enum.Parse<BodyMode>(BodyModes.Value), RawLanguage = RawLanguage,
                Raw = RawBody, GraphQLQuery = GraphQLQuery, GraphQLVariables = GraphQLVariables,
                BinaryFilePath = BinaryFilePath, FormData = FormData.GetItems(), UrlEncoded = UrlEncoded.GetItems()
            },
            Auth = new AuthConfig { Type = authType, Parameters = authParameters },
            Scripts = new ScriptBlock { PreRequest = BeforeScript, PostResponse = AfterScript },
            Settings = new RequestSettings { FollowRedirects = FollowRedirects, VerifySsl = VerifySsl,
                EncodeUrlAutomatically = EncodeUrl, TimeoutMs = Timeout, HttpVersion = HttpVersion,
                MaxRedirects = _definition.Settings.MaxRedirects }
        };
    }

    private void UpdateAuthentication()
    {
        if (IsAdvancedAuth(_previousAuth)) _advancedParameters[_previousAuth] = AdvancedAuth.GetItems();
        _previousAuth = AuthTypes.Value;
        if (ShowAdvancedAuth)
        {
            if (!_advancedParameters.TryGetValue(_previousAuth, out var items))
            {
                string[] fields = _previousAuth switch
                {
                    "AwsSigV4" => ["accessKey", "secretKey", "region", "service", "sessionToken"],
                    "JwtBearer" => ["secret", "payload", "algorithm", "headerPrefix"],
                    "OAuth1" => ["consumerKey", "consumerSecret", "token", "tokenSecret"],
                    "Hawk" => ["authId", "authKey", "algorithm"],
                    "AkamaiEdgeGrid" => ["clientToken", "clientSecret", "accessToken"],
                    _ => []
                };
                items = fields.Select(field => DemoRequests.Item(field, string.Empty)).ToList();
            }
            AdvancedAuth.Load(items);
        }
        NotifyPanes();
        Touch();
    }

    private static bool IsAdvancedAuth(string type) => type is "OAuth1" or "AwsSigV4" or "Hawk" or "JwtBearer" or "AkamaiEdgeGrid";

    private string AuthParameter(string key, string fallback) =>
        _definition.Auth.Parameters.FirstOrDefault(item => item.Key == key)?.Value ?? fallback;

    private KeyValueEditorViewModel Editor(string key, string label, string addKey, string add, IEnumerable<KeyValueItem> items)
    {
        var editor = new KeyValueEditorViewModel(_language, key, label, addKey, add, items);
        editor.Changed += Touch;
        return editor;
    }

    private void SyncPathVariables()
    {
        var names = BulkEditParser.ExtractPathVariableNames(Url);
        var existing = PathVariables.GetItems();
        foreach (var name in names.Where(name => existing.All(item => item.Key != name)))
            existing.Add(DemoRequests.Item(name, string.Empty));
        if (names.Count > 0) PathVariables.Load(existing);
    }

    private void Touch()
    {
        IsDirty = true;
        _workspace.RequestEdited(this);
    }

    partial void OnUrlChanged(string value)
    {
        if (!_applyingCurl && CurlImporter.LooksLikeCurl(value))
        {
            try
            {
                var parsed = CurlImporter.Parse(value);
                ApplyParsedCurl(parsed);
                return;
            }
            catch (FormatException)
            {
                // Ignore malformed partial paste while typing
            }
        }
        SyncPathVariables();
        Touch();
    }

    private void ApplyParsedCurl(RequestDefinition parsed)
    {
        _applyingCurl = true;
        try
        {
            Method = parsed.Method;
            Url = parsed.Url;
            Params.Load(parsed.QueryParams);
            Headers.Load(parsed.Headers);
            PathVariables.Load(parsed.PathVariables);
            BodyModes.Set(parsed.Body.Mode.ToString());
            RawLanguage = parsed.Body.RawLanguage;
            RawBody = parsed.Body.Raw;
            FormData.Load(parsed.Body.FormData);
            UrlEncoded.Load(parsed.Body.UrlEncoded);
            if (parsed.Auth.Type != AuthType.Inherit)
            {
                AuthTypes.Set(parsed.Auth.Type.ToString());
                AuthUser = parsed.Auth.Parameters.FirstOrDefault(p => p.Key == "username")?.Value ?? AuthUser;
                AuthPassword = parsed.Auth.Parameters.FirstOrDefault(p => p.Key == "password")?.Value ?? AuthPassword;
            }
        }
        finally
        {
            _applyingCurl = false;
        }
        Touch();
    }
    partial void OnMethodChanged(string value)
    {
        OnPropertyChanged(nameof(Badge));
        OnPropertyChanged(nameof(IsGet));
        OnPropertyChanged(nameof(IsPost));
        OnPropertyChanged(nameof(IsDelete));
        OnPropertyChanged(nameof(IsSpecial));
        Touch();
    }
    partial void OnNameChanged(string value) => Touch();
    partial void OnRawLanguageChanged(RawBodyLanguage value) => Touch();
    partial void OnRawBodyChanged(string value) => Touch();
    partial void OnGraphQLQueryChanged(string value) => Touch();
    partial void OnGraphQLVariablesChanged(string value) => Touch();
    partial void OnBinaryFilePathChanged(string value) => Touch();
    partial void OnBeforeScriptChanged(string value) => Touch();
    partial void OnAfterScriptChanged(string value) => Touch();
    partial void OnAuthTokenChanged(string value) => Touch();
    partial void OnAuthUserChanged(string value) => Touch();
    partial void OnAuthPasswordChanged(string value) => Touch();
    partial void OnApiKeyNameChanged(string value) => Touch();
    partial void OnApiKeyLocationChanged(string value) => Touch();
    partial void OnFollowRedirectsChanged(bool value) => Touch();
    partial void OnVerifySslChanged(bool value) => Touch();
    partial void OnEncodeUrlChanged(bool value) => Touch();
    partial void OnTimeoutChanged(int value) => Touch();
    partial void OnHttpVersionChanged(string value) => Touch();

    partial void OnResponseChanged(HttpResponseSnapshot? value)
    {
        foreach (var property in new[] { nameof(HasResponse), nameof(HasResponseError), nameof(ResponseText), nameof(ResponseRawText),
                     nameof(ResponseStatus), nameof(ResponseFormat), nameof(ResponseVersion), nameof(TestCount) }) OnPropertyChanged(property);
    }

    private void NotifyPanes()
    {
        foreach (var property in new[] { nameof(ShowParams), nameof(ShowAuth), nameof(ShowHeaders), nameof(ShowBody), nameof(ShowScripts),
                     nameof(ShowSettings), nameof(ShowNoBody), nameof(ShowFormData), nameof(ShowUrlEncoded), nameof(ShowRaw), nameof(ShowBinary),
                     nameof(ShowGraphQL), nameof(ShowAuthInheritance), nameof(ShowNoAuth), nameof(ShowBefore), nameof(ShowAfter), nameof(ShowAuthToken), nameof(ShowAuthCredentials), nameof(ShowApiKey), nameof(ShowAdvancedAuth),
                     nameof(ShowResponseBody), nameof(ShowCookies), nameof(ShowResponseHeaders), nameof(ShowTests), nameof(PrettyResponse),
                     nameof(RawResponse), nameof(PreviewResponse) }) OnPropertyChanged(property);
    }

    internal void Translate()
    {
        foreach (var group in new[] { RequestTabs, ResponseTabs, ResponseModes, ScriptStages, BodyModes, AuthTypes }) group.Translate();
        foreach (var editor in new[] { Params, Headers, PathVariables, FormData, UrlEncoded, AdvancedAuth }) editor.Translate();
        Protocol.Translate();
    }

    public SettingsWindowViewModel Preferences => _workspace.Preferences;
    public string TestCount => Response is { } response ? $"{response.TestResults.Count(test => test.Passed)}/{response.TestResults.Count}" : "0/0";
    [RelayCommand] private void OpenSnippet() => _workspace.ToggleUtilityCommand.Execute("Code");
    [RelayCommand] private void OpenProtocol(string protocol) => _workspace.NewProtocolCommand.Execute(protocol);
    [RelayCommand] private void Activate() => _workspace.Activate(this);
    [RelayCommand] private void Close() => _workspace.Close(this);
    [RelayCommand] private void Save() => IsDirty = false;
    [RelayCommand] private Task SendAsync() => _workspace.SendAsync(this);
    [RelayCommand] private Task CopyResponseAsync() => _workspace.CopyTextAsync(ResponseText);
    [RelayCommand] private void ToggleResponseSearch() => IsResponseSearchOpen = !IsResponseSearchOpen;
    [RelayCommand] private async Task ChooseBinaryFileAsync() => BinaryFilePath = await _workspace.PickBinaryFileAsync() ?? BinaryFilePath;
    [RelayCommand] private void SelectMethod(string method) => Method = method;
}
