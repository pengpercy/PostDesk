namespace PostDesk.Core.Variables;

/// <summary>
/// 标准 HTTP Header 名称与常用预设值词典，配合工作区历史记录提供 Key / Value 双向智能联想。
/// </summary>
public static class HttpHeaderCatalog
{
    public static readonly string[] StandardHeaderNames =
    [
        "Accept", "Accept-Charset", "Accept-Encoding", "Accept-Language", "Accept-Ranges",
        "Access-Control-Allow-Credentials", "Access-Control-Allow-Headers", "Access-Control-Allow-Methods",
        "Access-Control-Allow-Origin", "Access-Control-Expose-Headers", "Access-Control-Max-Age",
        "Access-Control-Request-Headers", "Access-Control-Request-Method",
        "Age", "Allow", "Alt-Svc", "Authorization", "Cache-Control", "Connection",
        "Content-Disposition", "Content-Encoding", "Content-Language", "Content-Length",
        "Content-Location", "Content-Range", "Content-Security-Policy", "Content-Type",
        "Cookie", "Date", "DNT", "ETag", "Expect", "Expires", "Forwarded", "From", "Host",
        "If-Match", "If-Modified-Since", "If-None-Match", "If-Range", "If-Unmodified-Since",
        "Keep-Alive", "Last-Modified", "Link", "Location", "Max-Forwards", "Origin",
        "Pragma", "Proxy-Authenticate", "Proxy-Authorization", "Range", "Referer",
        "Referrer-Policy", "Retry-After", "Sec-CH-UA", "Sec-CH-UA-Mobile", "Sec-CH-UA-Platform",
        "Sec-Fetch-Dest", "Sec-Fetch-Mode", "Sec-Fetch-Site", "Sec-Fetch-User",
        "Sec-WebSocket-Extensions", "Sec-WebSocket-Key", "Sec-WebSocket-Protocol", "Sec-WebSocket-Version",
        "Server", "Set-Cookie", "Strict-Transport-Security", "TE", "Trailer", "Transfer-Encoding",
        "Upgrade", "Upgrade-Insecure-Requests", "User-Agent", "Vary", "Via", "WWW-Authenticate",
        "X-API-Key", "X-Correlation-Id", "X-CSRF-Token", "X-Forwarded-For", "X-Forwarded-Host",
        "X-Forwarded-Proto", "X-Request-Id", "X-Requested-With"
    ];

    private static readonly Dictionary<string, string[]> StandardValues = new(StringComparer.OrdinalIgnoreCase)
    {
        ["User-Agent"] =
        [
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
            "PostDesk/0.2",
            "curl/8.7.1"
        ],
        ["Content-Type"] =
        [
            "application/json",
            "application/json; charset=utf-8",
            "application/x-www-form-urlencoded",
            "multipart/form-data",
            "text/plain",
            "text/html",
            "application/xml",
            "application/octet-stream",
            "application/graphql"
        ],
        ["Accept"] =
        [
            "*/*",
            "application/json",
            "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
            "text/plain",
            "application/xml",
            "text/event-stream",
            "image/*"
        ],
        ["Accept-Encoding"] = ["gzip, deflate, br", "gzip, deflate", "br", "identity"],
        ["Accept-Language"] = ["zh-CN,zh;q=0.9,en;q=0.8", "en-US,en;q=0.9", "*"],
        ["Cache-Control"] = ["no-cache", "no-store", "max-age=0", "must-revalidate", "public, max-age=3600", "private"],
        ["Connection"] = ["keep-alive", "close", "Upgrade"],
        ["Authorization"] = ["Bearer {{accessToken}}", "Basic "],
        ["X-Requested-With"] = ["XMLHttpRequest"],
        ["Pragma"] = ["no-cache"],
        ["DNT"] = ["1"],
        ["Upgrade-Insecure-Requests"] = ["1"],
        ["Sec-Fetch-Mode"] = ["cors", "navigate", "no-cors", "same-origin"],
        ["Sec-Fetch-Site"] = ["same-origin", "same-site", "cross-site", "none"],
        ["Sec-Fetch-Dest"] = ["empty", "document", "script", "image"],
        ["Sec-CH-UA-Platform"] = ["\"macOS\"", "\"Windows\"", "\"Linux\""],
        ["Sec-CH-UA-Mobile"] = ["?0", "?1"]
    };

    /// <summary>
    /// 联想 HTTP Header Key：历史用过的 Key 优先，其次标准词典；前缀匹配优先于子串匹配。
    /// </summary>
    public static IReadOnlyList<string> SuggestKeys(string? query, IEnumerable<string> historyKeys, int limit = 12)
    {
        var q = (query ?? string.Empty).Trim();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var historyMatches = new List<string>();
        var prefixMatches = new List<string>();
        var containsMatches = new List<string>();

        foreach (var raw in historyKeys)
        {
            var key = raw.Trim();
            if (key.Length == 0 || !seen.Add(key)) continue;
            if (q.Length == 0 || key.Contains(q, StringComparison.OrdinalIgnoreCase))
                historyMatches.Add(key);
        }

        foreach (var key in StandardHeaderNames)
        {
            if (!seen.Add(key)) continue;
            if (q.Length == 0 || key.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                prefixMatches.Add(key);
            else if (key.Contains(q, StringComparison.OrdinalIgnoreCase))
                containsMatches.Add(key);
        }

        // 若用户输入为空，直接展示历史 + 常用前几项；若精确等于唯一候选则无需再弹
        var result = new List<string>(limit);
        foreach (var item in historyMatches.Concat(prefixMatches).Concat(containsMatches))
        {
            result.Add(item);
            if (result.Count >= limit) break;
        }
        return result;
    }

    /// <summary>
    /// 按当前行 Header Key 联想对应的 Value（历史同 Key 值优先，其次标准预设值）。
    /// </summary>
    public static IReadOnlyList<string> SuggestValues(string? headerKey, string? query, IEnumerable<string> historyValues, int limit = 10)
    {
        var k = (headerKey ?? string.Empty).Trim();
        if (k.Length == 0) return [];

        var q = (query ?? string.Empty).Trim();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>(limit);

        void TryAdd(string raw)
        {
            if (result.Count >= limit) return;
            var val = raw.Trim();
            if (val.Length == 0 || !seen.Add(val)) return;
            if (q.Length == 0 || val.Contains(q, StringComparison.OrdinalIgnoreCase))
                result.Add(val);
        }

        foreach (var v in historyValues) TryAdd(v);
        if (StandardValues.TryGetValue(k, out var presets))
        {
            foreach (var v in presets) TryAdd(v);
        }
        return result;
    }
}
