using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PostDesk.Core.Tools;

public enum ToolboxKind
{
    Base64,
    Url,
    Jwt,
    JsonEscape,
    Unicode,
    Hash,
    Hmac,
    Aes,
    JsonFormat,
    XmlFormat,
    Hex,
    Timestamp,
    Uuid,
    Regex
}

public sealed class ToolboxTreeNode
{
    public string Key { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string TypeBadge { get; init; } = string.Empty;
    public List<ToolboxTreeNode> Children { get; init; } = [];
    public string Display => string.IsNullOrEmpty(Key)
        ? $"{Value} {TypeBadge}".Trim()
        : string.IsNullOrEmpty(Value) ? $"{Key} {TypeBadge}".Trim() : $"{Key}: {Value}";
}

public readonly record struct ToolboxResult(bool Success, string Output, string? Info = null, string? Error = null, byte[]? RawOutputBytes = null)
{
    public static ToolboxResult Ok(string output, string? info = null, byte[]? rawBytes = null) => new(true, output, info, null, rawBytes);
    public static ToolboxResult Fail(string error) => new(false, string.Empty, null, error, null);
}

/// <summary>
/// 开发者工具箱核心引擎：零反射、完全兼容 NativeAOT，覆盖编解码、加解密、格式化/树视图与实用工具。
/// </summary>
public static class ToolboxService
{
    static ToolboxService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static string[] AllCharsets { get; } =
    [
        "UTF-8", "ISO-8859-1", "ASCII", "GBK",
        "UTF-16", "UTF-16BE", "UTF-16LE",
        "UTF-32", "UTF-32BE", "UTF-32LE",
        "Windows-31J", "EUC-JP"
    ];

    public static string[] AllHashAlgorithms { get; } =
    [
        "MD5", "SHA-1", "SHA-224", "SHA-256",
        "SHA-384", "SHA-512", "SHA-512/224", "SHA-512/256"
    ];

    public static string[] AllHmacAlgorithms { get; } =
    [
        "HMAC-MD5", "HMAC-SHA1", "HMAC-SHA224", "HMAC-SHA256",
        "HMAC-SHA384", "HMAC-SHA512", "HMAC-SHA512/224", "HMAC-SHA512/256"
    ];

    public static string[] UrlInputTypes { get; } = ["Uri", "Uri Component", "Uri Query Component"];
    public static string[] AllUuidVersions { get; } = ["v1", "v4", "v5", "v6", "v7", "v8"];
    public static string[] UuidNamespaces { get; } = ["DNS", "URL", "OID", "X500", "Custom"];

    private static readonly JsonWriterOptions CompactJsonOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static Encoding ResolveCharset(string? charset) => (charset ?? "UTF-8").Trim().ToUpperInvariant() switch
    {
        "ASCII" => Encoding.ASCII,
        "ISO-8859-1" or "LATIN1" => Encoding.Latin1,
        "GBK" => Encoding.GetEncoding(936),
        "UTF-16" or "UTF-16LE" => Encoding.Unicode,
        "UTF-16BE" => Encoding.BigEndianUnicode,
        "UTF-32" or "UTF-32LE" => Encoding.UTF32,
        "UTF-32BE" => new UTF32Encoding(bigEndian: true, byteOrderMark: false),
        "WINDOWS-31J" or "SHIFT_JIS" or "SHIFT-JIS" => Encoding.GetEncoding(932),
        "EUC-JP" => Encoding.GetEncoding(51932),
        _ => Encoding.UTF8
    };

    public static byte[] DecodeBytes(string input, string encodingName) => (encodingName ?? "UTF-8").ToUpperInvariant() switch
    {
        "HEX" => ParseHex(input),
        "BASE64" => Convert.FromBase64String(NormalizeBase64(input)),
        _ => ResolveCharset(encodingName).GetBytes(input)
    };

    public static string FormatBytes(byte[] bytes, string format) => (format ?? "Hex Lower").ToUpperInvariant() switch
    {
        "HEX UPPER" or "HEX_UPPER" => Convert.ToHexString(bytes),
        "BASE64" => Convert.ToBase64String(bytes),
        _ => Convert.ToHexString(bytes).ToLowerInvariant()
    };

    private static string NormalizeBase64(string input)
    {
        var s = input.Trim().Replace('-', '+').Replace('_', '/');
        var mod = s.Length % 4;
        if (mod == 2) s += "==";
        else if (mod == 3) s += "=";
        return s;
    }

