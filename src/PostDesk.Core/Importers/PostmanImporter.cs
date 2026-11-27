using System.Text.Json;
using PostDesk.Core.Models;
using PostDesk.Core.Variables;

namespace PostDesk.Core.Importers;

public sealed class PostmanImportResult
{
    public List<ApiCollection> Collections { get; } = [];
    public List<VariableEnvironment> Environments { get; } = [];
    public List<KeyValueItem> Globals { get; } = [];
    public List<string> Warnings { get; } = [];
}

/// <summary>
/// 零反射（完全兼容 NativeAOT）Postman 导入器。
/// 支持：
/// - Postman Collection v2.1 / v2.0 (含完整 event/prerequest/test、auth、url、body、variable、description)
/// - Postman Environment JSON
/// - Postman Globals JSON
/// - Postman Data Dump 全量备份 JSON (含 collections / environments / globals)
/// </summary>
public static class PostmanImporter
{
    public static PostmanImportResult ImportJson(string json)
    {
        var result = new PostmanImportResult();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("Postman JSON root must be an object.");

        // 1. Postman Data Dump（完整备份文件）
        if (root.TryGetProperty("collections", out var collectionsEl) && collectionsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var colEl in collectionsEl.EnumerateArray())
            {
                if (colEl.ValueKind == JsonValueKind.Object)
                    result.Collections.Add(ParseCollection(colEl, result.Warnings));
            }

            if (root.TryGetProperty("environments", out var envsEl) && envsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var envEl in envsEl.EnumerateArray())
                {
                    if (envEl.ValueKind == JsonValueKind.Object)
                        result.Environments.Add(ParseEnvironment(envEl));
                }
            }

            if (root.TryGetProperty("globals", out var globalsEl))
            {
                if (globalsEl.ValueKind == JsonValueKind.Array)
                    result.Globals.AddRange(ParseVariableArray(globalsEl));
                else if (globalsEl.ValueKind == JsonValueKind.Object && globalsEl.TryGetProperty("values", out var gv))
                    result.Globals.AddRange(ParseVariableArray(gv));
            }

