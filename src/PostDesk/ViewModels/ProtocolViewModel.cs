using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.Models;
using PostDesk.Helpers;
using PostDesk.Protocols.Grpc;
using PostDesk.Protocols.Kafka;
using PostDesk.Protocols.Mcp;
using PostDesk.Protocols.Mqtt;
using PostDesk.Protocols.SocketIO;
using PostDesk.Protocols.Sse;
using PostDesk.Protocols.WebSocket;

namespace PostDesk.ViewModels;

public sealed partial class ProtocolViewModel : ObservableObject
{
    private readonly UiLocalization _language;
    private readonly Func<string> _getUrl;
    private readonly Func<bool> _getVerifySsl;

    private readonly GrpcDynamicClient _grpcClient = new();
    private WebSocketSession? _wsSession;
    private SocketIOClient? _socketIoClient;
    private MqttClientSession? _mqttSession;
    private KafkaWireClient? _kafkaClient;
    private McpClient? _mcpClient;
    private CancellationTokenSource? _sseCts;

    [ObservableProperty] private string _payload = """
        {
          "shipmentId": "CMDU-008142",
          "includeEvents": true
        }
        """;
    [ObservableProperty] private string _message = """{ "action": "ping" }""";
    [ObservableProperty] private string _endpointText = "tracking.v1";
    [ObservableProperty] private string _topic = "shipment/CMDU-008142/ping";
    [ObservableProperty] private string _subscription = "shipment/+/events";
    [ObservableProperty] private string _filterText = string.Empty;
    [ObservableProperty] private string _service = "logistics.v1.ShipmentService";
    [ObservableProperty] private string _rpcMethod = "WatchShipment";
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private bool _retain;
    [ObservableProperty] private bool _showSubscriptions;
    [ObservableProperty] private bool _showSchema;
    [ObservableProperty] private string _qos = "QoS 1";
    [ObservableProperty] private string _mqttVersion = "MQTT 5.0";
    [ObservableProperty] private string _messageFormat = "JSON";
    [ObservableProperty] private ProtocolMessage? _selectedMessage;

    public ProtocolViewModel(UiLocalization language, RequestProtocol kind, Func<string>? getUrl = null, Func<bool>? getVerifySsl = null)
    {
        _language = language;
        _getUrl = getUrl ?? (() => string.Empty);
        _getVerifySsl = getVerifySsl ?? (() => true);
        Kind = kind;

        Streaming = ChoiceGroup.From(language, "Unary", "Server Stream", "Client Stream", "Bidirectional");
        Streaming.Set("Server Stream");
        Panes = IsGrpc
            ? ChoiceGroup.From(language, "Payload", "Metadata", "Options")
            : ChoiceGroup.From(language, "Messages", "Headers", "Settings");
        Directions = new(language, ("All", "All Directions"), ("In", "In"), ("Out", "Out"));
        Directions.Changed += FilterMessages;
        Panes.Changed += () =>
        {
            OnPropertyChanged(nameof(ShowPayload));
            OnPropertyChanged(nameof(ShowMetadata));
            OnPropertyChanged(nameof(ShowOptions));
        };
        Metadata = new(language, "Metadata", "Metadata", "AddHeader", "Add header",
            [DemoRequests.Item("authorization", "Bearer {{accessToken}}"), DemoRequests.Item("x-correlation-id", "{{correlationId}}")]);

        if (IsMqtt) _message = """{ "type": "ping" }""";
        else if (Kind == RequestProtocol.Mcp) _message = """{"method":"tools/list","params":{}}""";
        else if (Kind == RequestProtocol.SocketIO) _endpointText = "message";
    }

