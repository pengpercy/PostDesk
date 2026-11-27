using System.Security.Cryptography;
using System.Text;
using PostDesk.Core.Models;
using PostDesk.Core.Variables;

namespace PostDesk.Core.Auth;

/// <summary>
/// 鉴权解析与请求注入器：支持 Inherit 继承链解析与常用 Postman Auth 类型计算。
/// </summary>
public static class AuthApplier
{
    public static AuthConfig ResolveEffectiveAuth(params AuthConfig?[] chainFromRequestToCollection)
    {
        foreach (var auth in chainFromRequestToCollection)
        {
            if (auth is not null && auth.Type != AuthType.Inherit)
                return auth;
        }
        return new AuthConfig { Type = AuthType.NoAuth };
    }

    public static void Apply(
        AuthConfig effectiveAuth,
        VariableScope scope,
        string method,
        ref string resolvedUrl,
        List<KeyValueItem> headers,
        byte[]? bodyBytes = null)
    {
        if (effectiveAuth.Type is AuthType.NoAuth or AuthType.Inherit)
            return;

        string Param(string key, string fallback = "")
        {
            var found = effectiveAuth.Parameters.FirstOrDefault(p =>
                p.Enabled && string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
            return found is null ? fallback : scope.Resolve(found.Value);
        }

        switch (effectiveAuth.Type)
        {
            case AuthType.Bearer:
            case AuthType.OAuth2:
            {
                var token = Param("token");
                if (string.IsNullOrEmpty(token)) token = Param("accessToken");
                var prefix = Param("headerPrefix", "Bearer");
                if (!string.IsNullOrEmpty(token))
                    UpsertHeader(headers, "Authorization", $"{prefix} {token}");
                break;
            }
            case AuthType.Basic:
            {
                var username = Param("username");
                var password = Param("password");
                var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
                UpsertHeader(headers, "Authorization", $"Basic {encoded}");
                break;
            }
            case AuthType.ApiKey:
            {
                var key = Param("key");
                var value = Param("value");
                var addTo = Param("in", "header");
                if (string.IsNullOrEmpty(key)) break;

                if (string.Equals(addTo, "query", StringComparison.OrdinalIgnoreCase))
                {
                    var sep = resolvedUrl.Contains('?') ? "&" : "?";
                    resolvedUrl = $"{resolvedUrl}{sep}{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value)}";
                }
                else
                {
                    UpsertHeader(headers, key, value);
                }
                break;
            }
            case AuthType.AwsSigV4:
            {
                ApplyAwsSigV4(Param, method, resolvedUrl, headers, bodyBytes ?? []);
                break;
            }
            case AuthType.JwtBearer:
            {
                var secret = Param("secret");
                var payload = Param("payload", "{}");
                var algorithm = Param("algorithm", "HS256");
                var prefix = Param("headerPrefix", "Bearer");
                if (algorithm.Equals("HS256", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(secret))
                {
                    var jwt = CreateHs256Jwt(payload, secret);
                    UpsertHeader(headers, "Authorization", $"{prefix} {jwt}");
                }
                break;
            }
        }
    }

    private static void UpsertHeader(List<KeyValueItem> headers, string key, string value)
    {
        var existing = headers.FirstOrDefault(h =>
            h.Enabled && string.Equals(h.Key, key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Value = value;
        }
        else
        {
            headers.Add(new KeyValueItem { Key = key, Value = value, Enabled = true });
        }
    }

    private static string CreateHs256Jwt(string payloadJson, string secret)
    {
        const string headerJson = "{\"alg\":\"HS256\",\"typ\":\"JWT\"}";
        var headerPart = Base64Url(Encoding.UTF8.GetBytes(headerJson));
        var payloadPart = Base64Url(Encoding.UTF8.GetBytes(payloadJson));
        var signingInput = $"{headerPart}.{payloadPart}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var sig = hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput));
        return $"{signingInput}.{Base64Url(sig)}";
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static void ApplyAwsSigV4(
        Func<string, string, string> param,
        string method,
        string resolvedUrl,
        List<KeyValueItem> headers,
        byte[] bodyBytes)
    {
        var accessKey = param("accessKey", "");
        var secretKey = param("secretKey", "");
        var region = param("region", "us-east-1");
        var service = param("service", "execute-api");
        var sessionToken = param("sessionToken", "");
        if (string.IsNullOrEmpty(accessKey) || string.IsNullOrEmpty(secretKey)) return;
        if (!Uri.TryCreate(resolvedUrl, UriKind.Absolute, out var uri)) return;

        var now = DateTimeOffset.UtcNow;
        var amzDate = now.ToString("yyyyMMddTHHmmssZ");
        var dateStamp = now.ToString("yyyyMMdd");

        UpsertHeader(headers, "X-Amz-Date", amzDate);
        if (!string.IsNullOrEmpty(sessionToken))
            UpsertHeader(headers, "X-Amz-Security-Token", sessionToken);

        var payloadHash = Convert.ToHexString(SHA256.HashData(bodyBytes)).ToLowerInvariant();
        var canonicalHeadersMap = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}",
            ["x-amz-date"] = amzDate
        };
        if (!string.IsNullOrEmpty(sessionToken))
            canonicalHeadersMap["x-amz-security-token"] = sessionToken;

        var canonicalHeaders = string.Concat(canonicalHeadersMap.Select(kv => $"{kv.Key}:{kv.Value.Trim()}\n"));
        var signedHeaders = string.Join(';', canonicalHeadersMap.Keys);
        var canonicalUri = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath;
        var canonicalQuery = uri.Query.TrimStart('?');
        var canonicalRequest = $"{method.ToUpperInvariant()}\n{canonicalUri}\n{canonicalQuery}\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var canonicalHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))).ToLowerInvariant();

        var credentialScope = $"{dateStamp}/{region}/{service}/aws4_request";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{canonicalHash}";

        var kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secretKey), dateStamp);
        var kRegion = HmacSha256(kDate, region);
        var kService = HmacSha256(kRegion, service);
        var kSigning = HmacSha256(kService, "aws4_request");
        var signature = Convert.ToHexString(HmacSha256(kSigning, stringToSign)).ToLowerInvariant();

        UpsertHeader(headers, "Authorization",
            $"AWS4-HMAC-SHA256 Credential={accessKey}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}");
    }

    private static byte[] HmacSha256(byte[] key, string data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }
}
