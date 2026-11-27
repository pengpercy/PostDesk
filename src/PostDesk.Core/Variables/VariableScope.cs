using System.Text.RegularExpressions;
using PostDesk.Core.Models;

namespace PostDesk.Core.Variables;

/// <summary>
/// Postman 兼容变量作用域解析器。
/// 作用域优先级（从高到低）：Local (pm.variables) > Data > Environment > Collection > Global。
/// 同时完整支持 Postman 动态变量（{{$guid}}, {{$timestamp}}, {{$isoTimestamp}}, {{$randomInt}} 等）。
/// </summary>
public sealed partial class VariableScope
{
    public Dictionary<string, string> Globals { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Collection { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Environment { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Data { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Local { get; } = new(StringComparer.Ordinal);

    public static VariableScope FromSources(
        IEnumerable<KeyValueItem>? globals = null,
        IEnumerable<KeyValueItem>? collection = null,
        IEnumerable<KeyValueItem>? environment = null,
        IDictionary<string, string>? data = null,
        IDictionary<string, string>? local = null)
    {
        var scope = new VariableScope();
        LoadItems(scope.Globals, globals);
        LoadItems(scope.Collection, collection);
        LoadItems(scope.Environment, environment);
        if (data is not null)
            foreach (var kv in data) scope.Data[kv.Key] = kv.Value;
        if (local is not null)
            foreach (var kv in local) scope.Local[kv.Key] = kv.Value;
        return scope;
    }

    private static void LoadItems(Dictionary<string, string> target, IEnumerable<KeyValueItem>? items)
    {
        if (items is null) return;
        foreach (var item in items)
        {
            if (item.Enabled && !string.IsNullOrEmpty(item.Key))
                target[item.Key] = item.Value ?? string.Empty;
        }
    }

    public bool TryGet(string key, out string value)
    {
        if (Local.TryGetValue(key, out value!)) return true;
        if (Data.TryGetValue(key, out value!)) return true;
        if (Environment.TryGetValue(key, out value!)) return true;
        if (Collection.TryGetValue(key, out value!)) return true;
        if (Globals.TryGetValue(key, out value!)) return true;
        value = string.Empty;
        return false;
    }

    public string? Get(string key) => TryGet(key, out var v) ? v : null;

    public bool Has(string key) => TryGet(key, out _);

    public Dictionary<string, string> ToMergedDictionary()
    {
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in Globals) merged[kv.Key] = kv.Value;
        foreach (var kv in Collection) merged[kv.Key] = kv.Value;
        foreach (var kv in Environment) merged[kv.Key] = kv.Value;
        foreach (var kv in Data) merged[kv.Key] = kv.Value;
        foreach (var kv in Local) merged[kv.Key] = kv.Value;
        return merged;
    }

    /// <summary>
    /// 递归替换字符串中的 {{variable}} 与 {{$dynamicVar}}，最多展开 10 层防止循环引用。
    /// </summary>
    public string Resolve(string? input, int maxDepth = 10)
    {
        if (string.IsNullOrEmpty(input) || !input.Contains("{{", StringComparison.Ordinal))
            return input ?? string.Empty;

        var current = input;
        for (var depth = 0; depth < maxDepth; depth++)
        {
            var changed = false;
            var next = VariableRegex().Replace(current, match =>
            {
                var name = match.Groups[1].Value.Trim();
                if (name.StartsWith('$'))
                {
                    if (TryResolveDynamicVariable(name, out var dynamicValue))
                    {
                        changed = true;
                        return dynamicValue;
                    }
                    return match.Value;
                }

                if (TryGet(name, out var resolved))
                {
                    changed = true;
                    return resolved;
                }
                return match.Value;
            });

            current = next;
            if (!changed) break;
        }

        return current;
    }

    /// <summary>
    /// 替换 URL 中的 :pathParam 路径变量。
    /// </summary>
    public string ResolveUrl(string rawUrl, IEnumerable<KeyValueItem>? pathVariables = null)
    {
        var resolved = Resolve(rawUrl);
        if (pathVariables is null) return resolved;

        foreach (var pv in pathVariables)
        {
            if (!pv.Enabled || string.IsNullOrWhiteSpace(pv.Key)) continue;
            var val = Resolve(pv.Value);
            resolved = Regex.Replace(
                resolved,
                $"(?<=/):{Regex.Escape(pv.Key)}(?=$|[/?#])",
                Uri.EscapeDataString(val));
        }
        return resolved;
    }

    public static bool TryResolveDynamicVariable(string name, out string value)
    {
        switch (name)
        {
            case "$guid":
            case "$randomUUID":
                value = Guid.NewGuid().ToString("D");
                return true;
            case "$timestamp":
                value = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                return true;
            case "$isoTimestamp":
                value = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
                return true;
            case "$randomInt":
                value = Random.Shared.Next(0, 1001).ToString();
                return true;
            case "$randomBoolean":
                value = Random.Shared.Next(0, 2) == 0 ? "false" : "true";
                return true;
            case "$randomAlphaNumeric":
                const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
                value = chars[Random.Shared.Next(chars.Length)].ToString();
                return true;
            case "$randomEmail":
                value = $"user{Random.Shared.Next(1000, 9999)}@example.com";
                return true;
            case "$randomUserName":
                value = $"user_{Random.Shared.Next(1000, 9999)}";
                return true;
            case "$randomFullName":
                value = "Alex Morgan";
                return true;
            case "$randomIP":
                value = $"{Random.Shared.Next(1, 255)}.{Random.Shared.Next(0, 255)}.{Random.Shared.Next(0, 255)}.{Random.Shared.Next(1, 254)}";
                return true;
            default:
                value = string.Empty;
                return false;
        }
    }

    [GeneratedRegex(@"\{\{([^{}]+)\}\}")]
    private static partial Regex VariableRegex();
}
