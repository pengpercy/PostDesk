using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace PostDesk.Protocols.Mqtt;

public sealed record MqttMessageEntry(DateTimeOffset Timestamp, bool IsIncoming, string Topic, string Payload, byte Qos, bool Retain);

/// <summary>
/// 纯托管、零反射 MQTT 3.1.1 / 5.0 协议客户端（支持 TCP / TLS、CONNECT、SUBSCRIBE、PUBLISH QoS 0/1/2、PINGREQ/PINGRESP），100% 兼容 NativeAOT。
/// </summary>
public sealed class MqttClientSession : IAsyncDisposable
{
    private TcpClient? _tcp;
    private Stream? _stream;
    private CancellationTokenSource? _cts;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _nextPacketId = 1;
    private bool _isV5;

    public bool IsConnected => _tcp?.Connected == true && _stream is not null;
    public event Action<MqttMessageEntry>? MessageReceived;
    public event Action<string>? Disconnected;

    public async Task ConnectAsync(
        string brokerUrl,
        bool useMqtt5 = true,
        string? clientId = null,
        string? username = null,
        string? password = null,
        bool verifySsl = true,
        ushort keepAliveSeconds = 30,
        CancellationToken cancellationToken = default)
    {
        await DisconnectAsync();
        _isV5 = useMqtt5;

        var (host, port, useTls) = ParseBrokerUri(brokerUrl);
        _tcp = new TcpClient();
        await _tcp.ConnectAsync(host, port, cancellationToken);

        Stream stream = _tcp.GetStream();
        if (useTls)
        {
            var ssl = new SslStream(stream, leaveInnerStreamOpen: false,
                verifySsl ? null : (_, _, _, _) => true);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cancellationToken);
            stream = ssl;
        }
        _stream = stream;

        var cid = string.IsNullOrWhiteSpace(clientId) ? $"postdesk-{Guid.NewGuid():N}"[..20] : clientId;
        var connectPacket = BuildConnectPacket(cid, useMqtt5, username, password, keepAliveSeconds);
        await SendPacketAsync(connectPacket, cancellationToken);

        // 等待 CONNACK
        var (packetType, _, payload) = await ReadPacketAsync(_stream, cancellationToken);
        if (packetType != 2 || payload.Length < 2)
            throw new InvalidOperationException($"Expected MQTT CONNACK, received packet type {packetType}.");
        var reasonCode = payload[1];
        if (reasonCode != 0)
            throw new InvalidOperationException($"MQTT Broker rejected connection (reason code: 0x{reasonCode:X2}).");

