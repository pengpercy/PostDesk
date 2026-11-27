using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PostDesk.Core.Models;

namespace PostDesk.Protocols.Grpc;

public sealed record ProtoField(int Number, string Name, string TypeName, bool IsRepeated);
public sealed record ProtoMessageType(string Name, List<ProtoField> Fields);
public sealed record ProtoRpcMethod(string Name, string InputType, string OutputType, bool ClientStreaming, bool ServerStreaming);
public sealed record ProtoServiceDef(string FullName, List<ProtoRpcMethod> Methods);

public sealed class ProtoSchema
{
    public string Package { get; set; } = string.Empty;
    public Dictionary<string, ProtoMessageType> Messages { get; } = new(StringComparer.Ordinal);
    public List<ProtoServiceDef> Services { get; } = [];
}

/// <summary>
/// 零反射 .proto 解析器 + Protobuf WireFormat 动态 JSON ↔ Binary 编解码器（100% NativeAOT 兼容）。
/// </summary>
public static partial class DynamicProtoCodec
{
    public static ProtoSchema ParseProto(string protoText)
    {
        var schema = new ProtoSchema();
        // 移除 // 与 /* */ 注释
        var cleaned = BlockCommentRegex().Replace(protoText, "");
        cleaned = LineCommentRegex().Replace(cleaned, "");

        var pkgMatch = PackageRegex().Match(cleaned);
        if (pkgMatch.Success) schema.Package = pkgMatch.Groups[1].Value.Trim();

        foreach (Match svcMatch in ServiceBlockRegex().Matches(cleaned))
        {
            var svcName = svcMatch.Groups[1].Value.Trim();
            var fullName = string.IsNullOrEmpty(schema.Package) ? svcName : $"{schema.Package}.{svcName}";
            var methods = new List<ProtoRpcMethod>();
            foreach (Match rpc in RpcRegex().Matches(svcMatch.Groups[2].Value))
            {
                methods.Add(new ProtoRpcMethod(
                    rpc.Groups[1].Value.Trim(),
                    rpc.Groups[3].Value.Trim(),
                    rpc.Groups[5].Value.Trim(),
                    !string.IsNullOrWhiteSpace(rpc.Groups[2].Value),
                    !string.IsNullOrWhiteSpace(rpc.Groups[4].Value)));
            }
            schema.Services.Add(new ProtoServiceDef(fullName, methods));
        }

        foreach (Match msgMatch in MessageBlockRegex().Matches(cleaned))
        {
            var msgName = msgMatch.Groups[1].Value.Trim();
            var fields = new List<ProtoField>();
            foreach (Match fld in FieldRegex().Matches(msgMatch.Groups[2].Value))
            {
                var modifier = fld.Groups[1].Value.Trim();
                var typeName = fld.Groups[2].Value.Trim();
                var name = fld.Groups[3].Value.Trim();
                if (int.TryParse(fld.Groups[4].Value.Trim(), out var num))
                    fields.Add(new ProtoField(num, name, typeName, modifier == "repeated"));
            }
            schema.Messages[msgName] = new ProtoMessageType(msgName, fields);
        }

        return schema;
    }

