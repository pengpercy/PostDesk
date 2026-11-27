using System.Text;
using PostDesk.Core.Models;
using PostDesk.Core.Variables;

namespace PostDesk.Core.Importers;

/// <summary>
/// POSIX Shell 风格 cURL 命令解析器，支持单引号、双引号、$'...' 转义、反斜杠续行及主流 cURL 选项。
/// </summary>
public static class CurlImporter
{
    public static bool LooksLikeCurl(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        var trimmed = input.TrimStart();
        return trimmed.StartsWith("curl ", StringComparison.OrdinalIgnoreCase)
               || trimmed.StartsWith("curl\t", StringComparison.OrdinalIgnoreCase)
               || trimmed.StartsWith("curl\n", StringComparison.OrdinalIgnoreCase)
               || trimmed.StartsWith("curl\r", StringComparison.OrdinalIgnoreCase);
    }

    public static RequestDefinition Parse(string curlCommand)
    {
        var tokens = Tokenize(curlCommand);
        if (tokens.Count == 0)
            throw new FormatException("Empty cURL command.");

        var index = 0;
        if (tokens[0].Equals("curl", StringComparison.OrdinalIgnoreCase))
            index = 1;

        var request = new RequestDefinition
        {
            Protocol = RequestProtocol.Http,
            Method = string.Empty
        };

        var dataParts = new List<(string Value, bool UrlEncode)>();
        var formParts = new List<KeyValueItem>();
        var forceGet = false;
        var isJsonFlag = false;

        for (; index < tokens.Count; index++)
        {
            var token = tokens[index];
            switch (token)
            {
                case "-X":
                case "--request":
                    if (TryNext(tokens, ref index, out var method))
                        request.Method = method.ToUpperInvariant();
                    break;

                case "-I":
                case "--head":
                    request.Method = "HEAD";
                    break;

                case "-G":
                case "--get":
                    forceGet = true;
                    break;

                case "-L":
                case "--location":
                    request.Settings.FollowRedirects = true;
                    break;

                case "-k":
                case "--insecure":
                    request.Settings.VerifySsl = false;
                    break;

                case "--compressed":
                    if (!HasHeader(request.Headers, "Accept-Encoding"))
                        request.Headers.Add(new KeyValueItem { Key = "Accept-Encoding", Value = "gzip, deflate, br" });
                    break;

                case "-A":
                case "--user-agent":
                    if (TryNext(tokens, ref index, out var ua))
                        UpsertHeader(request.Headers, "User-Agent", ua);
                    break;

                case "-e":
                case "--referer":
                    if (TryNext(tokens, ref index, out var referer))
                        UpsertHeader(request.Headers, "Referer", referer);
                    break;

                case "-b":
                case "--cookie":
                    if (TryNext(tokens, ref index, out var cookie))
                        UpsertHeader(request.Headers, "Cookie", cookie);
                    break;

                case "-u":
                case "--user":
                    if (TryNext(tokens, ref index, out var userPass))
                    {
                        var colon = userPass.IndexOf(':');
                        var user = colon >= 0 ? userPass[..colon] : userPass;
                        var pass = colon >= 0 ? userPass[(colon + 1)..] : string.Empty;
                        request.Auth = new AuthConfig
                        {
                            Type = AuthType.Basic,
                            Parameters =
                            [
                                new KeyValueItem { Key = "username", Value = user },
                                new KeyValueItem { Key = "password", Value = pass }
                            ]
                        };
                    }
                    break;

                case "-H":
                case "--header":
                    if (TryNext(tokens, ref index, out var headerLine))
                        AddHeaderLine(request.Headers, headerLine);
                    break;

                case "-d":
                case "--data":
                case "--data-raw":
                case "--data-ascii":
                case "--data-binary":
                    if (TryNext(tokens, ref index, out var data))
                        dataParts.Add((data, false));
                    break;

                case "--data-urlencode":
                    if (TryNext(tokens, ref index, out var encodedData))
                        dataParts.Add((encodedData, true));
                    break;

                case "--json":
                    if (TryNext(tokens, ref index, out var jsonData))
                    {
                        isJsonFlag = true;
                        dataParts.Add((jsonData, false));
                        if (!HasHeader(request.Headers, "Content-Type"))
                            request.Headers.Add(new KeyValueItem { Key = "Content-Type", Value = "application/json" });
                        if (!HasHeader(request.Headers, "Accept"))
                            request.Headers.Add(new KeyValueItem { Key = "Accept", Value = "application/json" });
                    }
                    break;

                case "-F":
                case "--form":
                case "--form-string":
                    if (TryNext(tokens, ref index, out var formField))
                        formParts.Add(ParseFormField(formField, token == "--form-string"));
                    break;

                case "--url":
                    if (TryNext(tokens, ref index, out var explicitUrl))
                        request.Url = explicitUrl;
                    break;

                case "-m":
                case "--max-time":
                    if (TryNext(tokens, ref index, out var secStr) && double.TryParse(secStr, out var secs))
                        request.Settings.TimeoutMs = (int)(secs * 1000);
                    break;

                default:
                    if (token.StartsWith("-X", StringComparison.Ordinal) && token.Length > 2)
                    {
                        request.Method = token[2..].ToUpperInvariant();
                    }
                    else if (token.StartsWith("-H", StringComparison.Ordinal) && token.Length > 2)
                    {
                        AddHeaderLine(request.Headers, token[2..]);
                    }
                    else if (token.StartsWith("--url=", StringComparison.Ordinal))
                    {
                        request.Url = token["--url=".Length..];
                    }
                    else if (!token.StartsWith('-') && string.IsNullOrEmpty(request.Url))
                    {
                        request.Url = token;
                    }
                    break;
            }
        }

        if (string.IsNullOrEmpty(request.Method))
            request.Method = forceGet ? "GET" : (dataParts.Count > 0 || formParts.Count > 0 ? "POST" : "GET");

        if (forceGet && dataParts.Count > 0)
        {
            foreach (var (val, _) in dataParts)
            {
                foreach (var pair in val.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = pair.IndexOf('=');
                    request.QueryParams.Add(new KeyValueItem
                    {
                        Key = eq >= 0 ? pair[..eq] : pair,
                        Value = eq >= 0 ? pair[(eq + 1)..] : string.Empty,
                        Enabled = true
                    });
                }
            }
        }
        else if (formParts.Count > 0)
        {
            request.Body.Mode = BodyMode.FormData;
            request.Body.FormData = formParts;
        }
        else if (dataParts.Count > 0)
        {
            var contentType = request.Headers
                .FirstOrDefault(h => h.Enabled && h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value
                ?? string.Empty;

            if (!isJsonFlag && (contentType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)
                                || (string.IsNullOrEmpty(contentType) && dataParts.All(d => d.UrlEncode || (d.Value.Contains('=') && !d.Value.TrimStart().StartsWith('{') && !d.Value.TrimStart().StartsWith('['))))))
            {
                request.Body.Mode = BodyMode.UrlEncoded;
                foreach (var (val, _) in dataParts)
                {
                    foreach (var pair in val.Split('&', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var eq = pair.IndexOf('=');
                        request.Body.UrlEncoded.Add(new KeyValueItem
                        {
                            Key = Uri.UnescapeDataString(eq >= 0 ? pair[..eq] : pair),
                            Value = Uri.UnescapeDataString(eq >= 0 ? pair[(eq + 1)..] : string.Empty),
                            Enabled = true
                        });
                    }
                }
            }
            else
            {
                request.Body.Mode = BodyMode.Raw;
                request.Body.Raw = string.Join("&", dataParts.Select(d => d.Value));
                request.Body.RawLanguage = DetectRawLanguage(contentType, request.Body.Raw);
            }
        }

        // 同步 URL 中的 Query Params 与 Path Variables
        var urlParams = BulkEditParser.SyncQueryParamsFromUrl(request.Url);
        if (urlParams.Count > 0)
            request.QueryParams.InsertRange(0, urlParams);

        foreach (var pathVar in BulkEditParser.ExtractPathVariableNames(request.Url))
            request.PathVariables.Add(new KeyValueItem { Key = pathVar, Value = string.Empty, Enabled = true });

        if (!string.IsNullOrEmpty(request.Url))
        {
            request.Name = Uri.TryCreate(request.Url, UriKind.Absolute, out var uri)
                ? $"{request.Method} {uri.AbsolutePath}"
                : $"{request.Method} {request.Url}";
        }

        return request;
    }

    private static RawBodyLanguage DetectRawLanguage(string contentType, string body)
    {
        if (contentType.Contains("json", StringComparison.OrdinalIgnoreCase)) return RawBodyLanguage.Json;
        if (contentType.Contains("xml", StringComparison.OrdinalIgnoreCase)) return RawBodyLanguage.Xml;
        if (contentType.Contains("html", StringComparison.OrdinalIgnoreCase)) return RawBodyLanguage.Html;
        if (contentType.Contains("javascript", StringComparison.OrdinalIgnoreCase)) return RawBodyLanguage.JavaScript;

        var trimmed = body.TrimStart();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('[')) return RawBodyLanguage.Json;
        if (trimmed.StartsWith('<')) return RawBodyLanguage.Xml;
        return RawBodyLanguage.Text;
    }