    private static byte[] ParseHex(string hex)
    {
        var sb = new StringBuilder(hex.Length);
        foreach (var ch in hex)
        {
            if (char.IsWhiteSpace(ch) || ch is ':' or '-') continue;
            sb.Append(ch);
        }
        var clean = sb.ToString();
        if (clean.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            clean = clean[2..];
        if (clean.Length % 2 != 0)
            throw new FormatException("Hex string must have an even number of characters.");
        return Convert.FromHexString(clean);
    }

    // ── 1. Base64 (Text / File + 12 Charsets) ────────────────────────────
    public static ToolboxResult RunBase64(string input, bool decode, bool urlSafe, bool noPadding, string charset, byte[]? fileBytes = null)
    {
        try
        {
            var enc = ResolveCharset(charset);
            if (!decode)
            {
                var bytes = fileBytes ?? enc.GetBytes(input);
                var result = Convert.ToBase64String(bytes);
                if (urlSafe) result = result.Replace('+', '-').Replace('/', '_');
                if (noPadding) result = result.TrimEnd('=');
                return ToolboxResult.Ok(result, $"{bytes.Length} bytes → {result.Length} chars");
            }
            else
            {
                var source = fileBytes is not null ? Encoding.UTF8.GetString(fileBytes) : input;
                if (string.IsNullOrWhiteSpace(source)) return ToolboxResult.Ok(string.Empty);
                var bytes = Convert.FromBase64String(NormalizeBase64(source));
                var text = enc.GetString(bytes);
                return ToolboxResult.Ok(text, $"{bytes.Length} bytes decoded ({charset})", bytes);
            }
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    // ── 2. URL (Uri / Uri Component / Uri Query Component) ───────────────
    public static ToolboxResult RunUrl(string input, bool decode, string inputType)
    {
        try
        {
            var mode = (inputType ?? "Uri Component").Trim();
            if (!decode)
            {
                string result;
                if (string.Equals(mode, "Uri", StringComparison.OrdinalIgnoreCase))
                {
                    // Uri 模式保留 RFC 3986 URI 结构分隔符 : / ? # [ ] @ ! $ & ' ( ) * + , ; =
                    var sb = new StringBuilder(input.Length);
                    foreach (var ch in input)
                    {
                        if (ch is ':' or '/' or '?' or '#' or '[' or ']' or '@' or '!' or '$' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '&' or '=')
                            sb.Append(ch);
                        else
                            sb.Append(Uri.EscapeDataString(ch.ToString()));
                    }
                    result = sb.ToString();
                }
                else if (string.Equals(mode, "Uri Query Component", StringComparison.OrdinalIgnoreCase))
                {
                    result = Uri.EscapeDataString(input).Replace("%20", "+", StringComparison.Ordinal);
                }
                else
                {
                    result = Uri.EscapeDataString(input);
                }
                return ToolboxResult.Ok(result, $"{mode}  ·  {result.Length} chars");
            }
            else
            {
                var source = string.Equals(mode, "Uri Query Component", StringComparison.OrdinalIgnoreCase)
                    ? input.Replace("+", " ", StringComparison.Ordinal)
                    : input;
                var result = Uri.UnescapeDataString(source);
                return ToolboxResult.Ok(result, $"{mode}  ·  {result.Length} chars");
            }
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    // ── 3. JWT ────────────────────────────────────────────────────────────
    public static ToolboxResult RunJwt(string input, bool encodeMode, string algorithm, string secret)
    {
        try
        {
            if (!encodeMode)
            {
                var token = input.Trim();
                if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    token = token[7..].Trim();
                if (string.IsNullOrEmpty(token))
                    return ToolboxResult.Ok(string.Empty);

                var parts = token.Split('.');
                if (parts.Length < 2)
                    return ToolboxResult.Fail("Invalid JWT: expected header.payload[.signature]");

                var headerJson = Encoding.UTF8.GetString(Convert.FromBase64String(NormalizeBase64(parts[0])));
                var payloadJson = Encoding.UTF8.GetString(Convert.FromBase64String(NormalizeBase64(parts[1])));

                var sb = new StringBuilder();
                sb.AppendLine("// Header");
                sb.AppendLine(FormatJsonString(headerJson, minify: false, sortKeys: false, indent: "  "));
                sb.AppendLine();
                sb.AppendLine("// Payload");
                sb.AppendLine(FormatJsonString(payloadJson, minify: false, sortKeys: false, indent: "  "));

                var infoParts = new List<string>();
                try
                {
                    using var headerDoc = JsonDocument.Parse(headerJson);
                    if (headerDoc.RootElement.TryGetProperty("alg", out var algProp))
                        infoParts.Add($"alg: {algProp.GetString()}");

                    using var payloadDoc = JsonDocument.Parse(payloadJson);
                    if (payloadDoc.RootElement.TryGetProperty("exp", out var expProp) && expProp.TryGetInt64(out var expUnix))
                    {
                        var expTime = DateTimeOffset.FromUnixTimeSeconds(expUnix).ToLocalTime();
                        var expired = expTime < DateTimeOffset.Now;
                        infoParts.Add(expired ? $"Expired ({expTime:yyyy-MM-dd HH:mm:ss})" : $"Valid until {expTime:yyyy-MM-dd HH:mm:ss}");
                    }
                }
                catch { }

                if (parts.Length == 3 && !string.IsNullOrEmpty(secret))
                {
                    var signingInput = $"{parts[0]}.{parts[1]}";
                    var detectedAlg = TryGetJwtAlg(headerJson) ?? algorithm;
                    var expectedSig = ComputeJwtHmac(signingInput, secret, detectedAlg);
                    if (expectedSig is not null)
                    {
                        var match = CryptographicOperations.FixedTimeEquals(
                            Encoding.ASCII.GetBytes(expectedSig),
                            Encoding.ASCII.GetBytes(parts[2]));
                        infoParts.Add(match ? "Signature Verified ✓" : "Signature Invalid ✗");
                    }
                }

                return ToolboxResult.Ok(sb.ToString().TrimEnd(), string.Join("  ·  ", infoParts));
            }
            else
            {
                if (string.IsNullOrWhiteSpace(input))
                    return ToolboxResult.Fail("Enter a JSON payload to sign.");
                using var _ = JsonDocument.Parse(input);
                var alg = string.IsNullOrWhiteSpace(algorithm) ? "HS256" : algorithm.ToUpperInvariant();
                var header = $"{{\"alg\":\"{alg}\",\"typ\":\"JWT\"}}";
                var payloadCompact = FormatJsonString(input, minify: true, sortKeys: false, indent: "");
                var headerB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(header));
                var payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadCompact));
                var signingInput = $"{headerB64}.{payloadB64}";
                var sig = ComputeJwtHmac(signingInput, secret ?? string.Empty, alg)
                    ?? throw new NotSupportedException($"Unsupported JWT signing algorithm: {alg}");
                return ToolboxResult.Ok($"{signingInput}.{sig}", $"Signed with {alg}");
            }
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    private static string? TryGetJwtAlg(string headerJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(headerJson);
            return doc.RootElement.TryGetProperty("alg", out var p) ? p.GetString() : null;
        }
        catch { return null; }
    }

    private static string? ComputeJwtHmac(string signingInput, string secret, string alg)
    {
        var key = Encoding.UTF8.GetBytes(secret);
        var data = Encoding.UTF8.GetBytes(signingInput);
        byte[]? hash = alg.ToUpperInvariant() switch
        {
            "HS256" => HMACSHA256.HashData(key, data),
            "HS384" => HMACSHA384.HashData(key, data),
            "HS512" => HMACSHA512.HashData(key, data),
            _ => null
        };
        return hash is null ? null : Base64UrlEncode(hash);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    // ── 4. JSON Escape / Unescape ─────────────────────────────────────────
    public static ToolboxResult RunJsonEscape(string input, bool unescape)
    {
        try
        {
            if (!unescape)
            {
                var escaped = JsonEncodedText.Encode(input, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();
                return ToolboxResult.Ok(escaped, $"{escaped.Length} chars");
            }
            else
            {
                if (string.IsNullOrEmpty(input)) return ToolboxResult.Ok(string.Empty);
                var trimmed = input.Trim();
                var wrapped = trimmed.StartsWith('"') && trimmed.EndsWith('"') && trimmed.Length >= 2
                    ? trimmed
                    : $"\"{input}\"";
                using var doc = JsonDocument.Parse(wrapped);
                var result = doc.RootElement.GetString() ?? string.Empty;
                return ToolboxResult.Ok(result, $"{result.Length} chars");
            }
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    // ── 5. Unicode Escape / Unescape ──────────────────────────────────────
    public static ToolboxResult RunUnicode(string input, bool unescape, bool escapeAscii)
    {
        try
        {
            if (!unescape)
            {
                var sb = new StringBuilder(input.Length * 2);
                foreach (var ch in input)
                {
                    if (escapeAscii || ch > 0x7F)
                        sb.Append($"\\u{(int)ch:x4}");
                    else
                        sb.Append(ch);
                }
                return ToolboxResult.Ok(sb.ToString(), $"{sb.Length} chars");
            }
            else
            {
                var result = Regex.Replace(input, @"\\u([0-9a-fA-F]{4})", m =>
                    ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
                return ToolboxResult.Ok(result, $"{result.Length} chars");
            }
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    // ── 6. Hash (Text / File + 8 Algorithms) ─────────────────────────────
    public static ToolboxResult RunHash(string input, string algorithm, string inputEncoding, string outputFormat, byte[]? fileBytes = null)
    {
        try
        {
            var data = fileBytes ?? DecodeBytes(input, inputEncoding);
            var hash = ComputeHashBytes(data, algorithm);
            var output = FormatBytes(hash, outputFormat);
            return ToolboxResult.Ok(output, $"{algorithm}  ·  {hash.Length * 8} bits  ·  {data.Length} input bytes");
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    private static byte[] ComputeHashBytes(ReadOnlySpan<byte> data, string? algorithm) => (algorithm ?? "SHA-256").ToUpperInvariant() switch
    {
        "MD5" => MD5.HashData(data),
        "SHA-1" or "SHA1" => SHA1.HashData(data),
        "SHA-224" or "SHA224" => Sha2Extended.ComputeSha224(data),
        "SHA-384" or "SHA384" => SHA384.HashData(data),
        "SHA-512" or "SHA512" => SHA512.HashData(data),
        "SHA-512/224" or "SHA512/224" => Sha2Extended.ComputeSha512_224(data),
        "SHA-512/256" or "SHA512/256" => Sha2Extended.ComputeSha512_256(data),
        _ => SHA256.HashData(data)
    };

    // ── 7. HMAC (Text / File + Text/Hex/Base64/File Key + 8 Algorithms) ──
    public static ToolboxResult RunHmac(
        string input,
        string algorithm,
        string secret,
        string keyType,
        string outputFormat,
        byte[]? inputFileBytes = null,
        byte[]? keyFileBytes = null)
    {
        try
        {
            var data = inputFileBytes ?? Encoding.UTF8.GetBytes(input);
            var key = string.Equals(keyType, "File", StringComparison.OrdinalIgnoreCase)
                ? (keyFileBytes ?? [])
                : DecodeBytes(secret ?? string.Empty, string.Equals(keyType, "Text", StringComparison.OrdinalIgnoreCase) ? "UTF-8" : keyType);

            var hash = (algorithm ?? "HMAC-SHA256").ToUpperInvariant() switch
            {
                "HMAC-MD5" or "MD5" => HMACMD5.HashData(key, data),
                "HMAC-SHA1" or "SHA-1" => HMACSHA1.HashData(key, data),
                "HMAC-SHA224" or "SHA-224" => Sha2Extended.ComputeHmac(key, data, 64, Sha2Extended.ComputeSha224),
                "HMAC-SHA384" or "SHA-384" => HMACSHA384.HashData(key, data),
                "HMAC-SHA512" or "SHA-512" => HMACSHA512.HashData(key, data),
                "HMAC-SHA512/224" or "SHA-512/224" => Sha2Extended.ComputeHmac(key, data, 128, Sha2Extended.ComputeSha512_224),
                "HMAC-SHA512/256" or "SHA-512/256" => Sha2Extended.ComputeHmac(key, data, 128, Sha2Extended.ComputeSha512_256),
                _ => HMACSHA256.HashData(key, data)
            };
            var output = FormatBytes(hash, outputFormat);
            return ToolboxResult.Ok(output, $"{algorithm}  ·  {hash.Length * 8} bits  ·  {data.Length} input bytes");
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    // ── 8. AES ────────────────────────────────────────────────────────────
    public static ToolboxResult RunAes(
        string input,
        bool decrypt,
        string modeName,
        string paddingName,
        int keyBits,
        string keyText,
        string keyEncoding,
        string ivText,
        string ivEncoding,
        string cipherFormat)
    {
        try
        {
            if (string.IsNullOrEmpty(input)) return ToolboxResult.Ok(string.Empty);

            var expectedKeyBytes = keyBits switch { 128 => 16, 192 => 24, _ => 32 };
            var rawKey = DecodeBytes(keyText ?? string.Empty, keyEncoding);
            var key = new byte[expectedKeyBytes];
            Array.Copy(rawKey, key, Math.Min(rawKey.Length, expectedKeyBytes));

            var cipherMode = (modeName ?? "CBC").ToUpperInvariant() switch
            {
                "ECB" => CipherMode.ECB,
                "CFB" => CipherMode.CFB,
                _ => CipherMode.CBC
            };
            var padding = (paddingName ?? "PKCS7").ToUpperInvariant() switch
            {
                "ZEROS" => PaddingMode.Zeros,
                "NONE" => PaddingMode.None,
                _ => PaddingMode.PKCS7
            };

            using var aes = System.Security.Cryptography.Aes.Create();
            aes.KeySize = keyBits;
            aes.Key = key;
            aes.Mode = cipherMode;
            aes.Padding = padding;

            if (cipherMode != CipherMode.ECB)
            {
                var rawIv = DecodeBytes(ivText ?? string.Empty, ivEncoding);
                var iv = new byte[16];
                Array.Copy(rawIv, iv, Math.Min(rawIv.Length, 16));
                aes.IV = iv;
            }

            if (!decrypt)
            {
                var plainBytes = Encoding.UTF8.GetBytes(input);
                using var encryptor = aes.CreateEncryptor();
                var encrypted = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
                var output = string.Equals(cipherFormat, "Hex", StringComparison.OrdinalIgnoreCase)
                    ? Convert.ToHexString(encrypted).ToLowerInvariant()
                    : Convert.ToBase64String(encrypted);
                return ToolboxResult.Ok(output, $"AES-{keyBits}-{modeName}  ·  {encrypted.Length} bytes");
            }
            else
            {
                var cipherBytes = string.Equals(cipherFormat, "Hex", StringComparison.OrdinalIgnoreCase)
                    ? ParseHex(input)
                    : Convert.FromBase64String(NormalizeBase64(input));
                using var decryptor = aes.CreateDecryptor();
                var decrypted = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
                var text = Encoding.UTF8.GetString(decrypted).TrimEnd('\0');
                return ToolboxResult.Ok(text, $"AES-{keyBits}-{modeName}  ·  {decrypted.Length} bytes");
            }
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    // ── 9. JSON (Beautify / Minify / Tree / Escape / Unescape) ───────────
    public static ToolboxResult RunJsonFormat(string input, string action, bool sortKeys, string indentSetting)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(input)) return ToolboxResult.Ok(string.Empty);
            if (string.Equals(action, "Escape", StringComparison.OrdinalIgnoreCase))
                return RunJsonEscape(input, unescape: false);
            if (string.Equals(action, "Unescape", StringComparison.OrdinalIgnoreCase))
                return RunJsonEscape(input, unescape: true);

            var minify = string.Equals(action, "Minify", StringComparison.OrdinalIgnoreCase);
            var indent = indentSetting switch
            {
                "4 Spaces" => "    ",
                "Tab" => "\t",
                _ => "  "
            };
            var output = FormatJsonString(input, minify, sortKeys, indent);
            return ToolboxResult.Ok(output, $"{output.Length} chars");
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    public static List<ToolboxTreeNode> BuildJsonTree(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return [];
        using var doc = JsonDocument.Parse(input, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        return [BuildJsonNode("root", doc.RootElement)];
    }

    private static ToolboxTreeNode BuildJsonNode(string key, JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Object => new ToolboxTreeNode
        {
            Key = key,
            TypeBadge = $"{{{el.EnumerateObject().Count()}}}",
            Children = el.EnumerateObject().Select(p => BuildJsonNode(p.Name, p.Value)).ToList()
        },
        JsonValueKind.Array => new ToolboxTreeNode
        {
            Key = key,
            TypeBadge = $"[{el.GetArrayLength()}]",
            Children = el.EnumerateArray().Select((item, idx) => BuildJsonNode($"[{idx}]", item)).ToList()
        },
        JsonValueKind.String => new ToolboxTreeNode { Key = key, Value = $"\"{el.GetString()}\"" },
        JsonValueKind.Number => new ToolboxTreeNode { Key = key, Value = el.GetRawText() },
        JsonValueKind.True => new ToolboxTreeNode { Key = key, Value = "true" },
        JsonValueKind.False => new ToolboxTreeNode { Key = key, Value = "false" },
        JsonValueKind.Null => new ToolboxTreeNode { Key = key, Value = "null" },
        _ => new ToolboxTreeNode { Key = key, Value = el.GetRawText() }
    };

    private static string FormatJsonString(string input, bool minify, bool sortKeys, string indent)
    {
        using var doc = JsonDocument.Parse(input, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        using var ms = new MemoryStream();
        var options = minify
            ? CompactJsonOptions
            : new JsonWriterOptions
            {
                Indented = true,
                IndentCharacter = indent == "\t" ? '\t' : ' ',
                IndentSize = indent == "\t" ? 1 : Math.Max(1, indent.Length),
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
        using (var writer = new Utf8JsonWriter(ms, options))
        {
            if (sortKeys) WriteSortedElement(writer, doc.RootElement);
            else doc.RootElement.WriteTo(writer);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteSortedElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var prop in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(prop.Name);
                    WriteSortedElement(writer, prop.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                    WriteSortedElement(writer, item);
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    // ── 10. XML (Beautify / Minify / Tree / Escape / Unescape) ───────────
    public static ToolboxResult RunXmlFormat(string input, string action)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(input)) return ToolboxResult.Ok(string.Empty);
            if (string.Equals(action, "Escape", StringComparison.OrdinalIgnoreCase))
            {
                var escaped = System.Security.SecurityElement.Escape(input) ?? input;
                return ToolboxResult.Ok(escaped, $"{escaped.Length} chars");
            }
            if (string.Equals(action, "Unescape", StringComparison.OrdinalIgnoreCase))
            {
                var unescaped = System.Net.WebUtility.HtmlDecode(input);
                return ToolboxResult.Ok(unescaped, $"{unescaped.Length} chars");
            }
            var minify = string.Equals(action, "Minify", StringComparison.OrdinalIgnoreCase);
            var doc = XDocument.Parse(input);
            var output = doc.ToString(minify ? SaveOptions.DisableFormatting : SaveOptions.None);
            return ToolboxResult.Ok(output, $"{output.Length} chars");
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    public static List<ToolboxTreeNode> BuildXmlTree(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return [];
        var doc = XDocument.Parse(input);
        return doc.Root is null ? [] : [BuildXmlNode(doc.Root)];
    }

    private static ToolboxTreeNode BuildXmlNode(XElement el)
    {
        var attrs = el.Attributes().Select(a => $"{a.Name.LocalName}=\"{a.Value}\"").ToList();
        var tag = attrs.Count > 0 ? $"<{el.Name.LocalName} {string.Join(" ", attrs)}>" : $"<{el.Name.LocalName}>";
        var children = el.Elements().Select(BuildXmlNode).ToList();
        var text = children.Count == 0 ? el.Value.Trim() : string.Empty;
        return new ToolboxTreeNode
        {
            Key = tag,
            Value = text,
            TypeBadge = children.Count > 0 ? $"({children.Count})" : string.Empty,
            Children = children
        };
    }

    // ── 11. Hex ───────────────────────────────────────────────────────────
    public static ToolboxResult RunHex(string input, bool decode, bool upperCase, bool spaceSeparated, string charset)
    {
        try
        {
            var enc = ResolveCharset(charset);
            if (!decode)
            {
                var bytes = enc.GetBytes(input);
                var hex = Convert.ToHexString(bytes);
                if (!upperCase) hex = hex.ToLowerInvariant();
                if (spaceSeparated && hex.Length > 2)
                {
                    var sb = new StringBuilder(hex.Length + bytes.Length);
                    for (var i = 0; i < hex.Length; i += 2)
                    {
                        if (i > 0) sb.Append(' ');
                        sb.Append(hex, i, 2);
                    }
                    hex = sb.ToString();
                }
                return ToolboxResult.Ok(hex, $"{bytes.Length} bytes");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(input)) return ToolboxResult.Ok(string.Empty);
                var bytes = ParseHex(input);
                return ToolboxResult.Ok(enc.GetString(bytes), $"{bytes.Length} bytes decoded");
            }
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    // ── 12. Timestamp ─────────────────────────────────────────────────────
    public static ToolboxResult RunTimestamp(string input, bool toTimestamp, bool milliseconds)
    {
        try
        {
            var trimmed = input.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                var now = DateTimeOffset.Now;
                return ToolboxResult.Ok(FormatTimestampReport(now), "Current time");
            }

            if (!toTimestamp)
            {
                if (!long.TryParse(trimmed, out var raw))
                    return ToolboxResult.Fail("Enter a valid Unix timestamp integer (e.g. 1700000000).");
                var dto = milliseconds || Math.Abs(raw) >= 100_000_000_000L
                    ? DateTimeOffset.FromUnixTimeMilliseconds(raw)
                    : DateTimeOffset.FromUnixTimeSeconds(raw);
                return ToolboxResult.Ok(FormatTimestampReport(dto), milliseconds ? "Milliseconds" : "Seconds");
            }
            else
            {
                if (!DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dto))
                    return ToolboxResult.Fail("Enter a valid date/time (e.g. 2026-12-15 18:00:00).");
                var val = milliseconds ? dto.ToUnixTimeMilliseconds() : dto.ToUnixTimeSeconds();
                return ToolboxResult.Ok(val.ToString(CultureInfo.InvariantCulture),
                    $"Seconds: {dto.ToUnixTimeSeconds()}  ·  Milliseconds: {dto.ToUnixTimeMilliseconds()}");
            }
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    private static string FormatTimestampReport(DateTimeOffset dto)
    {
        var local = dto.ToLocalTime();
        var utc = dto.ToUniversalTime();
        return $"""
            Local:        {local:yyyy-MM-dd HH:mm:ss.fff zzz}
            UTC:          {utc:yyyy-MM-dd HH:mm:ss.fff}Z
            ISO 8601:     {utc:O}
            Seconds:      {dto.ToUnixTimeSeconds()}
            Milliseconds: {dto.ToUnixTimeMilliseconds()}
            """;
    }

    // ── 13. UUID (RFC 9562: v1 / v4 / v5 / v6 / v7 / v8) ──────────────────
    private static readonly long GregorianEpochTicks = new DateTimeOffset(1582, 10, 15, 0, 0, 0, TimeSpan.Zero).Ticks;

    public static ToolboxResult RunUuid(
        int count,
        string format,
        bool upperCase,
        string version = "v4",
        string? v5Namespace = "DNS",
        string? v5CustomNamespace = null,
        string? v5Name = null)
    {
        try
        {
            var ver = (version ?? "v4").Trim().ToLowerInvariant();
            var n = ver == "v5" ? 1 : Math.Clamp(count, 1, 100);
            var fmt = format switch
            {
                "No Hyphens" => "N",
                "Braces" => "B",
                _ => "D"
            };

            var sb = new StringBuilder();
            for (var i = 0; i < n; i++)
            {
                if (i > 0) sb.AppendLine();
                var guid = ver switch
                {
                    "v1" => CreateUuidV1(i),
                    "v5" => CreateUuidV5(v5Namespace, v5CustomNamespace, v5Name ?? string.Empty),
                    "v6" => CreateUuidV6(i),
                    "v7" => Guid.CreateVersion7(),
                    "v8" => CreateUuidV8(v5Name),
                    _ => Guid.NewGuid()
                };
                var id = guid.ToString(fmt);
                sb.Append(upperCase ? id.ToUpperInvariant() : id);
            }
            return ToolboxResult.Ok(sb.ToString(), $"UUID {ver} · {n} generated");
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }

    private static Guid CreateUuidV1(int offset)
    {
        var ts = (ulong)(DateTimeOffset.UtcNow.Ticks - GregorianEpochTicks + offset);
        var bytes = new byte[16];
        RandomNumberGenerator.Fill(bytes.AsSpan(8, 8));
        WriteUInt32BE(bytes, 0, (uint)(ts & 0xFFFF_FFFFUL));
        WriteUInt16BE(bytes, 4, (ushort)((ts >> 32) & 0xFFFFUL));
        WriteUInt16BE(bytes, 6, (ushort)(((ts >> 48) & 0x0FFFUL) | 0x1000UL));
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        bytes[10] |= 0x01; // RFC 9562 §6.10 multicast bit for random node ID
        return new Guid(bytes, bigEndian: true);
    }

    private static Guid CreateUuidV5(string? nsPreset, string? customNs, string name)
    {
        var nsGuid = (nsPreset ?? "DNS").Trim().ToUpperInvariant() switch
        {
            "URL" => new Guid("6ba7b811-9dad-11d1-80b4-00c04fd430c8"),
            "OID" => new Guid("6ba7b812-9dad-11d1-80b4-00c04fd430c8"),
            "X500" => new Guid("6ba7b814-9dad-11d1-80b4-00c04fd430c8"),
            "CUSTOM" => Guid.TryParse(customNs?.Trim(), out var parsed)
                ? parsed
                : throw new FormatException("Custom Namespace must be a valid UUID."),
            _ => new Guid("6ba7b810-9dad-11d1-80b4-00c04fd430c8") // DNS
        };

        var nsBytes = nsGuid.ToByteArray(bigEndian: true);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var combined = new byte[nsBytes.Length + nameBytes.Length];
        Buffer.BlockCopy(nsBytes, 0, combined, 0, nsBytes.Length);
        Buffer.BlockCopy(nameBytes, 0, combined, nsBytes.Length, nameBytes.Length);

        var hash = SHA1.HashData(combined);
        var bytes = new byte[16];
        Buffer.BlockCopy(hash, 0, bytes, 0, 16);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50); // Version 5
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // Variant RFC 9562
        return new Guid(bytes, bigEndian: true);
    }

    private static Guid CreateUuidV6(int offset)
    {
        var ts = (ulong)(DateTimeOffset.UtcNow.Ticks - GregorianEpochTicks + offset);
        var bytes = new byte[16];
        RandomNumberGenerator.Fill(bytes.AsSpan(8, 8));
        WriteUInt32BE(bytes, 0, (uint)((ts >> 28) & 0xFFFF_FFFFUL));
        WriteUInt16BE(bytes, 4, (ushort)((ts >> 12) & 0xFFFFUL));
        WriteUInt16BE(bytes, 6, (ushort)((ts & 0x0FFFUL) | 0x6000UL));
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        bytes[10] |= 0x01;
        return new Guid(bytes, bigEndian: true);
    }

    private static Guid CreateUuidV8(string? customData)
    {
        var bytes = new byte[16];
        if (!string.IsNullOrEmpty(customData))
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(customData));
            Buffer.BlockCopy(hash, 0, bytes, 0, 16);
        }
        else
        {
            RandomNumberGenerator.Fill(bytes);
        }
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80); // Version 8
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // Variant RFC 9562
        return new Guid(bytes, bigEndian: true);
    }

    private static void WriteUInt32BE(byte[] buf, int offset, uint val)
    {
        buf[offset] = (byte)(val >> 24);
        buf[offset + 1] = (byte)(val >> 16);
        buf[offset + 2] = (byte)(val >> 8);
        buf[offset + 3] = (byte)val;
    }

    private static void WriteUInt16BE(byte[] buf, int offset, ushort val)
    {
        buf[offset] = (byte)(val >> 8);
        buf[offset + 1] = (byte)val;
    }

    // ── 14. Regex (Match Mode & Replace Mode + Case Sensitive) ───────────
    public static ToolboxResult RunRegex(
        string pattern,
        string input,
        bool replaceMode,
        string replacement,
        bool caseSensitive,
        bool multiline,
        bool singleline)
    {
        try
        {
            if (string.IsNullOrEmpty(pattern))
                return ToolboxResult.Ok(string.Empty, "Enter a regular expression pattern");

            var opts = RegexOptions.None;
            if (!caseSensitive) opts |= RegexOptions.IgnoreCase;
            if (multiline) opts |= RegexOptions.Multiline;
            if (singleline) opts |= RegexOptions.Singleline;

            var regex = new Regex(pattern, opts, TimeSpan.FromSeconds(2));
            var text = input ?? string.Empty;
            var matches = regex.Matches(text);

            if (replaceMode)
            {
                var replaced = regex.Replace(text, replacement ?? string.Empty);
                return ToolboxResult.Ok(replaced, $"{matches.Count} replacement(s)");
            }

            if (matches.Count == 0)
                return ToolboxResult.Ok("No matches found.", "0 matches");

            var sb = new StringBuilder();
            for (var i = 0; i < matches.Count; i++)
            {
                var m = matches[i];
                sb.AppendLine($"Match #{i + 1} [index {m.Index}, length {m.Length}]: {m.Value}");
                for (var g = 1; g < m.Groups.Count; g++)
                {
                    var grp = m.Groups[g];
                    sb.AppendLine($"  Group {g}: {(grp.Success ? grp.Value : "<unmatched>")}");
                }
            }
            return ToolboxResult.Ok(sb.ToString().TrimEnd(), $"{matches.Count} match(es)");
        }
        catch (Exception ex)
        {
            return ToolboxResult.Fail(ex.Message);
        }
    }
}
