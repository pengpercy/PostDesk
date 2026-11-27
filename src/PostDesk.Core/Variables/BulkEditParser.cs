using System.Text;
using System.Text.RegularExpressions;
using PostDesk.Core.Models;

namespace PostDesk.Core.Variables;

/// <summary>
/// Postman 兼容的 Bulk Edit 双向解析器与 URL Query / Path 参数同步工具。
/// 规则：
/// - 每行一条 `key:value`（以首个 `:` 分割，value 中允许出现冒号）
/// - 以 `//` 开头的行表示禁用（Enabled = false）
/// - 切回 Key-Value 表格时按 key 保留原有的 Description / Type 元数据
/// </summary>
public static partial class BulkEditParser
{
    public static string ToBulkText(IEnumerable<KeyValueItem> items)
    {
        var sb = new StringBuilder();
        var first = true;
        foreach (var item in items)
        {
            if (string.IsNullOrEmpty(item.Key) && string.IsNullOrEmpty(item.Value))
                continue;

            if (!first) sb.Append('\n');
            first = false;

            if (!item.Enabled)
                sb.Append("//");

            sb.Append(item.Key);
            sb.Append(':');
            sb.Append(item.Value);
        }
        return sb.ToString();
    }

    public static List<KeyValueItem> ParseBulkText(string? bulkText, IReadOnlyList<KeyValueItem>? existingItems = null)
    {
        var result = new List<KeyValueItem>();
        if (string.IsNullOrWhiteSpace(bulkText))
            return result;

        var existingByKey = new Dictionary<string, Queue<KeyValueItem>>(StringComparer.Ordinal);
        if (existingItems is not null)
        {
            foreach (var item in existingItems)
            {
                if (!existingByKey.TryGetValue(item.Key, out var queue))
                {
                    queue = new Queue<KeyValueItem>();
                    existingByKey[item.Key] = queue;
                }
                queue.Enqueue(item);
            }
        }

        using var reader = new StringReader(bulkText);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(trimmed))
                continue;

            var enabled = true;
            var content = trimmed;
            if (content.TrimStart().StartsWith("//", StringComparison.Ordinal))
            {
                enabled = false;
                var idx = content.IndexOf("//", StringComparison.Ordinal);
                content = content[(idx + 2)..];
                if (content.StartsWith(' '))
                    content = content[1..];
            }

            var colonIndex = content.IndexOf(':');
            string key;
            string value;
            if (colonIndex < 0)
            {
                key = content.Trim();
                value = string.Empty;
            }
            else
            {
                key = content[..colonIndex].Trim();
                value = content[(colonIndex + 1)..];
            }

            if (string.IsNullOrEmpty(key) && string.IsNullOrEmpty(value))
                continue;

            KeyValueItem? previous = null;
            if (existingByKey.TryGetValue(key, out var queue) && queue.Count > 0)
                previous = queue.Dequeue();

            result.Add(new KeyValueItem
            {
                Key = key,
                Value = value,
                Enabled = enabled,
                Description = previous?.Description ?? string.Empty,
                Type = previous?.Type ?? "text",
                ContentType = previous?.ContentType
            });
        }

        return result;
    }

    /// <summary>
    /// 从 URL 提取 :pathVariable 名称列表（排除协议头与端口号如 http://host:8080）。
    /// </summary>
    public static List<string> ExtractPathVariableNames(string? rawUrl)
    {
        var names = new List<string>();
        if (string.IsNullOrWhiteSpace(rawUrl)) return names;

        var withoutQuery = rawUrl.Split('?', '#')[0];
        var schemeEnd = withoutQuery.IndexOf("://", StringComparison.Ordinal);
        var pathStart = schemeEnd >= 0
            ? withoutQuery.IndexOf('/', schemeEnd + 3)
            : withoutQuery.IndexOf('/');
        if (pathStart < 0) return names;

        var path = withoutQuery[pathStart..];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in PathVarRegex().Matches(path))
        {
            var key = match.Groups[1].Value;
            if (seen.Add(key))
                names.Add(key);
        }
        return names;
    }

    /// <summary>
    /// 将 QueryParams 列表同步回 URL 字符串（保留原始主机、路径与 {{变量}} 占位符，不强制转义 {{}}）。
    /// </summary>
    public static string ApplyQueryParamsToUrl(string rawUrl, IEnumerable<KeyValueItem> queryParams)
    {
        var basePart = rawUrl ?? string.Empty;
        var hashIndex = basePart.IndexOf('#');
        var fragment = string.Empty;
        if (hashIndex >= 0)
        {
            fragment = basePart[hashIndex..];
            basePart = basePart[..hashIndex];
        }

        var queryIndex = basePart.IndexOf('?');
        if (queryIndex >= 0)
            basePart = basePart[..queryIndex];

        var enabledParams = queryParams.Where(p => p.Enabled && !string.IsNullOrEmpty(p.Key)).ToList();
        if (enabledParams.Count == 0)
            return basePart + fragment;

        var sb = new StringBuilder(basePart);
        sb.Append('?');
        for (var i = 0; i < enabledParams.Count; i++)
        {
            if (i > 0) sb.Append('&');
            sb.Append(enabledParams[i].Key);
            if (!string.IsNullOrEmpty(enabledParams[i].Value) || enabledParams[i].Value == string.Empty)
            {
                sb.Append('=');
                sb.Append(enabledParams[i].Value);
            }
        }
        sb.Append(fragment);
        return sb.ToString();
    }

    /// <summary>
    /// 从 URL 中解析 Query 参数并保留已有参数列表中的禁用行与描述。
    /// </summary>
    public static List<KeyValueItem> SyncQueryParamsFromUrl(string? rawUrl, IReadOnlyList<KeyValueItem>? existingParams = null)
    {
        var result = new List<KeyValueItem>();
        var existingByKey = new Dictionary<string, Queue<KeyValueItem>>(StringComparer.Ordinal);
        var disabledItems = new List<KeyValueItem>();

        if (existingParams is not null)
        {
            foreach (var item in existingParams)
            {
                if (!item.Enabled)
                {
                    disabledItems.Add(item);
                    continue;
                }
                if (!existingByKey.TryGetValue(item.Key, out var q))
                {
                    q = new Queue<KeyValueItem>();
                    existingByKey[item.Key] = q;
                }
                q.Enqueue(item);
            }
        }

        if (!string.IsNullOrEmpty(rawUrl))
        {
            var noHash = rawUrl.Split('#')[0];
            var qIdx = noHash.IndexOf('?');
            if (qIdx >= 0 && qIdx + 1 < noHash.Length)
            {
                var queryString = noHash[(qIdx + 1)..];
                foreach (var pair in queryString.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = pair.IndexOf('=');
                    var key = eq >= 0 ? pair[..eq] : pair;
                    var value = eq >= 0 ? pair[(eq + 1)..] : string.Empty;

                    KeyValueItem? prev = null;
                    if (existingByKey.TryGetValue(key, out var q) && q.Count > 0)
                        prev = q.Dequeue();

                    result.Add(new KeyValueItem
                    {
                        Key = key,
                        Value = value,
                        Enabled = true,
                        Description = prev?.Description ?? string.Empty
                    });
                }
            }
        }

        result.AddRange(disabledItems);
        return result;
    }

    [GeneratedRegex(@"(?<=/):([A-Za-z_][A-Za-z0-9_]*)(?=$|/)")]
    private static partial Regex PathVarRegex();
}