    public RequestProtocol Kind { get; }
    public bool IsGrpc => Kind == RequestProtocol.Grpc;
    public bool IsMqtt => Kind == RequestProtocol.Mqtt;
    public bool IsWebSocket => Kind is RequestProtocol.WebSocket or RequestProtocol.SocketIO or RequestProtocol.Sse or RequestProtocol.Kafka or RequestProtocol.Mcp;
    public bool IsLive => !IsGrpc;
    public string Badge => Kind switch
    {
        RequestProtocol.Grpc => "gRPC",
        RequestProtocol.Mqtt => "MQTT",
        RequestProtocol.SocketIO => "Socket.IO",
        RequestProtocol.Sse => "SSE",
        RequestProtocol.Kafka => "Kafka",
        RequestProtocol.Mcp => "MCP",
        _ => "WebSocket"
    };
    public string ConnectionAction => IsConnected ? _language.Text("Disconnect", "Disconnect") : _language.Text("Connect", "Connect");
    public string ConnectionStatus => IsConnected ? _language.Text("Connected", "Connected") : _language.Text("Disconnected", "Disconnected");
    public string SendLabel => IsMqtt ? _language.Text("Publish", "Publish") : _language.Text("Send", "Send");
    public bool ShowPayload => Panes.Value is "Payload" or "Messages";
    public bool ShowMetadata => Panes.Value is "Metadata" or "Headers";
    public bool ShowOptions => !ShowPayload && !ShowMetadata;
    public bool HasMessages => Messages.Count > 0;
    public ChoiceGroup Panes { get; }
    public ChoiceGroup Streaming { get; }
    public ChoiceGroup Directions { get; }
    public KeyValueEditorViewModel Metadata { get; }
    public string[] Services { get; } = ["logistics.v1.ShipmentService", "grpc.health.v1.Health"];
    public string[] RpcMethods { get; } = ["WatchShipment", "GetShipment", "Check"];
    public string[] MqttVersions { get; } = ["MQTT 5.0", "MQTT 3.1.1"];
    public string[] QosLevels { get; } = ["QoS 0", "QoS 1", "QoS 2"];
    public string[] MessageFormats { get; } = ["JSON", "Text", "Hex"];
    private List<ProtocolMessage> Messages { get; } = [];
    public ObservableCollection<ProtocolMessage> FilteredMessages { get; } = [];

    partial void OnFilterTextChanged(string value) => FilterMessages();
    partial void OnIsConnectedChanged(bool value)
    {
        OnPropertyChanged(nameof(ConnectionAction));
        OnPropertyChanged(nameof(ConnectionStatus));
    }

    private void FilterMessages()
    {
        var selected = SelectedMessage;
        FilteredMessages.Clear();
        foreach (var item in Messages.Where(item => (Directions.Value == "All" || item.Direction == Directions.Value)
                     && (item.Summary.Contains(FilterText, StringComparison.OrdinalIgnoreCase) || item.Payload.Contains(FilterText, StringComparison.OrdinalIgnoreCase))))
            FilteredMessages.Add(item);
        SelectedMessage = selected is not null && FilteredMessages.Contains(selected) ? selected : FilteredMessages.LastOrDefault();
        OnPropertyChanged(nameof(HasMessages));
    }

    private void AppendMessage(string direction, string summary, string payload)
    {
        void Add()
        {
            var entry = new ProtocolMessage(DateTime.Now.ToString("HH:mm:ss.fff"), direction, summary, payload);
            Messages.Add(entry);
            FilterMessages();
            if (FilteredMessages.Contains(entry)) SelectedMessage = entry;
        }

        if (Dispatcher.UIThread.CheckAccess()) Add();
        else Dispatcher.UIThread.Post(Add);
    }

    internal void Translate()
    {
        foreach (var group in new[] { Streaming, Panes, Directions }) group.Translate();
        Metadata.Translate();
        OnPropertyChanged(nameof(ConnectionAction));
        OnPropertyChanged(nameof(ConnectionStatus));
        OnPropertyChanged(nameof(SendLabel));
    }

