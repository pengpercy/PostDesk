namespace PostDesk.Core.Models;

public enum RequestProtocol
{
    Http,
    GraphQL,
    Grpc,
    WebSocket,
    SocketIO,
    Sse,
    Mqtt,
    Soap,
    Kafka,
    Mcp
}

public enum BodyMode
{
    None,
    FormData,
    UrlEncoded,
    Raw,
    Binary,
    GraphQL
}

public enum RawBodyLanguage
{
    Text,
    JavaScript,
    Json,
    Html,
    Xml
}

public enum AuthType
{
    Inherit,
    NoAuth,
    ApiKey,
    Bearer,
    Basic,
    Digest,
    OAuth1,
    OAuth2,
    AwsSigV4,
    Hawk,
    Ntlm,
    JwtBearer,
    AkamaiEdgeGrid
}

public sealed class KeyValueItem
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public string Type { get; set; } = "text"; // "text" | "file" | "secret" | "default"
    public string? ContentType { get; set; }
}

public sealed class AuthConfig
{
    public AuthType Type { get; set; } = AuthType.Inherit;
    public List<KeyValueItem> Parameters { get; set; } = [];
}

public sealed class RequestBodyConfig
{
    public BodyMode Mode { get; set; } = BodyMode.None;
    public RawBodyLanguage RawLanguage { get; set; } = RawBodyLanguage.Json;
    public string Raw { get; set; } = string.Empty;
    public List<KeyValueItem> FormData { get; set; } = [];
    public List<KeyValueItem> UrlEncoded { get; set; } = [];
    public string? BinaryFilePath { get; set; }
    public string GraphQLQuery { get; set; } = string.Empty;
    public string GraphQLVariables { get; set; } = string.Empty;
}

public sealed class ScriptBlock
{
    public string PreRequest { get; set; } = string.Empty;
    public string PostResponse { get; set; } = string.Empty;
}

public sealed class RequestSettings
{
    public bool FollowRedirects { get; set; } = true;
    public bool FollowOriginalHttpMethod { get; set; }
    public bool FollowAuthorizationHeader { get; set; }
    public bool RemoveRefererHeaderOnRedirect { get; set; }
    public int MaxRedirects { get; set; } = 10;
    public bool VerifySsl { get; set; } = true;
    public int TimeoutMs { get; set; } = 30_000;
    public int MaxResponseSizeMb { get; set; } = 50; // 0 = unlimited
    public bool SendNoCacheHeader { get; set; } = true;
    public bool EncodeUrlAutomatically { get; set; } = true;
    public bool DisableCookieJar { get; set; }
    public bool StrictHttpParser { get; set; }
    public bool UseServerCipherSuite { get; set; }
    public string DisabledTlsProtocols { get; set; } = "None"; // None | TLS 1.0 | TLS 1.1 | TLS 1.0 + 1.1
    public string HttpVersion { get; set; } = "auto"; // auto | 1.1 | 2 | 3
}

public sealed class RequestDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled Request";
    public string Description { get; set; } = string.Empty;
    public RequestProtocol Protocol { get; set; } = RequestProtocol.Http;
    public string Method { get; set; } = "GET";
    public string Url { get; set; } = string.Empty;
    public List<KeyValueItem> QueryParams { get; set; } = [];
    public List<KeyValueItem> PathVariables { get; set; } = [];
    public List<KeyValueItem> Headers { get; set; } = [];
    public AuthConfig Auth { get; set; } = new();
    public RequestBodyConfig Body { get; set; } = new();
    public ScriptBlock Scripts { get; set; } = new();
    public RequestSettings Settings { get; set; } = new();
}

public sealed class CollectionFolder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Folder";
    public string Description { get; set; } = string.Empty;
    public AuthConfig Auth { get; set; } = new();
    public ScriptBlock Scripts { get; set; } = new();
    public List<CollectionFolder> Folders { get; set; } = [];
    public List<RequestDefinition> Requests { get; set; } = [];
}