    public static byte[] EncodeJsonToProtobuf(string json, ProtoMessageType? messageType, ProtoSchema? schema = null)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return [];
        using var ms = new MemoryStream();
        EncodeObject(ms, doc.RootElement, messageType, schema);
        return ms.ToArray();
    }

    public static string DecodeProtobufToJson(byte[] bytes, ProtoMessageType? messageType, ProtoSchema? schema = null)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            var offset = 0;
            while (offset < bytes.Length)
            {
                var tag = ReadVarint(bytes, ref offset);
                var fieldNumber = (int)(tag >> 3);
                var wireType = (int)(tag & 0x7);
                var field = messageType?.Fields.FirstOrDefault(f => f.Number == fieldNumber);
                var propName = field?.Name ?? $"field_{fieldNumber}";

                switch (wireType)
                {
                    case 0: // Varint
                    {
                        var val = ReadVarint(bytes, ref offset);
                        if (field?.TypeName == "bool")
                            writer.WriteBoolean(propName, val != 0);
                        else
                            writer.WriteNumber(propName, (long)val);
                        break;
                    }
                    case 1: // 64-bit
                    {
                        var bits = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(offset, 8));
                        offset += 8;
                        if (field?.TypeName == "double")
                            writer.WriteNumber(propName, BitConverter.UInt64BitsToDouble(bits));
                        else
                            writer.WriteNumber(propName, bits);
                        break;
                    }
                    case 2: // Length-delimited
                    {
                        var len = (int)ReadVarint(bytes, ref offset);
                        var slice = bytes.AsSpan(offset, len);
                        offset += len;
                        if (field is not null && schema is not null && schema.Messages.TryGetValue(field.TypeName, out var nested))
                        {
                            var nestedJson = DecodeProtobufToJson(slice.ToArray(), nested, schema);
                            writer.WritePropertyName(propName);
                            using var nestedDoc = JsonDocument.Parse(nestedJson);
                            nestedDoc.RootElement.WriteTo(writer);
                        }
                        else if (field?.TypeName == "bytes")
                        {
                            writer.WriteString(propName, Convert.ToBase64String(slice));
                        }
                        else
                        {
                            writer.WriteString(propName, Encoding.UTF8.GetString(slice));
                        }
                        break;
                    }
                    case 5: // 32-bit
                    {
                        var bits = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
                        offset += 4;
                        if (field?.TypeName == "float")
                            writer.WriteNumber(propName, BitConverter.UInt32BitsToSingle(bits));
                        else
                            writer.WriteNumber(propName, bits);
                        break;
                    }
                    default:
                        offset = bytes.Length;
                        break;
                }
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void EncodeObject(Stream ms, JsonElement obj, ProtoMessageType? messageType, ProtoSchema? schema)
    {
        var fallbackFieldNum = 1;
        foreach (var prop in obj.EnumerateObject())
        {
            var field = messageType?.Fields.FirstOrDefault(f =>
                string.Equals(f.Name, prop.Name, StringComparison.OrdinalIgnoreCase));
            var fieldNum = field?.Number ?? fallbackFieldNum++;
            var typeName = field?.TypeName ?? InferType(prop.Value);

            if (prop.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in prop.Value.EnumerateArray())
                    EncodeField(ms, fieldNum, typeName, item, schema);
            }
            else
            {
                EncodeField(ms, fieldNum, typeName, prop.Value, schema);
            }
        }
    }

    private static void EncodeField(Stream ms, int fieldNum, string typeName, JsonElement value, ProtoSchema? schema)
    {
        switch (typeName)
        {
            case "bool":
                WriteVarint(ms, ((ulong)fieldNum << 3) | 0);
                WriteVarint(ms, value.ValueKind == JsonValueKind.True ? 1UL : 0UL);
                break;
            case "int32" or "int64" or "uint32" or "uint64" or "sint32" or "sint64" or "enum":
                WriteVarint(ms, ((ulong)fieldNum << 3) | 0);
                WriteVarint(ms, unchecked((ulong)(value.TryGetInt64(out var n) ? n : 0L)));
                break;
            case "double":
                WriteVarint(ms, ((ulong)fieldNum << 3) | 1);
                Span<byte> buf8 = stackalloc byte[8];
                BinaryPrimitives.WriteDoubleLittleEndian(buf8, value.TryGetDouble(out var d) ? d : 0d);
                ms.Write(buf8);
                break;
            case "float":
                WriteVarint(ms, ((ulong)fieldNum << 3) | 5);
                Span<byte> buf4 = stackalloc byte[4];
                BinaryPrimitives.WriteSingleLittleEndian(buf4, value.TryGetSingle(out var f) ? f : 0f);
                ms.Write(buf4);
                break;
            case "bytes":
            {
                var raw = value.ValueKind == JsonValueKind.String ? Convert.FromBase64String(value.GetString() ?? "") : [];
                WriteVarint(ms, ((ulong)fieldNum << 3) | 2);
                WriteVarint(ms, (ulong)raw.Length);
                ms.Write(raw);
                break;
            }
            default:
            {
                if (value.ValueKind == JsonValueKind.Object)
                {
                    using var nestedMs = new MemoryStream();
                    ProtoMessageType? nestedType = null;
                    schema?.Messages.TryGetValue(typeName, out nestedType);
                    EncodeObject(nestedMs, value, nestedType, schema);
                    var nestedBytes = nestedMs.ToArray();
                    WriteVarint(ms, ((ulong)fieldNum << 3) | 2);
                    WriteVarint(ms, (ulong)nestedBytes.Length);
                    ms.Write(nestedBytes);
                }
                else
                {
                    var str = value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.ToString();
                    var bytes = Encoding.UTF8.GetBytes(str);
                    WriteVarint(ms, ((ulong)fieldNum << 3) | 2);
                    WriteVarint(ms, (ulong)bytes.Length);
                    ms.Write(bytes);
                }
                break;
            }
        }
    }

    private static string InferType(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True or JsonValueKind.False => "bool",
        JsonValueKind.Number => value.TryGetInt64(out _) ? "int64" : "double",
        JsonValueKind.Object => "message",
        _ => "string"
    };

    private static void WriteVarint(Stream s, ulong value)
    {
        while (value >= 0x80)
        {
            s.WriteByte((byte)((value & 0x7F) | 0x80));
            value >>= 7;
        }
        s.WriteByte((byte)value);
    }

    private static ulong ReadVarint(byte[] bytes, ref int offset)
    {
        ulong result = 0;
        var shift = 0;
        while (offset < bytes.Length)
        {
            var b = bytes[offset++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
        }
        return result;
    }

    [GeneratedRegex(@"/\*[\s\S]*?\*/")]
    private static partial Regex BlockCommentRegex();

    [GeneratedRegex(@"//[^\r\n]*")]
    private static partial Regex LineCommentRegex();

    [GeneratedRegex(@"\bpackage\s+([A-Za-z0-9_.]+)\s*;")]
    private static partial Regex PackageRegex();

    [GeneratedRegex(@"\bservice\s+([A-Za-z0-9_]+)\s*\{([^}]*)\}")]
    private static partial Regex ServiceBlockRegex();

    [GeneratedRegex(@"\brpc\s+([A-Za-z0-9_]+)\s*\(\s*(stream\s+)?([A-Za-z0-9_.]+)\s*\)\s*returns\s*\(\s*(stream\s+)?([A-Za-z0-9_.]+)\s*\)")]
    private static partial Regex RpcRegex();

    [GeneratedRegex(@"\bmessage\s+([A-Za-z0-9_]+)\s*\{([^}]*)\}")]
    private static partial Regex MessageBlockRegex();

    [GeneratedRegex(@"(?:(repeated|optional)\s+)?([A-Za-z0-9_.]+)\s+([A-Za-z0-9_]+)\s*=\s*(\d+)\s*;")]
    private static partial Regex FieldRegex();
}

