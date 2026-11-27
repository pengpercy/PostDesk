using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using PostDesk.Core.Models;

namespace PostDesk.Protocols.SocketIO;

public sealed record SocketIOEventEntry(DateTimeOffset Timestamp, bool IsIncoming, string EventName, string Payload);

/// <summary>
/// 原生 Engine.IO / Socket.IO (v2/v3/v4) 协议客户端（零反射，兼容 NativeAOT）。
/// </summary>
public sealed class SocketIOClient : IAsyncDisposable
{
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _cts;
    private int _eioVersion = 4;

    public bool IsConnected => _socket?.State == WebSocketState.Open;
    public event Action<SocketIOEventEntry>? EventReceived;
    public event Action<string>? Disconnected;

    public async Task ConnectAsync(
        string baseUrl,
        string path = "/socket.io/",
        int eioVersion = 4,
        IEnumerable<KeyValueItem>? headers = null,
        CancellationToken cancellationToken = default)
    {
        await DisconnectAsync();
        _eioVersion = eioVersion is 3 or 4 ? eioVersion : 4;

        var wsUrl = BuildSocketIOUrl(baseUrl, path, _eioVersion);
        _socket = new ClientWebSocket();
        if (headers is not null)
        {
            foreach (var h in headers.Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.Key)))
                _socket.Options.SetRequestHeader(h.Key, h.Value);
        }

        await _socket.ConnectAsync(new Uri(wsUrl), cancellationToken);
        EventReceived?.Invoke(new SocketIOEventEntry(DateTimeOffset.Now, true, "connect", $"Connected ({wsUrl})"));

        // Engine.IO v4 需要客户端发送 "40" 完成默认 Namespace 连接
        if (_eioVersion >= 4)
            await SendRawAsync("40", cancellationToken);

        _cts = new CancellationTokenSource();
        _ = Task.Run(() => ReceiveLoopAsync(_socket, _cts.Token));
    }

    public async Task EmitAsync(string eventName, string payloadJson, CancellationToken cancellationToken = default)
    {
        var encodedEvent = JsonEncodedText.Encode(eventName).ToString();
        var payload = string.IsNullOrWhiteSpace(payloadJson) ? "null" : payloadJson.Trim();
        var frame = $"42[\"{encodedEvent}\",{payload}]";
        await SendRawAsync(frame, cancellationToken);
        EventReceived?.Invoke(new SocketIOEventEntry(DateTimeOffset.Now, false, eventName, payload));
    }

    public static string BuildSocketIOUrl(string baseUrl, string path = "/socket.io/", int eioVersion = 4)
    {
        var normalized = baseUrl.Trim();
        if (normalized.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            normalized = "wss://" + normalized[8..];
        else if (normalized.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            normalized = "ws://" + normalized[7..];
        else if (!normalized.Contains("://", StringComparison.Ordinal))
            normalized = "wss://" + normalized;

        normalized = normalized.TrimEnd('/');
        var cleanPath = "/" + path.Trim('/') + "/";
        return $"{normalized}{cleanPath}?EIO={eioVersion}&transport=websocket";
    }

    public static (string EventName, string Payload)? TryParseSocketIOEventFrame(string frame)
    {
        if (!frame.StartsWith("42", StringComparison.Ordinal)) return null;
        var idx = frame.IndexOf('[');
        if (idx < 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(frame[idx..]);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return null;
            var eventName = doc.RootElement[0].GetString() ?? "message";
            var payload = doc.RootElement.GetArrayLength() > 1 ? doc.RootElement[1].GetRawText() : "";
            return (eventName, payload);
        }
        catch
        {
            return null;
        }
    }

    private async Task SendRawAsync(string frame, CancellationToken ct)
    {
        if (_socket is null || _socket.State != WebSocketState.Open)
            throw new InvalidOperationException("Socket.IO is not connected.");
        await _socket.SendAsync(Encoding.UTF8.GetBytes(frame), WebSocketMessageType.Text, true, ct);
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                ms.SetLength(0);
                WebSocketReceiveResult res;
                do
                {
                    res = await socket.ReceiveAsync(buffer, ct);
                    if (res.MessageType == WebSocketMessageType.Close)
                    {
                        Disconnected?.Invoke(res.CloseStatusDescription ?? "Closed");
                        return;
                    }
                    ms.Write(buffer, 0, res.Count);
                } while (!res.EndOfMessage);

                var text = Encoding.UTF8.GetString(ms.ToArray());
                if (text == "2") // Engine.IO ping -> respond with pong "3"
                {
                    await SendRawAsync("3", ct);
                    continue;
                }

                if (TryParseSocketIOEventFrame(text) is { } parsed)
                {
                    EventReceived?.Invoke(new SocketIOEventEntry(DateTimeOffset.Now, true, parsed.EventName, parsed.Payload));
                }
                else
                {
                    EventReceived?.Invoke(new SocketIOEventEntry(DateTimeOffset.Now, true, "frame", text));
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Disconnected?.Invoke(ex.Message); }
    }

    public async Task DisconnectAsync()
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync();
            _cts.Dispose();
            _cts = null;
        }
        if (_socket is not null)
        {
            if (_socket.State == WebSocketState.Open)
            {
                try { await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closed", CancellationToken.None); }
                catch { }
            }
            _socket.Dispose();
            _socket = null;
        }
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());
}