    [RelayCommand]
    private async Task InvokeAsync()
    {
        var url = _getUrl();
        if (string.IsNullOrWhiteSpace(url)) return;
        AppendMessage("Out", $"{Service}/{RpcMethod}", Payload);

        var result = await _grpcClient.InvokeAsync(
            url,
            Service,
            RpcMethod,
            Payload,
            Metadata.GetItems(),
            schema: null,
            verifySsl: _getVerifySsl());

        if (!string.IsNullOrEmpty(result.ErrorMessage))
        {
            AppendMessage("In", $"gRPC Error ({result.GrpcStatus})", result.ErrorMessage);
            return;
        }

        if (result.ResponseJsonMessages.Count == 0)
        {
            AppendMessage("In", $"gRPC {result.GrpcStatus} {result.GrpcMessage}", "{}");
            return;
        }

        foreach (var json in result.ResponseJsonMessages)
            AppendMessage("In", $"gRPC {result.GrpcStatus} {result.GrpcMessage}", json);
    }

    [RelayCommand]
    private async Task ToggleConnectionAsync()
    {
        if (IsConnected)
        {
            await DisconnectAllAsync();
            IsConnected = false;
            return;
        }

        var url = _getUrl();
        if (string.IsNullOrWhiteSpace(url)) return;

        try
        {
            switch (Kind)
            {
                case RequestProtocol.WebSocket:
                {
                    _wsSession = new WebSocketSession();
                    _wsSession.MessageReceived += e => AppendMessage(e.Direction == SocketMessageDirection.Sent ? "Out" : "In", e.IsBinary ? "Binary frame" : e.Text, e.Text);
                    _wsSession.Disconnected += reason => Dispatcher.UIThread.Post(() => { IsConnected = false; AppendMessage("In", "Disconnected", reason); });
                    var subs = string.IsNullOrWhiteSpace(EndpointText) ? null : new[] { EndpointText.Trim() };
                    await _wsSession.ConnectAsync(url, Metadata.GetItems(), subs);
                    IsConnected = true;
                    break;
                }
                case RequestProtocol.SocketIO:
                {
                    _socketIoClient = new SocketIOClient();
                    _socketIoClient.EventReceived += e => AppendMessage(e.IsIncoming ? "In" : "Out", e.EventName, e.Payload);
                    _socketIoClient.Disconnected += reason => Dispatcher.UIThread.Post(() => { IsConnected = false; AppendMessage("In", "Disconnected", reason); });
                    await _socketIoClient.ConnectAsync(url, headers: Metadata.GetItems());
                    IsConnected = true;
                    break;
                }
                case RequestProtocol.Sse:
                {
                    _sseCts = new CancellationTokenSource();
                    IsConnected = true;
                    AppendMessage("In", "SSE", $"Subscribing to {url}");
                    var client = new SseClient();
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await foreach (var ev in client.StreamAsync(url, Metadata.GetItems(), _sseCts.Token))
                                AppendMessage("In", $"event: {ev.EventType}" + (string.IsNullOrEmpty(ev.Id) ? "" : $" (#{ev.Id})"), ev.Data);
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception ex) { AppendMessage("In", "SSE Error", ex.Message); }
                        finally { Dispatcher.UIThread.Post(() => IsConnected = false); }
                    });
                    break;
                }
                case RequestProtocol.Mqtt:
                {
                    _mqttSession = new MqttClientSession();
                    _mqttSession.MessageReceived += e => AppendMessage(e.IsIncoming ? "In" : "Out", $"{e.Topic} (QoS {e.Qos})", e.Payload);
                    _mqttSession.Disconnected += reason => Dispatcher.UIThread.Post(() => { IsConnected = false; AppendMessage("In", "Disconnected", reason); });
                    await _mqttSession.ConnectAsync(url, useMqtt5: MqttVersion.Contains('5'), verifySsl: _getVerifySsl());
                    if (!string.IsNullOrWhiteSpace(Subscription))
                        await _mqttSession.SubscribeAsync(Subscription, ParseQos(Qos));
                    IsConnected = true;
                    AppendMessage("In", "MQTT Connected", $"Subscribed: {Subscription}");
                    break;
                }
                case RequestProtocol.Kafka:
                {
                    _kafkaClient = new KafkaWireClient();
                    await _kafkaClient.ConnectAsync(url, useTls: url.StartsWith("ssl://", StringComparison.OrdinalIgnoreCase), verifySsl: _getVerifySsl());
                    var meta = await _kafkaClient.FetchMetadataAsync();
                    IsConnected = true;
                    AppendMessage("In", $"Kafka Connected ({meta.Brokers.Count} brokers)", $"Topics: {string.Join(", ", meta.Topics)}");
                    break;
                }
                case RequestProtocol.Mcp:
                {
                    _mcpClient = new McpClient();
                    if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        var init = await _mcpClient.SendHttpRpcAsync(url, "initialize", """{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"PostDesk","version":"0.1.0"}}""");
                        IsConnected = true;
                        AppendMessage("In", "MCP initialize", init);
                    }
                    else
                    {
                        var parts = url.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                        _mcpClient.StartStdio(parts[0], parts.Length > 1 ? parts[1] : "");
                        var init = await _mcpClient.SendStdioRpcAsync("initialize", """{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"PostDesk","version":"0.1.0"}}""");
                        IsConnected = true;
                        AppendMessage("In", "MCP STDIO initialize", init);
                    }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            IsConnected = false;
            AppendMessage("In", "Connection Error", ex.Message);
        }
    }

    private async Task DisconnectAllAsync()
    {
        if (_wsSession is not null) { await _wsSession.DisposeAsync(); _wsSession = null; }
        if (_socketIoClient is not null) { await _socketIoClient.DisposeAsync(); _socketIoClient = null; }
        if (_mqttSession is not null) { await _mqttSession.DisposeAsync(); _mqttSession = null; }
        if (_kafkaClient is not null) { await _kafkaClient.DisposeAsync(); _kafkaClient = null; }
        if (_mcpClient is not null) { _mcpClient.Dispose(); _mcpClient = null; }
        if (_sseCts is not null) { await _sseCts.CancelAsync(); _sseCts.Dispose(); _sseCts = null; }
    }

    private static byte ParseQos(string qosLabel) => qosLabel.Contains('2') ? (byte)2 : qosLabel.Contains('1') ? (byte)1 : (byte)0;

    [RelayCommand] private void ToggleSubscriptions() => ShowSubscriptions = !ShowSubscriptions;
    [RelayCommand] private void ToggleSchema() => ShowSchema = !ShowSchema;
    [RelayCommand] private void GenerateExample() => Payload = """{ "shipmentId": "CMDU-008142", "includeEvents": true }""";
    [RelayCommand] private void Clear() { Messages.Clear(); FilterMessages(); }

    [RelayCommand]
    private async Task SendMessageAsync()
    {
        if (!IsConnected || string.IsNullOrWhiteSpace(Message)) return;
        try
        {
            switch (Kind)
            {
                case RequestProtocol.WebSocket when _wsSession is not null:
                    if (MessageFormat == "Hex")
                        await _wsSession.SendBinaryAsync(Convert.FromHexString(Message.Replace(" ", "")));
                    else
                        await _wsSession.SendTextAsync(Message);
                    break;
                case RequestProtocol.SocketIO when _socketIoClient is not null:
                    await _socketIoClient.EmitAsync(string.IsNullOrWhiteSpace(EndpointText) ? "message" : EndpointText, Message);
                    break;
                case RequestProtocol.Mqtt when _mqttSession is not null:
                    await _mqttSession.PublishAsync(Topic, Message, ParseQos(Qos), Retain);
                    break;
                case RequestProtocol.Mcp when _mcpClient is not null:
                {
                    var url = _getUrl();
                    var method = string.IsNullOrWhiteSpace(EndpointText) ? "tools/list" : EndpointText;
                    AppendMessage("Out", $"MCP {method}", Message);
                    var res = url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? await _mcpClient.SendHttpRpcAsync(url, method, Message)
                        : await _mcpClient.SendStdioRpcAsync(method, Message);
                    AppendMessage("In", $"MCP {method} response", res);
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            AppendMessage("In", "Send Error", ex.Message);
        }
    }
}

public sealed record ProtocolMessage(string Time, string Direction, string Summary, string Payload)
{
    public bool IsIncoming => Direction == "In";
    public string DirectionLabel => IsIncoming ? "↓  In" : "↑  Out";
    public string Size => $"{System.Text.Encoding.UTF8.GetByteCount(Payload)} B";
}