public sealed class ApiCollection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Collection";
    public string Description { get; set; } = string.Empty;
    public AuthConfig Auth { get; set; } = new() { Type = AuthType.NoAuth };
    public ScriptBlock Scripts { get; set; } = new();
    public List<KeyValueItem> Variables { get; set; } = [];
    public List<CollectionFolder> Folders { get; set; } = [];
    public List<RequestDefinition> Requests { get; set; } = [];
}

public sealed class VariableEnvironment
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Environment";
    public List<KeyValueItem> Values { get; set; } = [];
}

public sealed class ResponseTiming
{
    public double PrepareMs { get; set; }
    public double SocketInitMs { get; set; }
    public double DnsMs { get; set; }
    public double TcpMs { get; set; }
    public double TlsMs { get; set; }
    public double FirstByteMs { get; set; }
    public double DownloadMs { get; set; }
    public double ProcessMs { get; set; }
    public double TotalMs { get; set; }
}

/// <summary>
/// HTTP 连接与 TLS 证书元数据（供响应状态栏网络图标悬浮面板展示）。
/// </summary>
public sealed class ResponseNetworkInfo
{
    public string LocalAddress { get; set; } = string.Empty;
    public string RemoteAddress { get; set; } = string.Empty;
    public string TlsProtocol { get; set; } = string.Empty;
    public string CipherName { get; set; } = string.Empty;
    public string CertificateCn { get; set; } = string.Empty;
    public string IssuerCn { get; set; } = string.Empty;
    public string ValidUntil { get; set; } = string.Empty;
}

public sealed class ScriptTestResult
{
    public string Name { get; set; } = string.Empty;
    public bool Passed { get; set; }
    public string? ErrorMessage { get; set; }
}

public sealed class ConsoleLogEntry
{
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
    public string Level { get; set; } = "log"; // log | info | warn | error | request
    public string Message { get; set; } = string.Empty;
    public string? Detail { get; set; }
}

public sealed class HttpResponseSnapshot
{
    public int StatusCode { get; set; }
    public string ReasonPhrase { get; set; } = string.Empty;
    public string HttpVersion { get; set; } = "1.1";
    public List<KeyValueItem> Headers { get; set; } = [];
    public List<KeyValueItem> Cookies { get; set; } = [];
    public byte[] RawBytes { get; set; } = [];
    public string BodyText { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long HeaderBytes { get; set; }
    public long BodyBytes { get; set; }
    public long UncompressedBodyBytes { get; set; }
    public long RequestHeaderBytes { get; set; }
    public long RequestBodyBytes { get; set; }
    public ResponseTiming Timing { get; set; } = new();
    public ResponseNetworkInfo Network { get; set; } = new();
    public List<ScriptTestResult> TestResults { get; set; } = [];
    public List<ConsoleLogEntry> ConsoleLogs { get; set; } = [];
    public string? ErrorMessage { get; set; }
}

/// <summary>
/// 持久化单个已打开标签页的草稿快照（支持未保存临时 Tab 及集合请求的未保存修改）。
/// </summary>
public sealed class PersistedTabEntry
{
    public RequestDefinition Request { get; set; } = new();
    public string? OwnerCollectionId { get; set; }
    public string Breadcrumb { get; set; } = string.Empty;
    public bool IsDirty { get; set; }
}

/// <summary>
/// 工作区会话状态：记录打开的标签页顺序、未保存草稿、当前激活标签与选中环境。
/// </summary>
public sealed class WorkspaceSession
{
    public List<PersistedTabEntry> OpenTabs { get; set; } = [];
    public int ActiveTabIndex { get; set; } = -1;
    public string? SelectedEnvironmentId { get; set; }
}

/// <summary>
/// 已发送 HTTP 请求的历史快照记录，持久化至 SQLite，支持重启恢复与一键重放。
/// </summary>
public sealed class HistoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public RequestDefinition Request { get; set; } = new();
    public int StatusCode { get; set; }
    public DateTimeOffset ExecutedAt { get; set; } = DateTimeOffset.UtcNow;
}
