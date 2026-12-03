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
    public string Id => _definition.Id;
    private readonly UiLocalization _language;
    private readonly Dictionary<string, List<KeyValueItem>> _advancedParameters = new(StringComparer.Ordinal);
    private string _previousAuth;
    private bool _applyingCurl;

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _breadcrumb;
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
    [ObservableProperty] private bool _followOriginalHttpMethod;
    [ObservableProperty] private bool _followAuthorizationHeader;
    [ObservableProperty] private bool _removeRefererHeaderOnRedirect;
    [ObservableProperty] private int _maxRedirects;
    [ObservableProperty] private bool _verifySsl;
    [ObservableProperty] private bool _encodeUrl;
    [ObservableProperty] private bool _disableCookieJar;
    [ObservableProperty] private bool _strictHttpParser;
    [ObservableProperty] private bool _useServerCipherSuite;
    [ObservableProperty] private string _disabledTlsProtocols;
    [ObservableProperty] private int _timeout;
    [ObservableProperty] private string _httpVersion;
    [ObservableProperty] private HttpResponseSnapshot? _response;
    [ObservableProperty] private Avalonia.Media.Imaging.Bitmap? _responseImage;
    [ObservableProperty] private string _responseSearchText = string.Empty;
    [ObservableProperty] private bool _isResponseSearchOpen;
    [ObservableProperty] private bool _isSending;
    [ObservableProperty] private string _sendingElapsedText = "0.0 s";
    [ObservableProperty] private bool _isResponseCopied;
    private CancellationTokenSource? _copyFeedbackCts;
    private CancellationTokenSource? _sendCts;
    private Avalonia.Threading.DispatcherTimer? _sendingTimer;
    private DateTimeOffset _sendStartedAt;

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
        _breadcrumb = breadcrumb;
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
        _followOriginalHttpMethod = definition.Settings.FollowOriginalHttpMethod;
        _followAuthorizationHeader = definition.Settings.FollowAuthorizationHeader;
        _removeRefererHeaderOnRedirect = definition.Settings.RemoveRefererHeaderOnRedirect;
        _maxRedirects = definition.Settings.MaxRedirects;
        _verifySsl = definition.Settings.VerifySsl;
        _encodeUrl = definition.Settings.EncodeUrlAutomatically;
        _disableCookieJar = definition.Settings.DisableCookieJar;
        _strictHttpParser = definition.Settings.StrictHttpParser;
        _useServerCipherSuite = definition.Settings.UseServerCipherSuite;
        _disabledTlsProtocols = definition.Settings.DisabledTlsProtocols;
        _timeout = definition.Settings.TimeoutMs;
        _httpVersion = definition.Settings.HttpVersion;
        _response = response;

        Params = Editor("QueryParameters", "Query Parameters", "AddParameter", "Add parameter", definition.QueryParams);
        Headers = Editor("RequestHeaders", "Request Headers", "AddHeader", "Add header", definition.Headers);
        Headers.KeySuggester = _workspace.SuggestHeaderKeys;
        Headers.ValueSuggester = _workspace.SuggestHeaderValues;
        Headers.Changed += OnHeadersChanged;
        Headers.Modes.Changed += OnHeadersChanged;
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
            ("Raw", "Raw"), ("Binary", "Binary"), ("GraphQL", "GraphQL"));
        BodyModes.Set(definition.Body.Mode.ToString());
        SelectDefaultRequestPane();
        SyncDefaultContentType();
        AuthTypes = new(_language, ("Inherit", "Inherit auth from parent"), ("NoAuth", "No authentication"),
            ("ApiKey", "API Key"), ("Bearer", "Bearer Token"), ("Basic", "Basic Auth"), ("OAuth2", "OAuth 2.0"),
            ("Digest", "Digest Auth"), ("OAuth1", "OAuth 1.0"), ("AwsSigV4", "AWS Signature"), ("Hawk", "Hawk"),
            ("Ntlm", "NTLM"), ("JwtBearer", "JWT Bearer"), ("AkamaiEdgeGrid", "Akamai EdgeGrid"));
        AuthTypes.Set(definition.Auth.Type.ToString());
        RequestTabs.Changed += NotifyPanes;
        ResponseTabs.Changed += NotifyPanes;
        ResponseModes.Changed += NotifyPanes;
        ScriptStages.Changed += NotifyPanes;
        BodyModes.Changed += () => { SyncDefaultContentType(); NotifyPanes(); Touch(); };
        AuthTypes.Changed += UpdateAuthentication;
        Protocol = new ProtocolViewModel(_language, definition.Protocol, () => Url, () => VerifySsl);
        SyncPathVariables();
    }

    public ApiCollection? OwnerCollection { get; internal set; }
    public IReadOnlyList<CollectionFolder>? FolderChain { get; }
    public RequestProtocol Kind => _definition.Protocol;
    public bool IsHttp => Kind is RequestProtocol.Http or RequestProtocol.GraphQL or RequestProtocol.Soap;

    private const string GeneratedContentType = "generated-content-type";
    private const string JsonContentType = "application/json";

    private static bool IsGeneratedJsonHeader(KeyValueItem item) =>
        item.Type == GeneratedContentType && item.Key == "Content-Type" && item.Value == JsonContentType
        && item.Enabled && string.IsNullOrEmpty(item.Description);

    private static bool IsExplicitContentType(KeyValueItem item) =>
        item.Key.Trim().Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && !IsGeneratedJsonHeader(item);

    private void OnHeadersChanged()
    {
        if (!Headers.IsBulk && Headers.Rows.Any(row => IsExplicitContentType(row.Item)))
        {
            foreach (var row in Headers.Rows.Where(row => IsGeneratedJsonHeader(row.Item)).ToArray())
                Headers.Rows.Remove(row);
        }
        OnPropertyChanged(nameof(HeaderCount));
    }

    private void SyncDefaultContentType()
    {
        if (!IsHttp || _applyingCurl) return;

        var headers = Headers.GetItems();
        if (ShowRaw && RawLanguage == RawBodyLanguage.Json && !headers.Any(IsExplicitContentType))
        {
            if (headers.Any(IsGeneratedJsonHeader)) return;
            headers.Add(new KeyValueItem { Key = "Content-Type", Value = JsonContentType, Type = GeneratedContentType });
        }
        else if (headers.RemoveAll(IsGeneratedJsonHeader) == 0)
        {
            return;
        }
        Headers.Load(headers);
        OnPropertyChanged(nameof(HeaderCount));
    }

    internal void SelectDefaultRequestPane()
    {
        if (!IsHttp) return;
        var method = Method.Trim().ToUpperInvariant();
        var preferBody = method switch
        {
            "POST" or "PUT" or "PATCH" => true,
            "GET" or "HEAD" or "OPTIONS" or "TRACE" or "CONNECT" => false,
            _ => BodyModes.Value != "None"
        };
        RequestTabs.Set(preferBody ? "Body" : "Params");
        // 默认进入 Body 且未指定其他类型时，定位到 Raw + JSON（符合常用 REST POST/PUT/PATCH 习惯）
        if (preferBody && BodyModes.Value == "None")
        {
            var wasDirty = IsDirty;
            BodyModes.Set("Raw");
            RawLanguage = RawBodyLanguage.Json;
            IsDirty = wasDirty;
        }
    }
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
    public IReadOnlyList<string> TlsDisableOptions { get; } = ["None", "TLS 1.0", "TLS 1.1", "TLS 1.0 + 1.1"];
    public IReadOnlyList<string> KeyLocations { get; } = ["header", "query"];
    public KeyValueEditorViewModel Params { get; }
    public KeyValueEditorViewModel Headers { get; }
    public KeyValueEditorViewModel PathVariables { get; }
    public KeyValueEditorViewModel FormData { get; }
    public KeyValueEditorViewModel UrlEncoded { get; }
    public KeyValueEditorViewModel AdvancedAuth { get; }
    public IReadOnlyList<RawBodyLanguage> RawLanguages { get; } = Enum.GetValues<RawBodyLanguage>();
    public ObservableCollection<UrlSuggestionItem> UrlSuggestions { get; } = [];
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
    public bool ShowBeautifyBody => ShowRaw && RawLanguage is RawBodyLanguage.Json or RawBodyLanguage.Xml or RawBodyLanguage.Html;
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
    public bool IsHtmlResponse
    {
        get
        {
            if (Response is null) return false;
            if (Response.ContentType.Contains("html", StringComparison.OrdinalIgnoreCase))
                return true;
            var trimmed = Response.BodyText.AsSpan().TrimStart();
            return trimmed.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase)
                   || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
                   || trimmed.StartsWith("<body", StringComparison.OrdinalIgnoreCase)
                   || trimmed.StartsWith("<head", StringComparison.OrdinalIgnoreCase);
        }
    }
    public bool IsImageResponse
    {
        get
        {
            if (Response is null || Response.RawBytes.Length == 0) return false;
            var ct = Response.ContentType.Split(';', 2)[0].Trim().ToLowerInvariant();
            return ct is "image/png" or "image/jpeg" or "image/jpg" or "image/gif" or "image/webp" or "image/bmp" or "image/x-icon";
        }
    }
    public bool IsBinaryResponse
    {
        get
        {
            if (Response is null || IsHtmlResponse) return false;
            if (IsImageResponse && ResponseImage is not null) return false;
            var disposition = Response.Headers
                .FirstOrDefault(h => string.Equals(h.Key, "Content-Disposition", StringComparison.OrdinalIgnoreCase))?.Value;
            if (!string.IsNullOrWhiteSpace(disposition) && disposition.Contains("attachment", StringComparison.OrdinalIgnoreCase))
                return true;

            var ct = Response.ContentType.Split(';', 2)[0].Trim().ToLowerInvariant();
            if (ct.StartsWith("audio/") || ct.StartsWith("video/") || ct.StartsWith("font/")
                || ct.StartsWith("application/vnd.")
                || ct is "application/octet-stream" or "application/pdf" or "application/zip" or "application/gzip"
                    or "application/x-gzip" or "application/x-tar" or "application/x-7z-compressed"
                    or "application/x-rar-compressed" or "application/msword" or "application/wasm")
                return true;

            if (Response.RawBytes.Length > 0)
            {
                var sampleLen = Math.Min(Response.RawBytes.Length, 4096);
                for (var i = 0; i < sampleLen; i++)
                {
                    if (Response.RawBytes[i] == 0) return true;
                }
            }
            return false;
        }
    }
    public string ResponseFileName => Response is null ? string.Empty : MainWindowViewModel.ResolveDownloadFileName(Url, Response);
    public string ResponseBinarySummary
    {
        get
        {
            if (Response is null) return string.Empty;
            var ct = string.IsNullOrWhiteSpace(Response.ContentType) ? "application/octet-stream" : Response.ContentType.Split(';', 2)[0].Trim();
            var bytes = Response.RawBytes.Length > 0 ? Response.RawBytes.Length : Response.BodyBytes;
            var size = bytes >= 1024 * 1024 ? $"{bytes / (1024d * 1024d):0.2} MB"
                : bytes >= 1024 ? $"{bytes / 1024d:0.1} KB"
                : $"{bytes} B";
            return $"{ct}  ·  {size}";
        }
    }
    public bool ShowPrettyCode => PrettyResponse && !IsBinaryResponse && !IsImageResponse;
    public bool ShowImagePreview => IsImageResponse && ResponseImage is not null && !RawResponse;
    public bool ShowBinaryCard => IsBinaryResponse && !RawResponse;
    public bool ShowHtmlWebPreview => PreviewResponse && IsHtmlResponse && !IsBinaryResponse && !IsImageResponse && !IsSending && !_workspace.IsSearchOpen && !_workspace.IsEnvironmentOpen && !_workspace.IsSnippetSettingsOpen && !_workspace.HasPendingCloseTab;
    public bool ShowPlainPreview => PreviewResponse && !IsHtmlResponse && !IsBinaryResponse && !IsImageResponse;
    // 虚拟化代码视图对齐 25 MB 渲染上限；WebView 预览直接传完整未截断的 ResponseHtml
    private const int MaxPrettyDisplayChars = 25 * 1024 * 1024;

    public string ResponseHtml => Response?.BodyText ?? string.Empty;

    public string ResponseText
    {
        get
        {
            if (Response is null) return string.Empty;
            var body = Response.BodyText;
            if (body.Length > MaxPrettyDisplayChars)
            {
                return $"/* Response is {Response.BodyBytes / (1024d * 1024d):0.2} MB — showing first 25 MB preview to keep UI responsive. Use Copy or Save to File to export full body. */\n"
                       + body[..MaxPrettyDisplayChars];
            }
            return Response.ContentType.Contains("json", StringComparison.OrdinalIgnoreCase)
                ? HttpRequestExecutor.TryPrettyFormatJson(body)
                : body;
        }
    }

    public string ResponseRawText
    {
        get
        {
            if (Response is null) return string.Empty;
            if (IsBinaryResponse || IsImageResponse)
            {
                var len = Response.RawBytes.Length;
                var previewBytes = Math.Min(len, 512);
                var hex = Convert.ToHexString(Response.RawBytes, 0, previewBytes);
                return $"[Binary stream: {ResponseBinarySummary}]\nFirst {previewBytes} bytes (hex):\n{hex}";
            }
            return Response.BodyText.Length > MaxPrettyDisplayChars
                ? Response.BodyText[..MaxPrettyDisplayChars]
                : Response.BodyText;
        }
    }
    public string ResponseFormat
    {
        get
        {
            if (Response is null) return "Text";
            if (IsImageResponse) return "Image";
            if (IsBinaryResponse) return "Binary";
            var ct = Response.ContentType;
            if (ct.Contains("json", StringComparison.OrdinalIgnoreCase)) return "JSON";
            if (ct.Contains("html", StringComparison.OrdinalIgnoreCase)) return "HTML";
            if (ct.Contains("xml", StringComparison.OrdinalIgnoreCase)) return "XML";
            if (ct.Contains("javascript", StringComparison.OrdinalIgnoreCase)
                || ct.Contains("ecmascript", StringComparison.OrdinalIgnoreCase)) return "JavaScript";

            var trimmed = Response.BodyText.AsSpan().TrimStart();
            if (trimmed.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase)) return "HTML";
            if (trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase)) return "XML";
            if (trimmed.Length > 0 && (trimmed[0] == '{' || trimmed[0] == '[')) return "JSON";
            return "Text";
        }
    }
    public string RawSyntax => RawLanguage switch
    {
        RawBodyLanguage.Json => "JSON",
        RawBodyLanguage.Html => "HTML",
        RawBodyLanguage.Xml => "XML",
        RawBodyLanguage.JavaScript => "JavaScript",
        RawBodyLanguage.Text => "Text",
        _ => RawLanguage.ToString()
    };
    public string ResponseStatus => Response is { } response
        ? response.ErrorMessage ?? string.Create(CultureInfo.InvariantCulture,
            $"{response.StatusCode} {response.ReasonPhrase} · {response.Timing.TotalMs:0} ms · {FormatBytes(response.HeaderBytes + response.BodyBytes)}")
        : string.Empty;
    public string ResponseCodeText => Response is { } response
        ? response.ErrorMessage ?? $"{response.StatusCode} {response.ReasonPhrase}"
        : string.Empty;
    public bool HasResponseMetrics => Response is { ErrorMessage: null };
    public string ResponseTimeShortText => Response is { } r
        ? string.Create(CultureInfo.InvariantCulture, $"{r.Timing.TotalMs:0} ms")
        : string.Empty;
    public string ResponseTimeDetailedText => Response is { } r
        ? string.Create(CultureInfo.InvariantCulture, $"{r.Timing.TotalMs:0.00} ms")
        : string.Empty;
    public string ResponseSizeShortText => Response is { } r
        ? FormatBytes(r.HeaderBytes + r.BodyBytes)
        : string.Empty;
    public string ResponseHeaderSizeText => Response is { } r ? FormatBytes(r.HeaderBytes) : "0 B";
    public string ResponseBodySizeText => Response is { } r ? FormatBytes(r.BodyBytes) : "0 B";
    public string ResponseUncompressedSizeText => Response is { } r
        ? FormatBytes(r.UncompressedBodyBytes > 0 ? r.UncompressedBodyBytes : r.BodyBytes)
        : "0 B";
    public bool HasUncompressedDiff => Response is { } r && r.UncompressedBodyBytes > r.BodyBytes;
    public string RequestTotalSizeText => Response is { } r ? FormatBytes(r.RequestHeaderBytes + r.RequestBodyBytes) : "0 B";
    public string RequestHeaderSizeText => Response is { } r ? FormatBytes(r.RequestHeaderBytes) : "0 B";
    public string RequestBodySizeText => Response is { } r ? FormatBytes(r.RequestBodyBytes) : "0 B";

    // Response Time 瀑布图各阶段文本与条形偏移/宽度（轨道宽 116px）
    private const double WaterfallTrackWidth = 116;
    private double SafeTotalMs => Math.Max(0.01, Response?.Timing.TotalMs ?? 1);
    private string FormatStageMs(double ms, bool showCacheWhenZero = false) =>
        ms <= 0.005
            ? (showCacheWhenZero ? (_language.IsChinese ? "缓存" : "Cache") : "0 ms")
            : string.Create(CultureInfo.InvariantCulture, $"{ms:0.00} ms");
    private Avalonia.Thickness StageMargin(double startMs) =>
        new(Math.Clamp(startMs / SafeTotalMs * WaterfallTrackWidth, 0, WaterfallTrackWidth - 2), 0, 0, 0);
    private double StageWidth(double durationMs) =>
        durationMs <= 0.005 ? 0 : Math.Clamp(durationMs / SafeTotalMs * WaterfallTrackWidth, 3, WaterfallTrackWidth);

    private double TPrep => Response?.Timing.PrepareMs ?? 0;
    private double TSock => Response?.Timing.SocketInitMs ?? 0;
    private double TDns => Response?.Timing.DnsMs ?? 0;
    private double TTcp => Response?.Timing.TcpMs ?? 0;
    private double TTls => Response?.Timing.TlsMs ?? 0;
    private double TTtfb => Response?.Timing.FirstByteMs ?? 0;
    private double TDl => Response?.Timing.DownloadMs ?? 0;
    private double TProc => Response?.Timing.ProcessMs ?? 0;

    public string TimingPrepareText => FormatStageMs(TPrep);
    public string TimingSocketText => FormatStageMs(TSock, showCacheWhenZero: true);
    public string TimingDnsText => FormatStageMs(TDns, showCacheWhenZero: true);
    public string TimingTcpText => FormatStageMs(TTcp, showCacheWhenZero: true);
    public string TimingSslText => FormatStageMs(TTls, showCacheWhenZero: true);
    public string TimingTtfbText => FormatStageMs(TTtfb);
    public string TimingDownloadText => FormatStageMs(TDl);
    public string TimingProcessText => FormatStageMs(TProc);

    public Avalonia.Thickness TimingPrepareMargin => StageMargin(0);
    public double TimingPrepareWidth => StageWidth(TPrep);
    public Avalonia.Thickness TimingSocketMargin => StageMargin(TPrep);
    public double TimingSocketWidth => StageWidth(TSock);
    public Avalonia.Thickness TimingDnsMargin => StageMargin(TPrep + TSock);
    public double TimingDnsWidth => StageWidth(TDns);
    public Avalonia.Thickness TimingTcpMargin => StageMargin(TPrep + TSock + TDns);
    public double TimingTcpWidth => StageWidth(TTcp);
    public Avalonia.Thickness TimingSslMargin => StageMargin(TPrep + TSock + TDns + TTcp);
    public double TimingSslWidth => StageWidth(TTls);
    public Avalonia.Thickness TimingTtfbMargin => StageMargin(TPrep + TSock + TDns + TTcp + TTls);
    public double TimingTtfbWidth => StageWidth(TTtfb);
    public Avalonia.Thickness TimingDownloadMargin => StageMargin(TPrep + TSock + TDns + TTcp + TTls + TTtfb);
    public double TimingDownloadWidth => StageWidth(TDl);
    public Avalonia.Thickness TimingProcessMargin => StageMargin(TPrep + TSock + TDns + TTcp + TTls + TTtfb + TDl);
    public double TimingProcessWidth => StageWidth(TProc);

    // Network & TLS 悬浮面板字段
    public string NetworkHttpVersion => Response?.HttpVersion ?? "—";
    public string NetworkLocalAddress => string.IsNullOrEmpty(Response?.Network.LocalAddress) ? "—" : Response!.Network.LocalAddress;
    public string NetworkRemoteAddress => string.IsNullOrEmpty(Response?.Network.RemoteAddress) ? "—" : Response!.Network.RemoteAddress;
    public bool HasTlsInfo => !string.IsNullOrEmpty(Response?.Network.TlsProtocol);
    public string NetworkTlsProtocol => Response?.Network.TlsProtocol ?? string.Empty;
    public string NetworkCipherName => Response?.Network.CipherName ?? string.Empty;
    public bool HasCertificateInfo => !string.IsNullOrEmpty(Response?.Network.CertificateCn);
    public string NetworkCertCn => Response?.Network.CertificateCn ?? string.Empty;
    public string NetworkIssuerCn => Response?.Network.IssuerCn ?? string.Empty;
    public string NetworkValidUntil => Response?.Network.ValidUntil ?? string.Empty;

    private static string FormatBytes(long bytes) =>
        bytes >= 1024 * 1024 ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024d * 1024d):0.2} MB")
        : bytes >= 1024 ? string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024d:0.2} KB")
        : $"{bytes} B";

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
        var headers = Headers.GetItems();
        if (headers.Any(IsExplicitContentType))
            headers.RemoveAll(IsGeneratedJsonHeader);
        return new RequestDefinition
        {
            Id = _definition.Id, Name = Name, Description = _definition.Description, Protocol = Kind, Method = Method, Url = Url,
            QueryParams = Params.GetItems(), Headers = headers, PathVariables = PathVariables.GetItems(),
            Body = new RequestBodyConfig
            {
                Mode = Enum.Parse<BodyMode>(BodyModes.Value), RawLanguage = RawLanguage,
                Raw = RawBody, GraphQLQuery = GraphQLQuery, GraphQLVariables = GraphQLVariables,
                BinaryFilePath = BinaryFilePath, FormData = FormData.GetItems(), UrlEncoded = UrlEncoded.GetItems()
            },
            Auth = new AuthConfig { Type = authType, Parameters = authParameters },
            Scripts = new ScriptBlock { PreRequest = BeforeScript, PostResponse = AfterScript },
            Settings = new RequestSettings
            {
                FollowRedirects = FollowRedirects,
                FollowOriginalHttpMethod = FollowOriginalHttpMethod,
                FollowAuthorizationHeader = FollowAuthorizationHeader,
                RemoveRefererHeaderOnRedirect = RemoveRefererHeaderOnRedirect,
                MaxRedirects = MaxRedirects,
                VerifySsl = VerifySsl,
                EncodeUrlAutomatically = EncodeUrl,
                DisableCookieJar = DisableCookieJar,
                StrictHttpParser = StrictHttpParser,
                UseServerCipherSuite = UseServerCipherSuite,
                DisabledTlsProtocols = DisabledTlsProtocols,
                TimeoutMs = Timeout,
                MaxResponseSizeMb = Preferences.MaxResponseSizeMb,
                SendNoCacheHeader = Preferences.SendNoCacheHeader,
                HttpVersion = HttpVersion
            }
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
        if (_applyingCurl) return;
        RefreshUrlSuggestions(value, -1);
        SyncPathVariables();
        Touch();
    }

    [RelayCommand]
    private void RefreshUrlSuggestionsForCaret(int caretIndex) => RefreshUrlSuggestions(Url, caretIndex);

    private void RefreshUrlSuggestions(string? query, int caretIndex)
    {
        UrlSuggestions.Clear();
        foreach (var item in _workspace.SuggestUrls(query, caretIndex))
            UrlSuggestions.Add(item);
    }

    [RelayCommand]
    private void ApplyUrlSuggestion(UrlSuggestionItem? item)
    {
        if (item is null) return;
        _applyingCurl = true;
        try
        {
            if (item.IsVariable)
            {
                var current = Url ?? string.Empty;
                var start = Math.Clamp(item.ReplaceStart, 0, current.Length);
                var len = Math.Clamp(item.ReplaceLength, 0, current.Length - start);
                Url = current[..start] + item.Url + current[(start + len)..];
            }
            else
            {
                // 仅在原地址为空且当前为默认 GET 时顺带填入历史 Method，避免覆盖用户已选好的请求方法
                if (string.IsNullOrWhiteSpace(Url) && Method == "GET" && !string.IsNullOrEmpty(item.Method))
                    Method = item.Method;
                Url = item.Url;
            }
        }
        finally
        {
            _applyingCurl = false;
        }
        UrlSuggestions.Clear();
        SyncPathVariables();
        Touch();
    }

    [RelayCommand]
    private async Task SubmitUrlAsync(string? rawInput)
    {
        var input = rawInput ?? Url;
        if (TryApplyCurlText(input))
            return;
        await SendAsync();
    }

    [RelayCommand]
    private void PasteCurl(string? rawClipboard)
    {
        if (string.IsNullOrWhiteSpace(rawClipboard)) return;
        if (TryApplyCurlText(rawClipboard)) return;
        // 如果粘贴的是尚未写完的 cURL，保留为单行放进输入框，方便用户补全后按 Enter
        Url = rawClipboard.Replace("\\\r\n", " ").Replace("\\\n", " ").Replace("\r\n", " ").Replace('\n', ' ').Trim();
    }

    private bool TryApplyCurlText(string? text)
    {
        if (_applyingCurl || !CurlImporter.LooksLikeCurl(text)) return false;
        try
        {
            var parsed = CurlImporter.Parse(text!);
            ApplyParsedCurl(parsed);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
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
            FollowRedirects = parsed.Settings.FollowRedirects;
            VerifySsl = parsed.Settings.VerifySsl;
            if (parsed.Auth.Type != AuthType.Inherit)
            {
                AuthTypes.Set(parsed.Auth.Type.ToString());
                AuthToken = parsed.Auth.Parameters.FirstOrDefault(p => p.Key is "token" or "accessToken" or "value")?.Value ?? AuthToken;
                AuthUser = parsed.Auth.Parameters.FirstOrDefault(p => p.Key == "username")?.Value ?? AuthUser;
                AuthPassword = parsed.Auth.Parameters.FirstOrDefault(p => p.Key == "password")?.Value ?? AuthPassword;
            }
            if (Name is "Untitled Request" or "New Request" or "新建请求" && !string.IsNullOrWhiteSpace(parsed.Name))
                Name = parsed.Name;
        }
        finally
        {
            _applyingCurl = false;
        }
        SyncDefaultContentType();
        SyncPathVariables();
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

    public void Rename(string newName)
    {
        var trimmed = newName.Trim();
        if (string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, Name, StringComparison.Ordinal))
            return;
        Name = trimmed;
        _workspace.SyncRequestName(this, trimmed);
    }
    partial void OnRawLanguageChanged(RawBodyLanguage value)
    {
        OnPropertyChanged(nameof(RawSyntax));
        OnPropertyChanged(nameof(ShowBeautifyBody));
        SyncDefaultContentType();
        Touch();
    }

    partial void OnIsSendingChanged(bool value) => OnPropertyChanged(nameof(ShowHtmlWebPreview));

    internal CancellationToken BeginSend()
    {
        _sendCts?.Cancel();
        _sendCts?.Dispose();
        _sendCts = new CancellationTokenSource();
        _sendStartedAt = DateTimeOffset.UtcNow;
        SendingElapsedText = "0.0 s";
        IsSending = true;

        _sendingTimer ??= new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _sendingTimer.Tick -= OnSendingTimerTick;
        _sendingTimer.Tick += OnSendingTimerTick;
        _sendingTimer.Start();
        return _sendCts.Token;
    }

    private void OnSendingTimerTick(object? sender, EventArgs e)
    {
        var elapsed = Math.Max(0, (DateTimeOffset.UtcNow - _sendStartedAt).TotalSeconds);
        SendingElapsedText = $"{elapsed:0.0} s";
    }

    internal void EndSend()
    {
        _sendingTimer?.Stop();
        IsSending = false;
        _sendCts?.Dispose();
        _sendCts = null;
    }

    [RelayCommand]
    private void CancelSend()
    {
        try { _sendCts?.Cancel(); } catch { }
    }

    [RelayCommand]
    private void BeautifyBody()
    {
        if (string.IsNullOrWhiteSpace(RawBody)) return;
        try
        {
            if (RawLanguage == RawBodyLanguage.Json)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(RawBody, new System.Text.Json.JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = System.Text.Json.JsonCommentHandling.Skip
                });
                using var ms = new MemoryStream();
                using (var writer = new System.Text.Json.Utf8JsonWriter(ms, new System.Text.Json.JsonWriterOptions
                {
                    Indented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }))
                {
                    doc.WriteTo(writer);
                }
                RawBody = System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
            else if (RawLanguage is RawBodyLanguage.Xml or RawBodyLanguage.Html)
            {
                var doc = System.Xml.Linq.XDocument.Parse(RawBody);
                RawBody = doc.ToString(System.Xml.Linq.SaveOptions.None);
            }
        }
        catch
        {
            // 格式非法时保留原文，避免误清空用户输入
        }
    }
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
        ResponseImage?.Dispose();
        ResponseImage = null;
        if (value is not null && IsImageResponse)
        {
            try
            {
                using var ms = new MemoryStream(value.RawBytes);
                ResponseImage = new Avalonia.Media.Imaging.Bitmap(ms);
            }
            catch
            {
                ResponseImage = null;
            }
        }

        // 文件流或图片响应默认自动切到 Preview 视图展示图片或文件下载卡片
        if (value is not null && (IsImageResponse || IsBinaryResponse))
            ResponseModes.Set("Preview");

        foreach (var property in new[]
                 {
                     nameof(HasResponse), nameof(HasResponseError), nameof(HasResponseMetrics),
                     nameof(ResponseText), nameof(ResponseHtml), nameof(ResponseRawText),
                     nameof(ResponseStatus), nameof(ResponseCodeText), nameof(ResponseTimeShortText),
                     nameof(ResponseTimeDetailedText), nameof(ResponseSizeShortText),
                     nameof(ResponseHeaderSizeText), nameof(ResponseBodySizeText), nameof(ResponseUncompressedSizeText), nameof(HasUncompressedDiff),
                     nameof(RequestTotalSizeText), nameof(RequestHeaderSizeText), nameof(RequestBodySizeText),
                     nameof(TimingPrepareText), nameof(TimingSocketText), nameof(TimingDnsText), nameof(TimingTcpText),
                     nameof(TimingSslText), nameof(TimingTtfbText), nameof(TimingDownloadText), nameof(TimingProcessText),
                     nameof(TimingPrepareMargin), nameof(TimingPrepareWidth), nameof(TimingSocketMargin), nameof(TimingSocketWidth),
                     nameof(TimingDnsMargin), nameof(TimingDnsWidth), nameof(TimingTcpMargin), nameof(TimingTcpWidth),
                     nameof(TimingSslMargin), nameof(TimingSslWidth), nameof(TimingTtfbMargin), nameof(TimingTtfbWidth),
                     nameof(TimingDownloadMargin), nameof(TimingDownloadWidth), nameof(TimingProcessMargin), nameof(TimingProcessWidth),
                     nameof(NetworkHttpVersion), nameof(NetworkLocalAddress), nameof(NetworkRemoteAddress),
                     nameof(HasTlsInfo), nameof(NetworkTlsProtocol), nameof(NetworkCipherName),
                     nameof(HasCertificateInfo), nameof(NetworkCertCn), nameof(NetworkIssuerCn), nameof(NetworkValidUntil),
                     nameof(ResponseFormat), nameof(ResponseVersion), nameof(TestCount),
                     nameof(IsHtmlResponse), nameof(IsImageResponse), nameof(IsBinaryResponse),
                     nameof(ResponseFileName), nameof(ResponseBinarySummary),
                     nameof(ShowPrettyCode), nameof(ShowImagePreview), nameof(ShowBinaryCard),
                     nameof(ShowHtmlWebPreview), nameof(ShowPlainPreview)
                 }) OnPropertyChanged(property);
    }

    internal void NotifyOverlayVisibilityChanged() => OnPropertyChanged(nameof(ShowHtmlWebPreview));

    private void NotifyPanes()
    {
        foreach (var property in new[] { nameof(ShowParams), nameof(ShowAuth), nameof(ShowHeaders), nameof(ShowBody), nameof(ShowScripts),
                     nameof(ShowSettings), nameof(ShowNoBody), nameof(ShowFormData), nameof(ShowUrlEncoded), nameof(ShowRaw), nameof(ShowBeautifyBody), nameof(ShowBinary),
                     nameof(ShowGraphQL), nameof(ShowAuthInheritance), nameof(ShowNoAuth), nameof(ShowBefore), nameof(ShowAfter), nameof(ShowAuthToken), nameof(ShowAuthCredentials), nameof(ShowApiKey), nameof(ShowAdvancedAuth),
                     nameof(ShowResponseBody), nameof(ShowCookies), nameof(ShowResponseHeaders), nameof(ShowTests), nameof(PrettyResponse),
                     nameof(ShowPrettyCode), nameof(ShowImagePreview), nameof(ShowBinaryCard),
                     nameof(RawResponse), nameof(PreviewResponse), nameof(ShowHtmlWebPreview), nameof(ShowPlainPreview) }) OnPropertyChanged(property);
    }

    internal void Translate()
    {
        foreach (var group in new[] { RequestTabs, ResponseTabs, ResponseModes, ScriptStages, BodyModes, AuthTypes }) group.Translate();
        foreach (var editor in new[] { Params, Headers, PathVariables, FormData, UrlEncoded, AdvancedAuth }) editor.Translate();
        Protocol.Translate();
    }

    public SettingsWindowViewModel Preferences => _workspace.Preferences;
    public string SaveAsShortcut => OperatingSystem.IsMacOS() ? "⇧⌘S" : "Ctrl+Shift+S";
    public string TestCount => Response is { } response ? $"{response.TestResults.Count(test => test.Passed)}/{response.TestResults.Count}" : "0/0";
    [RelayCommand] private void OpenSnippet() => _workspace.ToggleUtilityCommand.Execute("Code");
    [RelayCommand] private void OpenProtocol(string protocol) => _workspace.NewProtocolCommand.Execute(protocol);
    [RelayCommand] private void Activate() => _workspace.Activate(this);
    [RelayCommand] private void NewRequest() => _workspace.NewRequestCommand.Execute(null);
    [RelayCommand] private void DuplicateTab() => _workspace.DuplicateTab(this);
    [RelayCommand] private void Close() => _workspace.Close(this);
    [RelayCommand] private void ForceClose() => _workspace.Close(this, force: true);
    [RelayCommand] private void CloseOtherTabs() => _workspace.CloseOtherTabs(this);
    [RelayCommand] private void CloseAllTabs() => _workspace.CloseAllTabs(force: false);
    [RelayCommand] private void ForceCloseAllTabs() => _workspace.CloseAllTabs(force: true);
    [RelayCommand] private void Save() => _workspace.RequestSave(this);
    [RelayCommand] private void SaveAs() => _workspace.RequestSaveAs(this);
    [RelayCommand] private Task SendAsync() => _workspace.SendAsync(this);
    [RelayCommand] private Task SendAndDownloadAsync() => _workspace.SendAndDownloadAsync(this);
    [RelayCommand] private Task SaveResponseToFileAsync() => _workspace.SaveResponseAsync(this);
    [RelayCommand]
    private async Task CopyResponseAsync()
    {
        await _workspace.CopyTextAsync(ResponseText);
        // 显示绿色对钩反馈，1.4 秒后自动淡出恢复为复制图标（连续点击重置计时）
        _copyFeedbackCts?.Cancel();
        var cts = new CancellationTokenSource();
        _copyFeedbackCts = cts;
        IsResponseCopied = true;
        try
        {
            await Task.Delay(1400, cts.Token);
            IsResponseCopied = false;
        }
        catch (TaskCanceledException) { }
    }
    [RelayCommand] private void ToggleResponseSearch() => IsResponseSearchOpen = !IsResponseSearchOpen;
    [RelayCommand] private async Task ChooseBinaryFileAsync() => BinaryFilePath = await _workspace.PickBinaryFileAsync() ?? BinaryFilePath;
    [RelayCommand] private void SelectMethod(string method) => Method = method;
}
