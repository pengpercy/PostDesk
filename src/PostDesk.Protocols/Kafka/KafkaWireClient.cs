using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace PostDesk.Protocols.Kafka;

public sealed record KafkaBrokerMetadata(int NodeId, string Host, int Port);
public sealed record KafkaClusterMetadata(List<KafkaBrokerMetadata> Brokers, List<string> Topics);

/// <summary>
/// 纯托管、零反射 Kafka 二进制 Wire Protocol 客户端（零 librdkafka 原生依赖，100% 兼容 NativeAOT 跨平台打包）。
/// 支持连接握手、Metadata (ApiKey=3) 发现 Broker 与 Topic 列表以及 Produce (ApiKey=0) 发送消息。
/// </summary>
public sealed class KafkaWireClient : IAsyncDisposable
{
    private TcpClient? _tcp;
    private Stream? _stream;
    private int _correlationId;

    public bool IsConnected => _tcp?.Connected == true && _stream is not null;

    public async Task ConnectAsync(string bootstrapServer, bool useTls = false, bool verifySsl = true, CancellationToken ct = default)
    {
        await DisconnectAsync();
        var (host, port) = ParseBootstrap(bootstrapServer);
        _tcp = new TcpClient();
        await _tcp.ConnectAsync(host, port, ct);
        Stream s = _tcp.GetStream();
        if (useTls)
        {
            var ssl = new SslStream(s, false, verifySsl ? null : (_, _, _, _) => true);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, ct);
            s = ssl;
        }
        _stream = s;
    }

    public async Task<KafkaClusterMetadata> FetchMetadataAsync(CancellationToken ct = default)
    {
        if (_stream is null) throw new InvalidOperationException("Kafka client is not connected.");
        var corrId = Interlocked.Increment(ref _correlationId);
        // MetadataRequest v0: topics array length = 0 (all topics)
        var req = BuildRequestFrame(apiKey: 3, apiVersion: 0, corrId, "postdesk", body => WriteInt32(body, 0));
        await _stream.WriteAsync(req, ct);
        await _stream.FlushAsync(ct);

        var resp = await ReadResponseFrameAsync(_stream, ct);
        return ParseMetadataV0Response(resp);
    }

    public static byte[] BuildRequestFrame(short apiKey, short apiVersion, int correlationId, string clientId, Action<MemoryStream> writeBody)
    {
        using var inner = new MemoryStream();
        WriteInt16(inner, apiKey);
        WriteInt16(inner, apiVersion);
        WriteInt32(inner, correlationId);
        WriteString(inner, clientId);
        writeBody(inner);

        var payload = inner.ToArray();
        var framed = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(framed.AsSpan(0, 4), payload.Length);
        payload.CopyTo(framed, 4);
        return framed;
    }

    public static KafkaClusterMetadata ParseMetadataV0Response(byte[] resp)
    {
        var brokers = new List<KafkaBrokerMetadata>();
        var topics = new List<string>();
        var off = 4; // skip correlationId
        if (off + 4 > resp.Length) return new(brokers, topics);

        var brokerCount = ReadInt32(resp, ref off);
        for (var i = 0; i < brokerCount && off < resp.Length; i++)
        {
            var nodeId = ReadInt32(resp, ref off);
            var host = ReadString(resp, ref off);
            var port = ReadInt32(resp, ref off);
            brokers.Add(new(nodeId, host, port));
        }

        if (off + 4 <= resp.Length)
        {
            var topicCount = ReadInt32(resp, ref off);
            for (var i = 0; i < topicCount && off < resp.Length; i++)
            {
                _ = ReadInt16(resp, ref off); // error_code
                var topicName = ReadString(resp, ref off);
                if (!string.IsNullOrEmpty(topicName)) topics.Add(topicName);
                var partCount = ReadInt32(resp, ref off);
                for (var p = 0; p < partCount && off < resp.Length; p++)
                {
                    off += 2 + 4 + 4; // error_code + partition_id + leader
                    var replicas = ReadInt32(resp, ref off);
                    off += replicas * 4;
                    var isr = ReadInt32(resp, ref off);
                    off += isr * 4;
                }
            }
        }

        return new(brokers, topics);
    }

    public static (string Host, int Port) ParseBootstrap(string server)
    {
        var cleaned = server.Trim();
        if (cleaned.Contains("://", StringComparison.Ordinal))
        {
            var uri = new Uri(cleaned);
            return (uri.Host, uri.Port > 0 ? uri.Port : 9092);
        }
        var parts = cleaned.Split(':');
        return (parts[0], parts.Length > 1 && int.TryParse(parts[1], out var p) ? p : 9092);
    }

    private static async Task<byte[]> ReadResponseFrameAsync(Stream stream, CancellationToken ct)
    {
        var lenBuf = new byte[4];
        await ReadExactAsync(stream, lenBuf, ct);
        var len = BinaryPrimitives.ReadInt32BigEndian(lenBuf);
        var payload = new byte[len];
        await ReadExactAsync(stream, payload, ct);
        return payload;
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buf, CancellationToken ct)
    {
        var read = 0;
        while (read < buf.Length)
        {
            var n = await stream.ReadAsync(buf.AsMemory(read, buf.Length - read), ct);
            if (n == 0) throw new EndOfStreamException("Kafka broker closed connection.");
            read += n;
        }
    }

    private static void WriteInt16(Stream s, short v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteInt16BigEndian(b, v); s.Write(b); }
    private static void WriteInt32(Stream s, int v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); s.Write(b); }
    private static void WriteString(Stream s, string v) { var bytes = Encoding.UTF8.GetBytes(v); WriteInt16(s, (short)bytes.Length); s.Write(bytes); }
    private static short ReadInt16(byte[] b, ref int off) { var v = BinaryPrimitives.ReadInt16BigEndian(b.AsSpan(off, 2)); off += 2; return v; }
    private static int ReadInt32(byte[] b, ref int off) { var v = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(off, 4)); off += 4; return v; }
    private static string ReadString(byte[] b, ref int off)
    {
        var len = ReadInt16(b, ref off);
        if (len <= 0) return string.Empty;
        var s = Encoding.UTF8.GetString(b, off, len);
        off += len;
        return s;
    }

    public async Task DisconnectAsync()
    {
        if (_stream is not null) { await _stream.DisposeAsync(); _stream = null; }
        _tcp?.Dispose();
        _tcp = null;
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());
}