    private static KeyValueItem ParseFormField(string raw, bool isLiteralString)
    {
        var eq = raw.IndexOf('=');
        var key = eq >= 0 ? raw[..eq] : raw;
        var val = eq >= 0 ? raw[(eq + 1)..] : string.Empty;
        var isFile = !isLiteralString && val.StartsWith('@');
        return new KeyValueItem
        {
            Key = key,
            Value = isFile ? val[1..] : val,
            Type = isFile ? "file" : "text",
            Enabled = true
        };
    }

    private static void AddHeaderLine(List<KeyValueItem> headers, string line)
    {
        var colon = line.IndexOf(':');
        if (colon <= 0) return;
        var key = line[..colon].Trim();
        var value = line[(colon + 1)..].Trim();
        headers.Add(new KeyValueItem { Key = key, Value = value, Enabled = true });
    }

    private static bool HasHeader(List<KeyValueItem> headers, string key) =>
        headers.Any(h => h.Enabled && h.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    private static void UpsertHeader(List<KeyValueItem> headers, string key, string value)
    {
        var existing = headers.FirstOrDefault(h => h.Enabled && h.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) existing.Value = value;
        else headers.Add(new KeyValueItem { Key = key, Value = value, Enabled = true });
    }

    private static bool TryNext(List<string> tokens, ref int index, out string value)
    {
        if (index + 1 < tokens.Count)
        {
            value = tokens[++index];
            return true;
        }
        value = string.Empty;
        return false;
    }

    public static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inSingle = false;
        var inDouble = false;
        var inAnsiC = false;
        var hasToken = false;

        for (var i = 0; i < input.Length; i++)
        {
            var c = input[i];

            if (inSingle)
            {
                if (c == '\'') inSingle = false;
                else current.Append(c);
                continue;
            }

            if (inAnsiC)
            {
                if (c == '\'')
                {
                    inAnsiC = false;
                }
                else if (c == '\\' && i + 1 < input.Length)
                {
                    var next = input[++i];
                    current.Append(next switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        '\'' => '\'',
                        '"' => '"',
                        '\\' => '\\',
                        _ => next
                    });
                }
                else
                {
                    current.Append(c);
                }
                continue;
            }

            if (inDouble)
            {
                if (c == '"')
                {
                    inDouble = false;
                }
                else if (c == '\\' && i + 1 < input.Length && input[i + 1] is '"' or '\\' or '$' or '`')
                {
                    current.Append(input[++i]);
                }
                else if (c == '\\' && i + 1 < input.Length && (input[i + 1] == '\n' || (input[i + 1] == '\r' && i + 2 < input.Length && input[i + 2] == '\n')))
                {
                    if (input[i + 1] == '\r') i += 2;
                    else i += 1;
                }
                else
                {
                    current.Append(c);
                }
                continue;
            }

            // Unquoted
            if (c == '\\' && i + 1 < input.Length)
            {
                var next = input[i + 1];
                if (next == '\n') { i++; continue; }
                if (next == '\r' && i + 2 < input.Length && input[i + 2] == '\n') { i += 2; continue; }
                current.Append(next);
                hasToken = true;
                i++;
                continue;
            }

            if (c == '$' && i + 1 < input.Length && input[i + 1] == '\'')
            {
                inAnsiC = true;
                hasToken = true;
                i++;
                continue;
            }

            if (c == '\'')
            {
                inSingle = true;
                hasToken = true;
                continue;
            }

            if (c == '"')
            {
                inDouble = true;
                hasToken = true;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (hasToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
                continue;
            }

            current.Append(c);
            hasToken = true;
        }

        if (hasToken)
            tokens.Add(current.ToString());

        return tokens;
    }
}