            return result;
        }

        // 2. Postman Collection v2.0 / v2.1
        if (root.TryGetProperty("info", out _) && root.TryGetProperty("item", out _))
        {
            result.Collections.Add(ParseCollection(root, result.Warnings));
            return result;
        }

        // 3. Postman Environment / Globals
        if (root.TryGetProperty("values", out var valuesEl) && valuesEl.ValueKind == JsonValueKind.Array)
        {
            var scope = GetString(root, "_postman_variable_scope");
            if (string.Equals(scope, "globals", StringComparison.OrdinalIgnoreCase))
                result.Globals.AddRange(ParseVariableArray(valuesEl));
            else
                result.Environments.Add(ParseEnvironment(root));
            return result;
        }

        throw new FormatException("Unrecognized Postman JSON format.");
    }

    private static ApiCollection ParseCollection(JsonElement el, List<string> warnings)
    {
        var collection = new ApiCollection();

        if (el.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            collection.Id = GetString(info, "_postman_id") ?? collection.Id;
            collection.Name = GetString(info, "name") ?? "Imported Collection";
            collection.Description = ReadDescription(info);
        }
        else
        {
            collection.Id = GetString(el, "id") ?? collection.Id;
            collection.Name = GetString(el, "name") ?? "Imported Collection";
            collection.Description = ReadDescription(el);
        }

        if (el.TryGetProperty("auth", out var authEl))
            collection.Auth = ParseAuth(authEl, AuthType.NoAuth);

        if (el.TryGetProperty("event", out var eventEl))
            collection.Scripts = ParseEvents(eventEl);

        if (el.TryGetProperty("variable", out var varEl) && varEl.ValueKind == JsonValueKind.Array)
            collection.Variables = ParseVariableArray(varEl);

        if (el.TryGetProperty("item", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in itemsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (item.TryGetProperty("item", out var childItems) && childItems.ValueKind == JsonValueKind.Array)
                    collection.Folders.Add(ParseFolder(item, warnings));
                else if (item.TryGetProperty("request", out _))
                    collection.Requests.Add(ParseRequestItem(item, warnings));
            }
        }

        return collection;
    }

    private static CollectionFolder ParseFolder(JsonElement el, List<string> warnings)
    {
        var folder = new CollectionFolder
        {
            Id = GetString(el, "id") ?? Guid.NewGuid().ToString("N"),
            Name = GetString(el, "name") ?? "Folder",
            Description = ReadDescription(el)
        };

        if (el.TryGetProperty("auth", out var authEl))
            folder.Auth = ParseAuth(authEl, AuthType.Inherit);

        if (el.TryGetProperty("event", out var eventEl))
            folder.Scripts = ParseEvents(eventEl);

        if (el.TryGetProperty("item", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in itemsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (item.TryGetProperty("item", out var childItems) && childItems.ValueKind == JsonValueKind.Array)
                    folder.Folders.Add(ParseFolder(item, warnings));
                else if (item.TryGetProperty("request", out _))
                    folder.Requests.Add(ParseRequestItem(item, warnings));
            }
        }

        return folder;
    }

    private static RequestDefinition ParseRequestItem(JsonElement itemEl, List<string> warnings)
    {
        var req = new RequestDefinition
        {
            Id = GetString(itemEl, "id") ?? Guid.NewGuid().ToString("N"),
            Name = GetString(itemEl, "name") ?? "Untitled Request",
            Protocol = RequestProtocol.Http
        };

        if (itemEl.TryGetProperty("event", out var eventEl))
            req.Scripts = ParseEvents(eventEl);

        if (!itemEl.TryGetProperty("request", out var reqEl))
            return req;

        if (reqEl.ValueKind == JsonValueKind.String)
        {
            req.Url = reqEl.GetString() ?? string.Empty;
            return req;
        }

        if (reqEl.ValueKind != JsonValueKind.Object)
            return req;

        req.Method = (GetString(reqEl, "method") ?? "GET").ToUpperInvariant();
        req.Description = ReadDescription(reqEl);

        if (reqEl.TryGetProperty("auth", out var authEl))
            req.Auth = ParseAuth(authEl, AuthType.Inherit);

        if (reqEl.TryGetProperty("header", out var headerEl))
        {
            if (headerEl.ValueKind == JsonValueKind.Array)
                req.Headers = ParseKeyValueArray(headerEl);
            else if (headerEl.ValueKind == JsonValueKind.String)
                req.Headers = BulkEditParser.ParseBulkText(headerEl.GetString());
        }

        if (reqEl.TryGetProperty("url", out var urlEl))
            ParseUrl(urlEl, req);

        if (reqEl.TryGetProperty("body", out var bodyEl) && bodyEl.ValueKind == JsonValueKind.Object)
            req.Body = ParseBody(bodyEl);

        if (req.Body.Mode == BodyMode.GraphQL)
            req.Protocol = RequestProtocol.GraphQL;

        return req;
    }

    private static void ParseUrl(JsonElement urlEl, RequestDefinition req)
    {
        if (urlEl.ValueKind == JsonValueKind.String)
        {
            req.Url = urlEl.GetString() ?? string.Empty;
            req.QueryParams = BulkEditParser.SyncQueryParamsFromUrl(req.Url);
            return;
        }

        if (urlEl.ValueKind != JsonValueKind.Object) return;

        req.Url = GetString(urlEl, "raw") ?? BuildRawUrlFromParts(urlEl);

        if (urlEl.TryGetProperty("query", out var queryEl) && queryEl.ValueKind == JsonValueKind.Array)
            req.QueryParams = ParseKeyValueArray(queryEl);
        else
            req.QueryParams = BulkEditParser.SyncQueryParamsFromUrl(req.Url);

        if (urlEl.TryGetProperty("variable", out var pathVarEl) && pathVarEl.ValueKind == JsonValueKind.Array)
            req.PathVariables = ParseKeyValueArray(pathVarEl);
        else
        {
            foreach (var name in BulkEditParser.ExtractPathVariableNames(req.Url))
                req.PathVariables.Add(new KeyValueItem { Key = name, Value = string.Empty, Enabled = true });
        }
    }

    private static string BuildRawUrlFromParts(JsonElement urlEl)
    {
        var protocol = GetString(urlEl, "protocol");
        var host = string.Empty;
        if (urlEl.TryGetProperty("host", out var hostEl))
        {
            host = hostEl.ValueKind == JsonValueKind.Array
                ? string.Join('.', hostEl.EnumerateArray().Select(x => x.GetString() ?? string.Empty))
                : hostEl.GetString() ?? string.Empty;
        }

        var port = GetString(urlEl, "port");
        var path = string.Empty;
        if (urlEl.TryGetProperty("path", out var pathEl))
        {
            path = pathEl.ValueKind == JsonValueKind.Array
                ? "/" + string.Join('/', pathEl.EnumerateArray().Select(x => x.GetString() ?? string.Empty))
                : pathEl.GetString() ?? string.Empty;
        }

        var prefix = string.IsNullOrEmpty(protocol) ? string.Empty : $"{protocol}://";
        var portPart = string.IsNullOrEmpty(port) ? string.Empty : $":{port}";
        return $"{prefix}{host}{portPart}{path}";
    }

    private static RequestBodyConfig ParseBody(JsonElement bodyEl)
    {
        var body = new RequestBodyConfig();
        var mode = GetString(bodyEl, "mode") ?? "none";

        body.Mode = mode.ToLowerInvariant() switch
        {
            "raw" => BodyMode.Raw,
            "urlencoded" => BodyMode.UrlEncoded,
            "formdata" => BodyMode.FormData,
            "file" => BodyMode.Binary,
            "graphql" => BodyMode.GraphQL,
            _ => BodyMode.None
        };

        if (bodyEl.TryGetProperty("raw", out var rawEl) && rawEl.ValueKind == JsonValueKind.String)
            body.Raw = rawEl.GetString() ?? string.Empty;

        if (bodyEl.TryGetProperty("options", out var optEl) && optEl.ValueKind == JsonValueKind.Object
            && optEl.TryGetProperty("raw", out var rawOpt) && rawOpt.ValueKind == JsonValueKind.Object)
        {
            var lang = GetString(rawOpt, "language") ?? "text";
            body.RawLanguage = lang.ToLowerInvariant() switch
            {
                "json" => RawBodyLanguage.Json,
                "xml" => RawBodyLanguage.Xml,
                "html" => RawBodyLanguage.Html,
                "javascript" => RawBodyLanguage.JavaScript,
                _ => RawBodyLanguage.Text
            };
        }

        if (bodyEl.TryGetProperty("urlencoded", out var urlEncEl) && urlEncEl.ValueKind == JsonValueKind.Array)
            body.UrlEncoded = ParseKeyValueArray(urlEncEl);

        if (bodyEl.TryGetProperty("formdata", out var formEl) && formEl.ValueKind == JsonValueKind.Array)
            body.FormData = ParseKeyValueArray(formEl);

        if (bodyEl.TryGetProperty("file", out var fileEl) && fileEl.ValueKind == JsonValueKind.Object)
            body.BinaryFilePath = GetString(fileEl, "src");

        if (bodyEl.TryGetProperty("graphql", out var gqlEl) && gqlEl.ValueKind == JsonValueKind.Object)
        {
            body.GraphQLQuery = GetString(gqlEl, "query") ?? string.Empty;
            body.GraphQLVariables = GetString(gqlEl, "variables") ?? string.Empty;
        }

        return body;
    }

    private static AuthConfig ParseAuth(JsonElement authEl, AuthType defaultType)
    {
        if (authEl.ValueKind != JsonValueKind.Object)
            return new AuthConfig { Type = defaultType };

        var typeStr = GetString(authEl, "type") ?? string.Empty;
        var type = typeStr.ToLowerInvariant() switch
        {
            "noauth" => AuthType.NoAuth,
            "apikey" => AuthType.ApiKey,
            "bearer" => AuthType.Bearer,
            "basic" => AuthType.Basic,
            "digest" => AuthType.Digest,
            "oauth1" => AuthType.OAuth1,
            "oauth2" => AuthType.OAuth2,
            "awsv4" => AuthType.AwsSigV4,
            "hawk" => AuthType.Hawk,
            "ntlm" => AuthType.Ntlm,
            "jwt" => AuthType.JwtBearer,
            "edgegrid" => AuthType.AkamaiEdgeGrid,
            _ => defaultType
        };

        var config = new AuthConfig { Type = type };
        if (!string.IsNullOrEmpty(typeStr) && authEl.TryGetProperty(typeStr, out var paramsEl))
        {
            if (paramsEl.ValueKind == JsonValueKind.Array)
            {
                config.Parameters = ParseKeyValueArray(paramsEl);
            }
            else if (paramsEl.ValueKind == JsonValueKind.Object)
            {
                // Postman v2.0 object style
                foreach (var prop in paramsEl.EnumerateObject())
                {
                    config.Parameters.Add(new KeyValueItem
                    {
                        Key = prop.Name,
                        Value = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? "" : prop.Value.ToString(),
                        Enabled = true
                    });
                }
            }
        }

        return config;
    }

    private static ScriptBlock ParseEvents(JsonElement eventEl)
    {
        var block = new ScriptBlock();
        if (eventEl.ValueKind != JsonValueKind.Array) return block;

        foreach (var ev in eventEl.EnumerateArray())
        {
            if (ev.ValueKind != JsonValueKind.Object) continue;
            var listen = GetString(ev, "listen");
            if (!ev.TryGetProperty("script", out var scriptEl) || scriptEl.ValueKind != JsonValueKind.Object)
                continue;

            var code = string.Empty;
            if (scriptEl.TryGetProperty("exec", out var execEl))
            {
                if (execEl.ValueKind == JsonValueKind.Array)
                    code = string.Join('\n', execEl.EnumerateArray().Select(l => l.GetString() ?? string.Empty));
                else if (execEl.ValueKind == JsonValueKind.String)
                    code = execEl.GetString() ?? string.Empty;
            }

            if (string.Equals(listen, "prerequest", StringComparison.OrdinalIgnoreCase))
                block.PreRequest = string.IsNullOrEmpty(block.PreRequest) ? code : block.PreRequest + "\n" + code;
            else if (string.Equals(listen, "test", StringComparison.OrdinalIgnoreCase))
                block.PostResponse = string.IsNullOrEmpty(block.PostResponse) ? code : block.PostResponse + "\n" + code;
        }

        return block;
    }

    private static VariableEnvironment ParseEnvironment(JsonElement el)
    {
        var env = new VariableEnvironment
        {
            Id = GetString(el, "id") ?? Guid.NewGuid().ToString("N"),
            Name = GetString(el, "name") ?? "Imported Environment"
        };

        if (el.TryGetProperty("values", out var valuesEl) && valuesEl.ValueKind == JsonValueKind.Array)
            env.Values = ParseVariableArray(valuesEl);

        return env;
    }

    private static List<KeyValueItem> ParseVariableArray(JsonElement arr)
    {
        var list = new List<KeyValueItem>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var disabled = item.TryGetProperty("disabled", out var d) && d.ValueKind == JsonValueKind.True;
            var enabled = !disabled;
            if (item.TryGetProperty("enabled", out var en) && en.ValueKind is JsonValueKind.True or JsonValueKind.False)
                enabled = en.GetBoolean();

            list.Add(new KeyValueItem
            {
                Key = GetString(item, "key") ?? string.Empty,
                Value = GetStringOrRaw(item, "value"),
                Description = ReadDescription(item),
                Type = GetString(item, "type") ?? "default",
                Enabled = enabled
            });
        }
        return list;
    }

    private static List<KeyValueItem> ParseKeyValueArray(JsonElement arr)
    {
        var list = new List<KeyValueItem>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var disabled = item.TryGetProperty("disabled", out var d) && d.ValueKind == JsonValueKind.True;
            var type = GetString(item, "type") ?? "text";
            var val = type == "file" ? (GetString(item, "src") ?? GetStringOrRaw(item, "value")) : GetStringOrRaw(item, "value");

            list.Add(new KeyValueItem
            {
                Key = GetString(item, "key") ?? string.Empty,
                Value = val,
                Description = ReadDescription(item),
                Enabled = !disabled,
                Type = type,
                ContentType = GetString(item, "contentType")
            });
        }
        return list;
    }

    private static string ReadDescription(JsonElement el)
    {
        if (!el.TryGetProperty("description", out var desc)) return string.Empty;
        if (desc.ValueKind == JsonValueKind.String) return desc.GetString() ?? string.Empty;
        if (desc.ValueKind == JsonValueKind.Object) return GetString(desc, "content") ?? string.Empty;
        return string.Empty;
    }

    private static string? GetString(JsonElement el, string prop)
    {
        if (el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
            return v.GetString();
        return null;
    }

    private static string GetStringOrRaw(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v) || v.ValueKind == JsonValueKind.Null)
            return string.Empty;
        return v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : v.ToString();
    }
}
