using System.Text;
using PostDesk.Core.Auth;
using PostDesk.Core.Models;
using PostDesk.Core.Variables;

namespace PostDesk.Core.CodeGen;

[Flags]
public enum CodeGenOptionFlags
{
    None = 0,
    Multiline = 1 << 0,
    LongFormFlags = 1 << 1,
    LineContinuation = 1 << 2,
    QuoteType = 1 << 3,
    FollowRedirects = 1 << 4,
    FollowOriginalHttpMethod = 1 << 5,
    SilentMode = 1 << 6,
    IncludeBoilerplate = 1 << 7,
    UseEs6 = 1 << 8,
    Indentation = 1 << 9,
    TrimRequestBody = 1 << 10,
    TimeoutSeconds = 1 << 11,
    KeepPlaceholders = 1 << 12
}

public sealed record CodeGenOptions(
    string IndentChar = " ",
    int IndentCount = 2,
    bool FollowRedirects = true,
    bool TrimRequestBody = false,
    bool IncludeBoilerplate = true,
    bool LongFormFlags = true,
    bool Multiline = true,
    int TimeoutSeconds = 0,
    bool ResolveVariables = true,
    string LineContinuation = "\\",
    string QuoteType = "single",
    bool FollowOriginalHttpMethod = false,
    bool SilentMode = false,
    bool UseEs6 = true)
{
    public string Indent => new(IndentChar.Length > 0 ? IndentChar[0] : ' ', Math.Clamp(IndentCount, 0, 8));
}

public sealed record CodeGenTarget(string Id, string Language, string Variant, string DisplayName, string SyntaxKey);

public sealed class ResolvedHttpRequest
{
    public string Method { get; init; } = "GET";
    public string Url { get; init; } = string.Empty;
    public List<KeyValueItem> Headers { get; init; } = [];
    public BodyMode BodyMode { get; init; } = BodyMode.None;
    public RawBodyLanguage RawLanguage { get; init; } = RawBodyLanguage.Text;
    public string RawBody { get; init; } = string.Empty;
    public List<KeyValueItem> UrlEncoded { get; init; } = [];
    public List<KeyValueItem> FormData { get; init; } = [];
    public string? BinaryFilePath { get; init; }

    public static ResolvedHttpRequest Build(RequestDefinition req, VariableScope scope, AuthConfig effectiveAuth, bool resolveVars = true)
    {
        string R(string s) => resolveVars ? scope.Resolve(s) : s;

        var url = resolveVars
            ? scope.ResolveUrl(BulkEditParser.ApplyQueryParamsToUrl(req.Url, req.QueryParams), req.PathVariables)
            : BulkEditParser.ApplyQueryParamsToUrl(req.Url, req.QueryParams);

        var headers = req.Headers
            .Where(h => h.Enabled && !string.IsNullOrWhiteSpace(h.Key))
            .Select(h => new KeyValueItem { Key = R(h.Key), Value = R(h.Value), Enabled = true })
            .ToList();

        var rawBody = req.Body.Mode switch
        {
            BodyMode.Raw => R(req.Body.Raw),
            BodyMode.GraphQL => BuildGraphQLJson(R(req.Body.GraphQLQuery), R(req.Body.GraphQLVariables)),
            _ => string.Empty
        };

        if (resolveVars)
            AuthApplier.Apply(effectiveAuth, scope, req.Method, ref url, headers, Encoding.UTF8.GetBytes(rawBody));

        return new ResolvedHttpRequest
        {
            Method = req.Method.ToUpperInvariant(),
            Url = url,
            Headers = headers,
            BodyMode = req.Body.Mode == BodyMode.GraphQL ? BodyMode.Raw : req.Body.Mode,
            RawLanguage = req.Body.Mode == BodyMode.GraphQL ? RawBodyLanguage.Json : req.Body.RawLanguage,
            RawBody = rawBody,
            UrlEncoded = req.Body.UrlEncoded.Where(x => x.Enabled).Select(x => new KeyValueItem { Key = R(x.Key), Value = R(x.Value) }).ToList(),
            FormData = req.Body.FormData.Where(x => x.Enabled).Select(x => new KeyValueItem { Key = R(x.Key), Value = R(x.Value), Type = x.Type }).ToList(),
            BinaryFilePath = req.Body.BinaryFilePath
        };
    }

    private static string BuildGraphQLJson(string query, string variables)
    {
        var escapedQuery = System.Text.Json.JsonEncodedText.Encode(query).ToString();
        var vars = string.IsNullOrWhiteSpace(variables) ? "{}" : variables.Trim();
        return $"{{\"query\":\"{escapedQuery}\",\"variables\":{vars}}}";
    }
}

