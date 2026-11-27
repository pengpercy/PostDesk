using System.Net.WebSockets;
using System.Text;
using PostDesk.Core.Models;

namespace PostDesk.Protocols.WebSocket;

public enum SocketMessageDirection
{
    Sent,
    Received,
    System
}

public sealed record SocketMessageEntry(
    DateTimeOffset Timestamp,
    SocketMessageDirection Direction,
    bool IsBinary,
    string Text,
    byte[] RawBytes);

/// <summary>
/// 原生 WebSocket 双向会话管理器（零反射，兼容 NativeAOT）。
/// </summary>
public sealed class WebSocketSession : IAsyncDisposable
{
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _receiveCts;

    public bool IsConnected => _socket?.State == WebSocketState.Open;

    public event Action<SocketMessageEntry>? MessageReceived;
    public event Action<string>? Disconnected;

    public async Task ConnectAsync(
        string url,
        IEnumerable<KeyValueItem>? headers = null,
        IEnumerable<string>? subProtocols = null,
        CancellationToken cancellationToken = default)
    {
        await DisconnectAsync();

        _socket = new ClientWebSocket();
        if (headers is not null)
        {
            foreach (var h in headers.Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.Key)))
                _socket.Options.SetRequestHeader(h.Key, h.Value);
        }
        if (subProtocols is not null)
        {
            foreach (var sp in subProtocols.Where(s => !string.IsNullOrWhiteSpace(s)))
                _socket.Options.AddSubProtocol(sp);
        }

        await _socket.ConnectAsync(new Uri(url), cancellationToken);
        MessageReceived?.Invoke(new SocketMessageEntry(DateTimeOffset.Now, SocketMessageDirection.System, false, $"Connected to {url}", []));

        _receiveCts = new CancellationTokenSource();
        _ = Task.Run(() => ReceiveLoopAsync(_socket, _receiveCts.Token));
    }

    public async Task SendTextAsync(string text, CancellationToken cancellationToken = default)
    {
        if (_socket is null || _socket.State != WebSocketState.Open)
            throw new InvalidOperationException("WebSocket is not connected.");

        var bytes = Encoding.UTF8.GetBytes(text);
        await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
        MessageReceived?.Invoke(new SocketMessageEntry(DateTimeOffset.Now, SocketMessageDirection.Sent, false, text, bytes));
    }

    public async Task SendBinaryAsync(byte[] data, CancellationToken cancellationToken = default)
    {
        if (_socket is null || _socket.State != WebSocketState.Open)
            throw new InvalidOperationException("WebSocket is not connected.");

        await _socket.SendAsync(data, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken);
        MessageReceived?.Invoke(new SocketMessageEntry(DateTimeOffset.Now, SocketMessageDirection.Sent, true, Convert.ToHexString(data), data));
    }

    public async Task DisconnectAsync()
    {
        if (_receiveCts is not null)
        {
            await _receiveCts.CancelAsync();
            _receiveCts.Dispose();
            _receiveCts = null;
        }
        if (_socket is not null)
        {
            if (_socket.State == WebSocketState.Open)
            {
                try { await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closed by user", CancellationToken.None); }
                catch { /* ignore */ }
            }
            _socket.Dispose();
            _socket = null;
        }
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
                        Disconnected?.Invoke(res.CloseStatusDescription ?? "Remote closed connection.");
                        return;
                    }
                    ms.Write(buffer, 0, res.Count);
                } while (!res.EndOfMessage);

                var payload = ms.ToArray();
                var isBinary = res.MessageType == WebSocketMessageType.Binary;
                var text = isBinary ? Convert.ToHexString(payload) : Encoding.UTF8.GetString(payload);
                MessageReceived?.Invoke(new SocketMessageEntry(DateTimeOffset.Now, SocketMessageDirection.Received, isBinary, text, payload));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Disconnected?.Invoke(ex.Message);
        }
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());
}