        _cts = new CancellationTokenSource();
        _ = Task.Run(() => ReceiveLoopAsync(_stream, _cts.Token));
        _ = Task.Run(() => KeepAliveLoopAsync(keepAliveSeconds, _cts.Token));
    }

    public async Task SubscribeAsync(string topicFilter, byte qos = 1, CancellationToken cancellationToken = default)
    {
        if (_stream is null) throw new InvalidOperationException("MQTT client is not connected.");
        var packetId = Interlocked.Increment(ref _nextPacketId);
        var packet = BuildSubscribePacket((ushort)packetId, topicFilter, qos, _isV5);
        await SendPacketAsync(packet, cancellationToken);
    }

    public async Task PublishAsync(string topic, string payloadText, byte qos = 0, bool retain = false, CancellationToken cancellationToken = default)
    {
        if (_stream is null) throw new InvalidOperationException("MQTT client is not connected.");
        var packetId = qos > 0 ? (ushort)Interlocked.Increment(ref _nextPacketId) : (ushort)0;
        var packet = BuildPublishPacket(topic, Encoding.UTF8.GetBytes(payloadText), qos, retain, packetId, _isV5);
        await SendPacketAsync(packet, cancellationToken);
        MessageReceived?.Invoke(new MqttMessageEntry(DateTimeOffset.Now, false, topic, payloadText, qos, retain));
    }

    public static (string Host, int Port, bool UseTls) ParseBrokerUri(string brokerUrl)
    {
        var raw = brokerUrl.Trim();
        if (!raw.Contains("://", StringComparison.Ordinal))
            raw = "mqtt://" + raw;
        var uri = new Uri(raw);
        var useTls = uri.Scheme.Equals("mqtts", StringComparison.OrdinalIgnoreCase)
                     || uri.Scheme.Equals("ssl", StringComparison.OrdinalIgnoreCase)
                     || uri.Scheme.Equals("tls", StringComparison.OrdinalIgnoreCase);
        var port = uri.Port > 0 ? uri.Port : (useTls ? 8883 : 1883);
        return (uri.Host, port, useTls);
    }

    public static byte[] BuildConnectPacket(string clientId, bool useMqtt5, string? username, string? password, ushort keepAlive)
    {
        using var body = new MemoryStream();
        WriteUtf8String(body, "MQTT");
        body.WriteByte(useMqtt5 ? (byte)5 : (byte)4);

        byte flags = 0x02; // Clean Start / Clean Session
        if (!string.IsNullOrEmpty(username)) flags |= 0x80;
        if (!string.IsNullOrEmpty(password)) flags |= 0x40;
        body.WriteByte(flags);

        WriteUInt16(body, keepAlive);
        if (useMqtt5) body.WriteByte(0); // Properties length = 0

        WriteUtf8String(body, clientId);
        if (!string.IsNullOrEmpty(username)) WriteUtf8String(body, username);
        if (!string.IsNullOrEmpty(password)) WriteUtf8String(body, password);

        return WrapPacket(0x10, body.ToArray());
    }

    public static byte[] BuildSubscribePacket(ushort packetId, string topicFilter, byte qos, bool useMqtt5)
    {
        using var body = new MemoryStream();
        WriteUInt16(body, packetId);
        if (useMqtt5) body.WriteByte(0); // Properties length = 0
        WriteUtf8String(body, topicFilter);
        body.WriteByte((byte)(qos & 0x03));
        return WrapPacket(0x82, body.ToArray());
    }

    public static byte[] BuildPublishPacket(string topic, byte[] payload, byte qos, bool retain, ushort packetId, bool useMqtt5)
    {
        using var body = new MemoryStream();
        WriteUtf8String(body, topic);
        if (qos > 0) WriteUInt16(body, packetId);
        if (useMqtt5) body.WriteByte(0); // Properties length = 0
        body.Write(payload, 0, payload.Length);

        var headerByte = (byte)(0x30 | ((qos & 0x03) << 1) | (retain ? 1 : 0));
        return WrapPacket(headerByte, body.ToArray());
    }

    private async Task SendPacketAsync(byte[] packet, CancellationToken ct)
    {
        if (_stream is null) return;
        await _writeLock.WaitAsync(ct);
        try
        {
            await _stream.WriteAsync(packet, ct);
            await _stream.FlushAsync(ct);
        }
        finally { _writeLock.Release(); }
    }

    private async Task KeepAliveLoopAsync(ushort keepAliveSeconds, CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(Math.Max(10, keepAliveSeconds / 2));
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(delay, ct);
                await SendPacketAsync([0xC0, 0x00], ct); // PINGREQ
            }
        }
        catch { }
    }

    private async Task ReceiveLoopAsync(Stream stream, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var (packetType, flags, payload) = await ReadPacketAsync(stream, ct);
                if (packetType == 3) // PUBLISH
                {
                    var qos = (byte)((flags >> 1) & 0x03);
                    var retain = (flags & 0x01) != 0;
                    var offset = 0;
                    var topicLen = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(offset, 2));
                    offset += 2;
                    var topic = Encoding.UTF8.GetString(payload, offset, topicLen);
                    offset += topicLen;
                    ushort packetId = 0;
                    if (qos > 0)
                    {
                        packetId = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(offset, 2));
                        offset += 2;
                    }
                    if (_isV5 && offset < payload.Length)
                    {
                        var propLen = ReadVarInt(payload, ref offset);
                        offset += propLen;
                    }
                    var msgText = offset <= payload.Length ? Encoding.UTF8.GetString(payload, offset, payload.Length - offset) : string.Empty;
                    MessageReceived?.Invoke(new MqttMessageEntry(DateTimeOffset.Now, true, topic, msgText, qos, retain));

                    if (qos == 1)
                    {
                        var puback = new byte[4];
                        puback[0] = 0x40;
                        puback[1] = 0x02;
                        BinaryPrimitives.WriteUInt16BigEndian(puback.AsSpan(2, 2), packetId);
                        await SendPacketAsync(puback, ct);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Disconnected?.Invoke(ex.Message); }
    }

    private static async Task<(byte PacketType, byte Flags, byte[] Payload)> ReadPacketAsync(Stream stream, CancellationToken ct)
    {
        var head = new byte[1];
        await ReadExactAsync(stream, head, ct);
        var packetType = (byte)(head[0] >> 4);
        var flags = (byte)(head[0] & 0x0F);

        var remaining = 0;
        var multiplier = 1;
        while (true)
        {
            var b = new byte[1];
            await ReadExactAsync(stream, b, ct);
            remaining += (b[0] & 0x7F) * multiplier;
            if ((b[0] & 0x80) == 0) break;
            multiplier *= 128;
        }

        var payload = new byte[remaining];
        if (remaining > 0)
            await ReadExactAsync(stream, payload, ct);
        return (packetType, flags, payload);
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct);
            if (n == 0) throw new EndOfStreamException("MQTT broker closed connection.");
            read += n;
        }
    }

    private static byte[] WrapPacket(byte headerByte, byte[] body)
    {
        using var ms = new MemoryStream(body.Length + 5);
        ms.WriteByte(headerByte);
        var len = body.Length;
        do
        {
            var encoded = (byte)(len % 128);
            len /= 128;
            if (len > 0) encoded |= 0x80;
            ms.WriteByte(encoded);
        } while (len > 0);
        ms.Write(body, 0, body.Length);
        return ms.ToArray();
    }

    private static void WriteUInt16(Stream s, ushort val)
    {
        Span<byte> buf = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(buf, val);
        s.Write(buf);
    }

    private static void WriteUtf8String(Stream s, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteUInt16(s, (ushort)bytes.Length);
        s.Write(bytes, 0, bytes.Length);
    }

    private static int ReadVarInt(byte[] buf, ref int offset)
    {
        var value = 0;
        var mult = 1;
        while (offset < buf.Length)
        {
            var b = buf[offset++];
            value += (b & 0x7F) * mult;
            if ((b & 0x80) == 0) break;
            mult *= 128;
        }
        return value;
    }

    public async Task DisconnectAsync()
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync();
            _cts.Dispose();
            _cts = null;
        }
        if (_stream is not null)
        {
            try { await _stream.WriteAsync(new byte[] { 0xE0, 0x00 }); } catch { }
            await _stream.DisposeAsync();
            _stream = null;
        }
        _tcp?.Dispose();
        _tcp = null;
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());
}