/// <summary>
/// 静态零反射代码生成器注册表，完整对齐 Postman (postman-code-generators) 语言与库覆盖范围。
/// </summary>
public static class CodeGeneratorRegistry
{
    public static IReadOnlyList<CodeGenTarget> Targets { get; } =
    [
        new("shell-curl", "Shell", "cURL", "cURL", "bash"),
        new("shell-httpie", "Shell", "HTTPie", "HTTPie", "bash"),
        new("shell-wget", "Shell", "Wget", "Wget", "bash"),
        new("csharp-httpclient", "C#", "HttpClient", "C# - HttpClient", "csharp"),
        new("csharp-restsharp", "C#", "RestSharp", "C# - RestSharp", "csharp"),
        new("python-requests", "Python", "Requests", "Python - Requests", "python"),
        new("python-http-client", "Python", "http.client", "Python - http.client", "python"),
        new("go-native", "Go", "Native", "Go - Native", "go"),
        new("js-fetch", "JavaScript", "Fetch", "JavaScript - Fetch", "javascript"),
        new("js-xhr", "JavaScript", "XHR", "JavaScript - XHR", "javascript"),
        new("js-jquery", "JavaScript", "jQuery", "JavaScript - jQuery", "javascript"),
        new("nodejs-axios", "NodeJs", "Axios", "NodeJs - Axios", "javascript"),
        new("nodejs-native", "NodeJs", "Native", "NodeJs - Native", "javascript"),
        new("java-okhttp", "Java", "OkHttp", "Java - OkHttp", "java"),
        new("java-httpclient", "Java", "HttpClient", "Java - java.net.http", "java"),
        new("java-unirest", "Java", "Unirest", "Java - Unirest", "java"),
        new("kotlin-okhttp", "Kotlin", "OkHttp", "Kotlin - OkHttp", "kotlin"),
        new("swift-urlsession", "Swift", "URLSession", "Swift - URLSession", "swift"),
        new("objc-nsurlsession", "Objective-C", "NSURLSession", "Objective-C - NSURLSession", "objectivec"),
        new("php-curl", "PHP", "cURL", "PHP - cURL", "php"),
        new("php-guzzle", "PHP", "Guzzle", "PHP - Guzzle", "php"),
        new("rust-reqwest", "Rust", "Reqwest", "Rust - Reqwest", "rust"),
        new("ruby-net-http", "Ruby", "Net::HTTP", "Ruby - Net::HTTP", "ruby"),
        new("dart-http", "Dart", "http", "Dart - http", "dart"),
        new("dart-dio", "Dart", "dio", "Dart - dio", "dart"),
        new("c-libcurl", "C", "libcurl", "C - libcurl", "c"),
        new("powershell-restmethod", "PowerShell", "RestMethod", "PowerShell - RestMethod", "powershell"),
        new("r-httr", "R", "httr", "R - httr", "r"),
        new("clojure-clj-http", "Clojure", "clj-http", "Clojure - clj-http", "clojure"),
        new("ocaml-cohttp", "OCaml", "Cohttp", "OCaml - Cohttp", "ocaml"),
        new("http-raw", "HTTP", "HTTP/1.1", "HTTP - Raw", "http")
    ];

    /// <summary>
    /// 返回指定目标语言支持的代码生成配置项集合，每个语言独立展示对应设置面板。
    /// </summary>
    public static CodeGenOptionFlags GetSupportedOptions(string targetId) => targetId switch
    {
        "shell-curl" =>
            CodeGenOptionFlags.Multiline |
            CodeGenOptionFlags.LongFormFlags |
            CodeGenOptionFlags.LineContinuation |
            CodeGenOptionFlags.QuoteType |
            CodeGenOptionFlags.TimeoutSeconds |
            CodeGenOptionFlags.FollowRedirects |
            CodeGenOptionFlags.FollowOriginalHttpMethod |
            CodeGenOptionFlags.TrimRequestBody |
            CodeGenOptionFlags.SilentMode |
            CodeGenOptionFlags.KeepPlaceholders,

        "shell-httpie" or "shell-wget" =>
            CodeGenOptionFlags.Multiline |
            CodeGenOptionFlags.TimeoutSeconds |
            CodeGenOptionFlags.FollowRedirects |
            CodeGenOptionFlags.TrimRequestBody |
            CodeGenOptionFlags.KeepPlaceholders,

        "http-raw" =>
            CodeGenOptionFlags.TrimRequestBody |
            CodeGenOptionFlags.KeepPlaceholders,

        "csharp-httpclient" or "csharp-restsharp" or "go-native" or "java-okhttp" or "java-httpclient"
            or "java-unirest" or "kotlin-okhttp" or "rust-reqwest" or "c-libcurl" =>
            CodeGenOptionFlags.IncludeBoilerplate |
            CodeGenOptionFlags.Indentation |
            CodeGenOptionFlags.TimeoutSeconds |
            CodeGenOptionFlags.FollowRedirects |
            CodeGenOptionFlags.TrimRequestBody |
            CodeGenOptionFlags.KeepPlaceholders,

        "swift-urlsession" or "objc-nsurlsession" =>
            CodeGenOptionFlags.IncludeBoilerplate |
            CodeGenOptionFlags.Indentation |
            CodeGenOptionFlags.TimeoutSeconds |
            CodeGenOptionFlags.TrimRequestBody |
            CodeGenOptionFlags.KeepPlaceholders,

        "js-fetch" or "nodejs-axios" or "nodejs-native" =>
            CodeGenOptionFlags.Indentation |
            CodeGenOptionFlags.TimeoutSeconds |
            CodeGenOptionFlags.FollowRedirects |
            CodeGenOptionFlags.TrimRequestBody |
            CodeGenOptionFlags.UseEs6 |
            CodeGenOptionFlags.KeepPlaceholders,

        "js-xhr" or "js-jquery" =>
            CodeGenOptionFlags.Indentation |
            CodeGenOptionFlags.TimeoutSeconds |
            CodeGenOptionFlags.TrimRequestBody |
            CodeGenOptionFlags.UseEs6 |
            CodeGenOptionFlags.KeepPlaceholders,

        "python-http-client" =>
            CodeGenOptionFlags.Indentation |
            CodeGenOptionFlags.TimeoutSeconds |
            CodeGenOptionFlags.TrimRequestBody |
            CodeGenOptionFlags.KeepPlaceholders,

        _ =>
            CodeGenOptionFlags.Indentation |
            CodeGenOptionFlags.TimeoutSeconds |
            CodeGenOptionFlags.FollowRedirects |
            CodeGenOptionFlags.TrimRequestBody |
            CodeGenOptionFlags.KeepPlaceholders
    };