public sealed record GrpcCallResult(int GrpcStatus, string GrpcMessage, List<string> ResponseJsonMessages, string? ErrorMessage = null);

/// <summary>
/// 基于 HTTP/2 的零反射动态 gRPC 客户端（支持 Unary 与 Server Streaming）。
/// </summary>
public sealed class GrpcDynamicClient
{
    public async Task<GrpcCallResult> InvokeAsync(
        string endpointUrl,
        string serviceFullName,
        string methodName,
        string payloadJson,
        IEnumerable<KeyValueItem>? metadata = null,
        ProtoSchema? schema = null,
        bool verifySsl = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var httpUrl = endpointUrl.Trim();
            if (httpUrl.StartsWith("grpcs://", StringComparison.OrdinalIgnoreCase))
                httpUrl = "https://" + httpUrl[8..];
            else if (httpUrl.StartsWith("grpc://", StringComparison.OrdinalIgnoreCase))
                httpUrl = "http://" + httpUrl[7..];
            else if (!httpUrl.Contains("://", StringComparison.Ordinal))
                httpUrl = "https://" + httpUrl;

            var uri = new Uri($"{httpUrl.TrimEnd('/')}/{serviceFullName}/{methodName}");
            ProtoMessageType? inputType = null;
            ProtoMessageType? outputType = null;
            if (schema is not null)
            {
                var rpc = schema.Services.FirstOrDefault(s => s.FullName == serviceFullName)?
                    .Methods.FirstOrDefault(m => m.Name == methodName);
                if (rpc is not null)
                {
                    schema.Messages.TryGetValue(rpc.InputType, out inputType);
                    schema.Messages.TryGetValue(rpc.OutputType, out outputType);
                }
            }

            var protoBytes = DynamicProtoCodec.EncodeJsonToProtobuf(payloadJson, inputType, schema);
            var framed = new byte[5 + protoBytes.Length];
            framed[0] = 0; // uncompressed
            BinaryPrimitives.WriteUInt32BigEndian(framed.AsSpan(1, 4), (uint)protoBytes.Length);
            protoBytes.CopyTo(framed, 5);

            using var handler = new SocketsHttpHandler { EnableMultipleHttp2Connections = true };
            if (!verifySsl)
                handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;

            using var client = new HttpClient(handler);
            using var req = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Content = new ByteArrayContent(framed)
            };
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
            req.Headers.TryAddWithoutValidation("TE", "trailers");

            if (metadata is not null)
            {
                foreach (var m in metadata.Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.Key)))
                    req.Headers.TryAddWithoutValidation(m.Key, m.Value);
            }

            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var resBytes = await res.Content.ReadAsByteArrayAsync(cancellationToken);

            var messages = new List<string>();
            var offset = 0;
            while (offset + 5 <= resBytes.Length)
            {
                var len = (int)BinaryPrimitives.ReadUInt32BigEndian(resBytes.AsSpan(offset + 1, 4));
                offset += 5;
                if (offset + len > resBytes.Length) break;
                var msgBytes = resBytes.AsSpan(offset, len).ToArray();
                offset += len;
                messages.Add(DynamicProtoCodec.DecodeProtobufToJson(msgBytes, outputType, schema));
            }

            var statusStr = res.TrailingHeaders.TryGetValues("grpc-status", out var sv) ? sv.FirstOrDefault()
                : res.Headers.TryGetValues("grpc-status", out var hv) ? hv.FirstOrDefault() : "0";
            var msgStr = res.TrailingHeaders.TryGetValues("grpc-message", out var mv) ? mv.FirstOrDefault()
                : res.Headers.TryGetValues("grpc-message", out var hmv) ? hmv.FirstOrDefault() : "OK";

            int.TryParse(statusStr, out var grpcStatus);
            return new GrpcCallResult(grpcStatus, Uri.UnescapeDataString(msgStr ?? "OK"), messages);
        }
        catch (Exception ex)
        {
            return new GrpcCallResult(2, "UNKNOWN", [], ex.Message);
        }
    }
}