    public static string Generate(string targetId, ResolvedHttpRequest req, CodeGenOptions? options = null)
    {
        var opt = options ?? new CodeGenOptions();
        return targetId switch
        {
            "shell-curl" => GenCurl(req, opt),
            "shell-httpie" => GenHttpie(req, opt),
            "shell-wget" => GenWget(req, opt),
            "csharp-httpclient" => GenCSharpHttpClient(req, opt),
            "csharp-restsharp" => GenCSharpRestSharp(req, opt),
            "python-requests" => GenPythonRequests(req, opt),
            "python-http-client" => GenPythonHttpClient(req, opt),
            "go-native" => GenGoNative(req, opt),
            "js-fetch" => GenJsFetch(req, opt),
            "js-xhr" => GenJsXhr(req, opt),
            "js-jquery" => GenJsJQuery(req, opt),
            "nodejs-axios" => GenNodeAxios(req, opt),
            "nodejs-native" => GenNodeNative(req, opt),
            "java-okhttp" => GenJavaOkHttp(req, opt),
            "java-httpclient" => GenJavaHttpClient(req, opt),
            "java-unirest" => GenJavaUnirest(req, opt),
            "kotlin-okhttp" => GenKotlinOkHttp(req, opt),
            "swift-urlsession" => GenSwiftUrlSession(req, opt),
            "objc-nsurlsession" => GenObjcUrlSession(req, opt),
            "php-curl" => GenPhpCurl(req, opt),
            "php-guzzle" => GenPhpGuzzle(req, opt),
            "rust-reqwest" => GenRustReqwest(req, opt),
            "ruby-net-http" => GenRubyNetHttp(req, opt),
            "dart-http" => GenDartHttp(req, opt),
            "dart-dio" => GenDartDio(req, opt),
            "c-libcurl" => GenCLibcurl(req, opt),
            "powershell-restmethod" => GenPowerShell(req, opt),
            "r-httr" => GenRHttr(req, opt),
            "clojure-clj-http" => GenClojure(req, opt),
            "ocaml-cohttp" => GenOCaml(req, opt),
            "http-raw" => GenRawHttp(req),
            _ => GenCurl(req, opt)
        };
    }

    private static string EscSingle(string s) => s.Replace("'", "'\\''");
    private static string EscDouble(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");

    private static string EffectiveBody(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        if (req.BodyMode == BodyMode.Raw)
            return opt.TrimRequestBody ? req.RawBody.Trim() : req.RawBody;
        if (req.BodyMode == BodyMode.UrlEncoded)
            return string.Join('&', req.UrlEncoded.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));
        return string.Empty;
    }

    private static string GenCurl(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var cont = string.IsNullOrEmpty(opt.LineContinuation) ? "\\" : opt.LineContinuation;
        var nl = opt.Multiline ? $" {cont}\n" : " ";
        var useDouble = string.Equals(opt.QuoteType, "double", StringComparison.OrdinalIgnoreCase);
        string Quote(string value) => (cont, useDouble) switch
        {
            ("`", false) => $"'{value.Replace("'", "''")}'",
            ("`", true) => $"\"{value.Replace("`", "``").Replace("$", "`$").Replace("\"", "`\"")}\"",
            ("^", true) => $"\"{EscDouble(value)}\"",
            (_, true) => $"\"{value.Replace("\\", "\\\\").Replace("$", "\\$").Replace("`", "\\`").Replace("\"", "\\\"")}\"",
            _ => $"'{EscSingle(value)}'"
        };

        var sb = new StringBuilder("curl");
        if (opt.SilentMode) sb.Append(opt.LongFormFlags ? " --silent" : " -s");
        if (opt.FollowRedirects) sb.Append(opt.LongFormFlags ? " --location" : " -L");
        if (opt.FollowRedirects && opt.FollowOriginalHttpMethod) sb.Append(" --post301 --post302 --post303");
        if (opt.TimeoutSeconds > 0) sb.Append(opt.LongFormFlags ? $" --max-time {opt.TimeoutSeconds}" : $" -m {opt.TimeoutSeconds}");
        if (req.Method != "GET" || req.BodyMode != BodyMode.None)
            sb.Append(opt.LongFormFlags ? $" --request {req.Method}" : $" -X {req.Method}");
        sb.Append($" {Quote(req.Url)}");

        var hFlag = opt.LongFormFlags ? "--header" : "-H";
        foreach (var h in req.Headers)
            sb.Append($"{nl}{hFlag} {Quote($"{h.Key}: {h.Value}")}");

        switch (req.BodyMode)
        {
            case BodyMode.Raw when !string.IsNullOrEmpty(req.RawBody):
                sb.Append($"{nl}{(opt.LongFormFlags ? "--data-raw" : "-d")} {Quote(EffectiveBody(req, opt))}");
                break;
            case BodyMode.UrlEncoded:
                foreach (var kv in req.UrlEncoded)
                    sb.Append($"{nl}--data-urlencode {Quote($"{kv.Key}={kv.Value}")}");
                break;
            case BodyMode.FormData:
                var fFlag = opt.LongFormFlags ? "--form" : "-F";
                foreach (var kv in req.FormData)
                {
                    var val = kv.Type == "file" ? $"@\"{EscDouble(kv.Value)}\"" : kv.Value;
                    sb.Append($"{nl}{fFlag} {Quote($"{kv.Key}={val}")}");
                }
                break;
            case BodyMode.Binary when !string.IsNullOrEmpty(req.BinaryFilePath):
                sb.Append($"{nl}--data-binary {Quote($"@{req.BinaryFilePath}")}");
                break;
        }
        return sb.ToString();
    }

    private static string GenHttpie(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var nl = opt.Multiline ? " \\\n" : " ";
        var sb = new StringBuilder();
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body) && req.BodyMode == BodyMode.Raw)
            sb.Append($"printf '%s' '{EscSingle(body)}' | ");
        sb.Append("http");
        if (opt.FollowRedirects) sb.Append(" --follow");
        if (opt.TimeoutSeconds > 0) sb.Append($" --timeout={opt.TimeoutSeconds}");
        sb.Append($" {req.Method} '{EscSingle(req.Url)}'");
        foreach (var h in req.Headers)
            sb.Append($"{nl}'{EscSingle(h.Key)}:{EscSingle(h.Value)}'");
        if (req.BodyMode == BodyMode.UrlEncoded)
        {
            sb.Append(" --form");
            foreach (var kv in req.UrlEncoded)
                sb.Append($"{nl}'{EscSingle(kv.Key)}={EscSingle(kv.Value)}'");
        }
        return sb.ToString();
    }

    private static string GenWget(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var nl = opt.Multiline ? " \\\n" : " ";
        var sb = new StringBuilder("wget --no-check-certificate --quiet");
        if (!opt.FollowRedirects) sb.Append(" --max-redirect=0");
        if (opt.TimeoutSeconds > 0) sb.Append($" --timeout={opt.TimeoutSeconds}");
        sb.Append($" --method {req.Method}");
        foreach (var h in req.Headers)
            sb.Append($"{nl}--header='{EscSingle(h.Key)}: {EscSingle(h.Value)}'");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.Append($"{nl}--body-data='{EscSingle(body)}'");
        sb.Append($"{nl}-O - '{EscSingle(req.Url)}'");
        return sb.ToString();
    }

    private static string GenCSharpHttpClient(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder();
        if (opt.IncludeBoilerplate)
        {
            sb.AppendLine("using var client = new HttpClient();");
        }
        sb.AppendLine($"using var request = new HttpRequestMessage(new HttpMethod(\"{req.Method}\"), \"{EscDouble(req.Url)}\");");
        string? contentType = null;
        foreach (var h in req.Headers)
        {
            if (h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                contentType = h.Value;
                continue;
            }
            sb.AppendLine($"request.Headers.TryAddWithoutValidation(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\");");
        }

        if (req.BodyMode == BodyMode.UrlEncoded)
        {
            sb.AppendLine("request.Content = new FormUrlEncodedContent(new[]");
            sb.AppendLine("{");
            foreach (var kv in req.UrlEncoded)
                sb.AppendLine($"{opt.Indent}new KeyValuePair<string, string>(\"{EscDouble(kv.Key)}\", \"{EscDouble(kv.Value)}\"),");
            sb.AppendLine("});");
        }
        else if (req.BodyMode == BodyMode.FormData)
        {
            sb.AppendLine("var content = new MultipartFormDataContent();");
            foreach (var kv in req.FormData)
            {
                if (kv.Type == "file")
                    sb.AppendLine($"content.Add(new StreamContent(File.OpenRead(\"{EscDouble(kv.Value)}\")), \"{EscDouble(kv.Key)}\", Path.GetFileName(\"{EscDouble(kv.Value)}\"));");
                else
                    sb.AppendLine($"content.Add(new StringContent(\"{EscDouble(kv.Value)}\"), \"{EscDouble(kv.Key)}\");");
            }
            sb.AppendLine("request.Content = content;");
        }
        else if (req.BodyMode == BodyMode.Raw && !string.IsNullOrEmpty(req.RawBody))
        {
            var mediaType = contentType?.Split(';')[0].Trim() ?? "application/json";
            sb.AppendLine($"request.Content = new StringContent(\"{EscDouble(EffectiveBody(req, opt))}\", System.Text.Encoding.UTF8, \"{EscDouble(mediaType)}\");");
        }

        sb.AppendLine("using var response = await client.SendAsync(request);");
        sb.AppendLine("response.EnsureSuccessStatusCode();");
        sb.Append("Console.WriteLine(await response.Content.ReadAsStringAsync());");
        return sb.ToString();
    }

    private static string GenCSharpRestSharp(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"var client = new RestClient(\"{EscDouble(req.Url)}\");");
        sb.AppendLine($"var request = new RestRequest(\"\", Method.{ToPascalMethod(req.Method)});");
        foreach (var h in req.Headers)
            sb.AppendLine($"request.AddHeader(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\");");
        if (req.BodyMode == BodyMode.Raw && !string.IsNullOrEmpty(req.RawBody))
            sb.AppendLine($"request.AddStringBody(\"{EscDouble(EffectiveBody(req, opt))}\", DataFormat.Json);");
        else if (req.BodyMode == BodyMode.UrlEncoded)
            foreach (var kv in req.UrlEncoded)
                sb.AppendLine($"request.AddParameter(\"{EscDouble(kv.Key)}\", \"{EscDouble(kv.Value)}\");");
        sb.AppendLine("var response = await client.ExecuteAsync(request);");
        sb.Append("Console.WriteLine(response.Content);");
        return sb.ToString();
    }

    private static string GenPythonRequests(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder();
        sb.AppendLine("import requests");
        sb.AppendLine();
        sb.AppendLine($"url = \"{EscDouble(req.Url)}\"");
        sb.AppendLine("headers = {");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}\"{EscDouble(h.Key)}\": \"{EscDouble(h.Value)}\",");
        sb.AppendLine("}");

        var extraArgs = new StringBuilder();
        if (!opt.FollowRedirects) extraArgs.Append(", allow_redirects=False");
        if (opt.TimeoutSeconds > 0) extraArgs.Append($", timeout={opt.TimeoutSeconds}");
        if (req.BodyMode == BodyMode.UrlEncoded)
        {
            sb.AppendLine("payload = {");
            foreach (var kv in req.UrlEncoded)
                sb.AppendLine($"{opt.Indent}\"{EscDouble(kv.Key)}\": \"{EscDouble(kv.Value)}\",");
            sb.AppendLine("}");
            sb.AppendLine($"response = requests.request(\"{req.Method}\", url, headers=headers, data=payload{extraArgs})");
        }
        else if (req.BodyMode == BodyMode.Raw && !string.IsNullOrEmpty(req.RawBody))
        {
            sb.AppendLine($"payload = \"{EscDouble(EffectiveBody(req, opt))}\"");
            sb.AppendLine($"response = requests.request(\"{req.Method}\", url, headers=headers, data=payload{extraArgs})");
        }
        else
        {
            sb.AppendLine($"response = requests.request(\"{req.Method}\", url, headers=headers{extraArgs})");
        }
        sb.Append("print(response.text)");
        return sb.ToString();
    }

    private static string GenPythonHttpClient(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        Uri.TryCreate(req.Url, UriKind.Absolute, out var uri);
        var host = uri is null ? "example.com" : (uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}");
        var path = uri?.PathAndQuery ?? "/";
        var connType = uri?.Scheme == "http" ? "HTTPConnection" : "HTTPSConnection";
        var sb = new StringBuilder();
        sb.AppendLine("import http.client");
        sb.AppendLine($"conn = http.client.{connType}(\"{EscDouble(host)}\")");
        sb.AppendLine($"payload = \"{EscDouble(EffectiveBody(req, opt))}\"");
        sb.AppendLine("headers = {");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}\"{EscDouble(h.Key)}\": \"{EscDouble(h.Value)}\",");
        sb.AppendLine("}");
        sb.AppendLine($"conn.request(\"{req.Method}\", \"{EscDouble(path)}\", payload, headers)");
        sb.AppendLine("res = conn.getresponse()");
        sb.Append("print(res.read().decode(\"utf-8\"))");
        return sb.ToString();
    }

    private static string GenGoNative(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder();
        sb.AppendLine("package main\n\nimport (\n\t\"fmt\"\n\t\"io\"\n\t\"net/http\"\n\t\"strings\"\n)\n\nfunc main() {");
        sb.AppendLine($"\turl := \"{EscDouble(req.Url)}\"");
        var body = EffectiveBody(req, opt);
        sb.AppendLine(string.IsNullOrEmpty(body)
            ? $"\treq, _ := http.NewRequest(\"{req.Method}\", url, nil)"
            : $"\tpayload := strings.NewReader(\"{EscDouble(body)}\")\n\treq, _ := http.NewRequest(\"{req.Method}\", url, payload)");
        foreach (var h in req.Headers)
            sb.AppendLine($"\treq.Header.Add(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\")");
        sb.AppendLine("\tres, err := http.DefaultClient.Do(req)\n\tif err != nil {\n\t\tpanic(err)\n\t}\n\tdefer res.Body.Close()\n\tbody, _ := io.ReadAll(res.Body)\n\tfmt.Println(string(body))\n}");
        return sb.ToString();
    }

    private static string GenJsFetch(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var decl = opt.UseEs6 ? "const" : "var";
        var sb = new StringBuilder();
        sb.AppendLine($"{decl} myHeaders = new Headers();");
        foreach (var h in req.Headers)
            sb.AppendLine($"myHeaders.append(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\");");

        var body = EffectiveBody(req, opt);
        sb.AppendLine($"{decl} requestOptions = {{");
        sb.AppendLine($"{opt.Indent}method: \"{req.Method}\",");
        sb.AppendLine($"{opt.Indent}headers: myHeaders,");
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"{opt.Indent}body: \"{EscDouble(body)}\",");
        sb.AppendLine($"{opt.Indent}redirect: \"{(opt.FollowRedirects ? "follow" : "manual")}\"");
        sb.AppendLine("};");
        if (opt.UseEs6)
            sb.Append($"fetch(\"{EscDouble(req.Url)}\", requestOptions)\n{opt.Indent}.then((response) => response.text())\n{opt.Indent}.then((result) => console.log(result))\n{opt.Indent}.catch((error) => console.error(error));");
        else
            sb.Append($"fetch(\"{EscDouble(req.Url)}\", requestOptions)\n{opt.Indent}.then(function(response) {{ return response.text(); }})\n{opt.Indent}.then(function(result) {{ console.log(result); }})\n{opt.Indent}.catch(function(error) {{ console.error(error); }});");
        return sb.ToString();
    }

    private static string GenJsXhr(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var decl = opt.UseEs6 ? "const" : "var";
        var sb = new StringBuilder();
        sb.AppendLine($"{decl} xhr = new XMLHttpRequest();");
        if (opt.TimeoutSeconds > 0) sb.AppendLine($"xhr.timeout = {opt.TimeoutSeconds * 1000};");
        sb.AppendLine($"xhr.open(\"{req.Method}\", \"{EscDouble(req.Url)}\");");
        foreach (var h in req.Headers)
            sb.AppendLine($"xhr.setRequestHeader(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\");");
        sb.AppendLine(opt.UseEs6 ? "xhr.onload = () => console.log(xhr.responseText);" : "xhr.onload = function() { console.log(xhr.responseText); };");
        var body = EffectiveBody(req, opt);
        sb.Append(string.IsNullOrEmpty(body) ? "xhr.send();" : $"xhr.send(\"{EscDouble(body)}\");");
        return sb.ToString();
    }

    private static string GenJsJQuery(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder();
        sb.AppendLine("$.ajax({");
        sb.AppendLine($"{opt.Indent}url: \"{EscDouble(req.Url)}\",");
        sb.AppendLine($"{opt.Indent}method: \"{req.Method}\",");
        if (opt.TimeoutSeconds > 0) sb.AppendLine($"{opt.Indent}timeout: {opt.TimeoutSeconds * 1000},");
        sb.AppendLine($"{opt.Indent}headers: {{");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}{opt.Indent}\"{EscDouble(h.Key)}\": \"{EscDouble(h.Value)}\",");
        sb.AppendLine($"{opt.Indent}}},");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"{opt.Indent}data: \"{EscDouble(body)}\",");
        sb.Append(opt.UseEs6 ? "}).done((response) => console.log(response));" : "}).done(function(response) { console.log(response); });");
        return sb.ToString();
    }

    private static string GenNodeAxios(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var decl = opt.UseEs6 ? "const" : "var";
        var sb = new StringBuilder();
        sb.AppendLine($"{decl} axios = require('axios');");
        sb.AppendLine($"{decl} config = {{");
        sb.AppendLine($"{opt.Indent}method: '{req.Method.ToLowerInvariant()}',");
        sb.AppendLine($"{opt.Indent}url: '{EscSingle(req.Url)}',");
        if (!opt.FollowRedirects) sb.AppendLine($"{opt.Indent}maxRedirects: 0,");
        if (opt.TimeoutSeconds > 0) sb.AppendLine($"{opt.Indent}timeout: {opt.TimeoutSeconds * 1000},");
        sb.AppendLine($"{opt.Indent}headers: {{");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}{opt.Indent}'{EscSingle(h.Key)}': '{EscSingle(h.Value)}',");
        sb.AppendLine($"{opt.Indent}}},");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"{opt.Indent}data: \"{EscDouble(body)}\",");
        sb.AppendLine("};");
        sb.Append(opt.UseEs6
            ? "axios.request(config).then((res) => console.log(res.data)).catch(console.error);"
            : "axios.request(config).then(function(res) { console.log(res.data); }).catch(console.error);");
        return sb.ToString();
    }

    private static string GenNodeNative(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        Uri.TryCreate(req.Url, UriKind.Absolute, out var uri);
        var mod = uri?.Scheme == "http" ? "http" : "https";
        var sb = new StringBuilder();
        sb.AppendLine($"const {mod} = require('{mod}');");
        sb.AppendLine($"const req = {mod}.request(\"{EscDouble(req.Url)}\", {{ method: '{req.Method}', headers: {{");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}'{EscSingle(h.Key)}': '{EscSingle(h.Value)}',");
        sb.AppendLine("} }, (res) => {\n  const chunks = [];\n  res.on('data', (c) => chunks.push(c));\n  res.on('end', () => console.log(Buffer.concat(chunks).toString()));\n});");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"req.write(\"{EscDouble(body)}\");");
        sb.Append("req.end();");
        return sb.ToString();
    }

    private static string GenJavaOkHttp(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder();
        sb.AppendLine("OkHttpClient client = new OkHttpClient().newBuilder().build();");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"RequestBody body = RequestBody.create(\"{EscDouble(body)}\", MediaType.parse(\"application/json\"));");
        sb.AppendLine("Request request = new Request.Builder()");
        sb.AppendLine($"{opt.Indent}.url(\"{EscDouble(req.Url)}\")");
        sb.AppendLine($"{opt.Indent}.method(\"{req.Method}\", {(string.IsNullOrEmpty(body) ? "null" : "body")})");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}.addHeader(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\")");
        sb.AppendLine($"{opt.Indent}.build();");
        sb.Append("Response response = client.newCall(request).execute();");
        return sb.ToString();
    }

    private static string GenJavaHttpClient(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder();
        sb.AppendLine("HttpClient client = HttpClient.newHttpClient();");
        var body = EffectiveBody(req, opt);
        var pub = string.IsNullOrEmpty(body) ? "HttpRequest.BodyPublishers.noBody()" : $"HttpRequest.BodyPublishers.ofString(\"{EscDouble(body)}\")";
        sb.AppendLine($"HttpRequest request = HttpRequest.newBuilder()\n{opt.Indent}.uri(URI.create(\"{EscDouble(req.Url)}\"))\n{opt.Indent}.method(\"{req.Method}\", {pub})");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}.header(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\")");
        sb.AppendLine($"{opt.Indent}.build();");
        sb.Append("HttpResponse<String> response = client.send(request, HttpResponse.BodyHandlers.ofString());");
        return sb.ToString();
    }

    private static string GenJavaUnirest(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder($"HttpResponse<String> response = Unirest.{req.Method.ToLowerInvariant()}(\"{EscDouble(req.Url)}\")");
        foreach (var h in req.Headers)
            sb.Append($"\n{opt.Indent}.header(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\")");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.Append($"\n{opt.Indent}.body(\"{EscDouble(body)}\")");
        sb.Append($"\n{opt.Indent}.asString();");
        return sb.ToString();
    }

    private static string GenKotlinOkHttp(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder();
        sb.AppendLine("val client = OkHttpClient()");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"val body = \"{EscDouble(body)}\".toRequestBody(\"application/json\".toMediaType())");
        sb.AppendLine("val request = Request.Builder()");
        sb.AppendLine($"{opt.Indent}.url(\"{EscDouble(req.Url)}\")");
        sb.AppendLine($"{opt.Indent}.method(\"{req.Method}\", {(string.IsNullOrEmpty(body) ? "null" : "body")})");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}.addHeader(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\")");
        sb.AppendLine($"{opt.Indent}.build()");
        sb.Append("val response = client.newCall(request).execute()");
        return sb.ToString();
    }

    private static string GenSwiftUrlSession(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder();
        sb.AppendLine("import Foundation");
        sb.AppendLine($"var request = URLRequest(url: URL(string: \"{EscDouble(req.Url)}\")!)");
        sb.AppendLine($"request.httpMethod = \"{req.Method}\"");
        foreach (var h in req.Headers)
            sb.AppendLine($"request.addValue(\"{EscDouble(h.Value)}\", forHTTPHeaderField: \"{EscDouble(h.Key)}\")");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"request.httpBody = \"{EscDouble(body)}\".data(using: .utf8)");
        sb.Append("let (data, _) = try await URLSession.shared.data(for: request)\nprint(String(data: data, encoding: .utf8) ?? \"\")");
        return sb.ToString();
    }

    private static string GenObjcUrlSession(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"NSMutableURLRequest *request = [NSMutableURLRequest requestWithURL:[NSURL URLWithString:@\"{EscDouble(req.Url)}\"]];");
        sb.AppendLine($"[request setHTTPMethod:@\"{req.Method}\"];");
        foreach (var h in req.Headers)
            sb.AppendLine($"[request setValue:@\"{EscDouble(h.Value)}\" forHTTPHeaderField:@\"{EscDouble(h.Key)}\"];");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"[request setHTTPBody:[@\"{EscDouble(body)}\" dataUsingEncoding:NSUTF8StringEncoding]];");
        sb.Append("[[[NSURLSession sharedSession] dataTaskWithRequest:request completionHandler:^(NSData *d, NSURLResponse *r, NSError *e) { NSLog(@\"%@\", [[NSString alloc] initWithData:d encoding:NSUTF8StringEncoding]); }] resume];");
        return sb.ToString();
    }

    private static string GenPhpCurl(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("<?php\n$curl = curl_init();\ncurl_setopt_array($curl, [\n");
        sb.AppendLine($"{opt.Indent}CURLOPT_URL => '{EscSingle(req.Url)}',");
        sb.AppendLine($"{opt.Indent}CURLOPT_RETURNTRANSFER => true,");
        sb.AppendLine($"{opt.Indent}CURLOPT_CUSTOMREQUEST => '{req.Method}',");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"{opt.Indent}CURLOPT_POSTFIELDS => '{EscSingle(body)}',");
        sb.AppendLine($"{opt.Indent}CURLOPT_HTTPHEADER => [");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}{opt.Indent}'{EscSingle(h.Key)}: {EscSingle(h.Value)}',");
        sb.AppendLine($"{opt.Indent}],");
        sb.Append("]);\n$response = curl_exec($curl);\ncurl_close($curl);\necho $response;");
        return sb.ToString();
    }

    private static string GenPhpGuzzle(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("<?php\n$client = new \\GuzzleHttp\\Client();\n$response = $client->request('" + req.Method + "', '" + EscSingle(req.Url) + "', [\n");
        sb.AppendLine($"{opt.Indent}'headers' => [");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}{opt.Indent}'{EscSingle(h.Key)}' => '{EscSingle(h.Value)}',");
        sb.AppendLine($"{opt.Indent}],");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"{opt.Indent}'body' => '{EscSingle(body)}',");
        sb.Append("]);\necho $response->getBody();");
        return sb.ToString();
    }

    private static string GenRustReqwest(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("let client = reqwest::Client::new();\n");
        sb.AppendLine($"let res = client.request(reqwest::Method::{req.Method}, \"{EscDouble(req.Url)}\")");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}.header(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\")");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"{opt.Indent}.body(\"{EscDouble(body)}\")");
        sb.Append($"{opt.Indent}.send().await?.text().await?;");
        return sb.ToString();
    }

    private static string GenRubyNetHttp(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("require \"uri\"\nrequire \"net/http\"\n\n");
        sb.AppendLine($"url = URI(\"{EscDouble(req.Url)}\")");
        sb.AppendLine("http = Net::HTTP.new(url.host, url.port)\nhttp.use_ssl = url.scheme == \"https\"");
        sb.AppendLine($"request = Net::HTTP::{ToPascalMethod(req.Method)}.new(url)");
        foreach (var h in req.Headers)
            sb.AppendLine($"request[\"{EscDouble(h.Key)}\"] = \"{EscDouble(h.Value)}\"");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"request.body = \"{EscDouble(body)}\"");
        sb.Append("response = http.request(request)\nputs response.read_body");
        return sb.ToString();
    }

    private static string GenDartHttp(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("import 'package:http/http.dart' as http;\n\n");
        sb.AppendLine($"var request = http.Request('{req.Method}', Uri.parse('{EscSingle(req.Url)}'));");
        foreach (var h in req.Headers)
            sb.AppendLine($"request.headers['{EscSingle(h.Key)}'] = '{EscSingle(h.Value)}';");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"request.body = \"{EscDouble(body)}\";");
        sb.Append("var response = await request.send();\nprint(await response.stream.bytesToString());");
        return sb.ToString();
    }

    private static string GenDartDio(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("import 'package:dio/dio.dart';\n\nvar dio = Dio();\nvar response = await dio.request(\n");
        sb.AppendLine($"{opt.Indent}'{EscSingle(req.Url)}',");
        sb.AppendLine($"{opt.Indent}options: Options(method: '{req.Method}', headers: {{");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}{opt.Indent}'{EscSingle(h.Key)}': '{EscSingle(h.Value)}',");
        sb.AppendLine($"{opt.Indent}}}),");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"{opt.Indent}data: \"{EscDouble(body)}\",");
        sb.Append(");\nprint(response.data);");
        return sb.ToString();
    }

    private static string GenCLibcurl(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("CURL *curl = curl_easy_init();\nif (curl) {\n");
        sb.AppendLine($"{opt.Indent}curl_easy_setopt(curl, CURLOPT_CUSTOMREQUEST, \"{req.Method}\");");
        sb.AppendLine($"{opt.Indent}curl_easy_setopt(curl, CURLOPT_URL, \"{EscDouble(req.Url)}\");");
        sb.AppendLine($"{opt.Indent}struct curl_slist *headers = NULL;");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}headers = curl_slist_append(headers, \"{EscDouble(h.Key)}: {EscDouble(h.Value)}\");");
        sb.AppendLine($"{opt.Indent}curl_easy_setopt(curl, CURLOPT_HTTPHEADER, headers);");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"{opt.Indent}curl_easy_setopt(curl, CURLOPT_POSTFIELDS, \"{EscDouble(body)}\");");
        sb.Append($"{opt.Indent}curl_easy_perform(curl);\n{opt.Indent}curl_easy_cleanup(curl);\n}}");
        return sb.ToString();
    }

    private static string GenPowerShell(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("$headers = @{}\n");
        foreach (var h in req.Headers)
            sb.AppendLine($"$headers.Add(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\")");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
        {
            sb.AppendLine($"$body = \"{EscDouble(body)}\"");
            sb.Append($"$response = Invoke-RestMethod '{EscSingle(req.Url)}' -Method '{req.Method}' -Headers $headers -Body $body\n$response");
        }
        else
        {
            sb.Append($"$response = Invoke-RestMethod '{EscSingle(req.Url)}' -Method '{req.Method}' -Headers $headers\n$response");
        }
        return sb.ToString();
    }

    private static string GenRHttr(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("library(httr)\nheaders <- c(\n");
        for (var i = 0; i < req.Headers.Count; i++)
        {
            var comma = i < req.Headers.Count - 1 ? "," : "";
            sb.AppendLine($"{opt.Indent}'{EscSingle(req.Headers[i].Key)}' = '{EscSingle(req.Headers[i].Value)}'{comma}");
        }
        sb.AppendLine(")");
        var body = EffectiveBody(req, opt);
        sb.Append(string.IsNullOrEmpty(body)
            ? $"res <- VERB(\"{req.Method}\", url = \"{EscDouble(req.Url)}\", add_headers(headers))\ncat(content(res, 'text'))"
            : $"body <- \"{EscDouble(body)}\"\nres <- VERB(\"{req.Method}\", url = \"{EscDouble(req.Url)}\", body = body, add_headers(headers))\ncat(content(res, 'text'))");
        return sb.ToString();
    }

    private static string GenClojure(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("(require '[clj-http.client :as client])\n");
        sb.AppendLine($"(client/request {{:method :{req.Method.ToLowerInvariant()} :url \"{EscDouble(req.Url)}\"");
        sb.Append($"{opt.Indent}:headers {{");
        foreach (var h in req.Headers)
            sb.Append($"\"{EscDouble(h.Key)}\" \"{EscDouble(h.Value)}\" ");
        sb.AppendLine("}");
        var body = EffectiveBody(req, opt);
        if (!string.IsNullOrEmpty(body))
            sb.AppendLine($"{opt.Indent}:body \"{EscDouble(body)}\"");
        sb.Append("})");
        return sb.ToString();
    }

    private static string GenOCaml(ResolvedHttpRequest req, CodeGenOptions opt)
    {
        var sb = new StringBuilder("open Lwt\nopen Cohttp\nopen Cohttp_lwt_unix\n\nlet headers = Header.of_list [\n");
        foreach (var h in req.Headers)
            sb.AppendLine($"{opt.Indent}(\"{EscDouble(h.Key)}\", \"{EscDouble(h.Value)}\");");
        sb.AppendLine("]");
        sb.Append($"let () = Lwt_main.run (Client.call ~headers (Code.method_of_string \"{req.Method}\") (Uri.of_string \"{EscDouble(req.Url)}\") >>= fun (_, body) -> Cohttp_lwt.Body.to_string body >|= print_endline)");
        return sb.ToString();
    }

    private static string GenRawHttp(ResolvedHttpRequest req)
    {
        Uri.TryCreate(req.Url, UriKind.Absolute, out var uri);
        var path = uri?.PathAndQuery ?? req.Url;
        var host = uri is null ? "" : (uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}");
        var sb = new StringBuilder();
        sb.AppendLine($"{req.Method} {path} HTTP/1.1");
        if (!string.IsNullOrEmpty(host) && !req.Headers.Any(h => h.Key.Equals("Host", StringComparison.OrdinalIgnoreCase)))
            sb.AppendLine($"Host: {host}");
        foreach (var h in req.Headers)
            sb.AppendLine($"{h.Key}: {h.Value}");
        sb.AppendLine();
        var body = EffectiveBody(req, new CodeGenOptions());
        if (!string.IsNullOrEmpty(body))
            sb.Append(body);
        return sb.ToString();
    }

    private static string ToPascalMethod(string method) =>
        method.Length == 0 ? "Get" : char.ToUpperInvariant(method[0]) + method[1..].ToLowerInvariant();
}
