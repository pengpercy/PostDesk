using System.Text;
using System.Text.Json;
using PostDesk.Core.Models;

namespace PostDesk.Core.Exporters;

/// <summary>
/// 零反射 Postman Collection v2.1.0 与 Environment 无损导出器。
/// </summary>
public static class PostmanExporter
{
    public static string ExportCollectionV21(ApiCollection collection)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions
        {
            Indented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
        {
            w.WriteStartObject();

            w.WriteStartObject("info");
            w.WriteString("_postman_id", collection.Id);
            w.WriteString("name", collection.Name);
            if (!string.IsNullOrEmpty(collection.Description))
                w.WriteString("description", collection.Description);
            w.WriteString("schema", "https://schema.getpostman.com/json/collection/v2.1.0/collection.json");
            w.WriteEndObject();

            w.WriteStartArray("item");
            foreach (var folder in collection.Folders)
                WriteFolder(w, folder);
            foreach (var req in collection.Requests)
                WriteRequestItem(w, req);
            w.WriteEndArray();

            WriteEvents(w, collection.Scripts);
            WriteAuth(w, collection.Auth);

            if (collection.Variables.Count > 0)
            {
                w.WriteStartArray("variable");
                foreach (var v in collection.Variables)
                {
                    w.WriteStartObject();
                    w.WriteString("key", v.Key);
                    w.WriteString("value", v.Value);
                    if (!v.Enabled) w.WriteBoolean("disabled", true);
                    if (!string.IsNullOrEmpty(v.Description)) w.WriteString("description", v.Description);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }

            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string ExportEnvironment(VariableEnvironment env)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions
        {
            Indented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
        {
            w.WriteStartObject();
            w.WriteString("id", env.Id);
            w.WriteString("name", env.Name);
            w.WriteStartArray("values");
            foreach (var v in env.Values)
            {
                w.WriteStartObject();
                w.WriteString("key", v.Key);
                w.WriteString("value", v.Value);
                w.WriteString("type", string.IsNullOrEmpty(v.Type) ? "default" : v.Type);
                w.WriteBoolean("enabled", v.Enabled);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteString("_postman_variable_scope", "environment");
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteFolder(Utf8JsonWriter w, CollectionFolder folder)
    {
        w.WriteStartObject();
        w.WriteString("name", folder.Name);
        if (!string.IsNullOrEmpty(folder.Description))
            w.WriteString("description", folder.Description);

        w.WriteStartArray("item");
        foreach (var sub in folder.Folders) WriteFolder(w, sub);
        foreach (var req in folder.Requests) WriteRequestItem(w, req);
        w.WriteEndArray();

        WriteEvents(w, folder.Scripts);
        WriteAuth(w, folder.Auth);
        w.WriteEndObject();
    }

    private static void WriteRequestItem(Utf8JsonWriter w, RequestDefinition req)
    {
        w.WriteStartObject();
        w.WriteString("name", req.Name);
        WriteEvents(w, req.Scripts);

        w.WriteStartObject("request");
        WriteAuth(w, req.Auth);
        w.WriteString("method", req.Method);

        w.WriteStartArray("header");
        foreach (var h in req.Headers) WriteKeyValue(w, h);
        w.WriteEndArray();

        if (req.Body.Mode != BodyMode.None)
            WriteBody(w, req.Body);

        w.WriteStartObject("url");
        w.WriteString("raw", req.Url);
        if (req.QueryParams.Count > 0)
        {
            w.WriteStartArray("query");
            foreach (var q in req.QueryParams) WriteKeyValue(w, q);
            w.WriteEndArray();
        }
        if (req.PathVariables.Count > 0)
        {
            w.WriteStartArray("variable");
            foreach (var pv in req.PathVariables) WriteKeyValue(w, pv);
            w.WriteEndArray();
        }
        w.WriteEndObject();

        if (!string.IsNullOrEmpty(req.Description))
            w.WriteString("description", req.Description);
        w.WriteEndObject();

        w.WriteStartArray("response");
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteBody(Utf8JsonWriter w, RequestBodyConfig body)
    {
        w.WriteStartObject("body");
        switch (body.Mode)
        {
            case BodyMode.Raw:
                w.WriteString("mode", "raw");
                w.WriteString("raw", body.Raw);
                w.WriteStartObject("options");
                w.WriteStartObject("raw");
                w.WriteString("language", body.RawLanguage.ToString().ToLowerInvariant());
                w.WriteEndObject();
                w.WriteEndObject();
                break;
            case BodyMode.UrlEncoded:
                w.WriteString("mode", "urlencoded");
                w.WriteStartArray("urlencoded");
                foreach (var item in body.UrlEncoded) WriteKeyValue(w, item);
                w.WriteEndArray();
                break;
            case BodyMode.FormData:
                w.WriteString("mode", "formdata");
                w.WriteStartArray("formdata");
                foreach (var item in body.FormData) WriteKeyValue(w, item);
                w.WriteEndArray();
                break;
            case BodyMode.Binary:
                w.WriteString("mode", "file");
                w.WriteStartObject("file");
                w.WriteString("src", body.BinaryFilePath ?? string.Empty);
                w.WriteEndObject();
                break;
            case BodyMode.GraphQL:
                w.WriteString("mode", "graphql");
                w.WriteStartObject("graphql");
                w.WriteString("query", body.GraphQLQuery);
                w.WriteString("variables", body.GraphQLVariables);
                w.WriteEndObject();
                break;
        }
        w.WriteEndObject();
    }

    private static void WriteAuth(Utf8JsonWriter w, AuthConfig auth)
    {
        if (auth.Type == AuthType.Inherit) return;
        var typeKey = auth.Type switch
        {
            AuthType.NoAuth => "noauth",
            AuthType.ApiKey => "apikey",
            AuthType.Bearer => "bearer",
            AuthType.Basic => "basic",
            AuthType.Digest => "digest",
            AuthType.OAuth1 => "oauth1",
            AuthType.OAuth2 => "oauth2",
            AuthType.AwsSigV4 => "awsv4",
            AuthType.Hawk => "hawk",
            AuthType.Ntlm => "ntlm",
            AuthType.JwtBearer => "jwt",
            AuthType.AkamaiEdgeGrid => "edgegrid",
            _ => "noauth"
        };

        w.WriteStartObject("auth");
        w.WriteString("type", typeKey);
        if (auth.Parameters.Count > 0 && auth.Type != AuthType.NoAuth)
        {
            w.WriteStartArray(typeKey);
            foreach (var p in auth.Parameters)
            {
                w.WriteStartObject();
                w.WriteString("key", p.Key);
                w.WriteString("value", p.Value);
                w.WriteString("type", "string");
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        w.WriteEndObject();
    }

    private static void WriteEvents(Utf8JsonWriter w, ScriptBlock scripts)
    {
        var hasPre = !string.IsNullOrWhiteSpace(scripts.PreRequest);
        var hasPost = !string.IsNullOrWhiteSpace(scripts.PostResponse);
        if (!hasPre && !hasPost) return;

        w.WriteStartArray("event");
        if (hasPre) WriteSingleEvent(w, "prerequest", scripts.PreRequest);
        if (hasPost) WriteSingleEvent(w, "test", scripts.PostResponse);
        w.WriteEndArray();
    }

    private static void WriteSingleEvent(Utf8JsonWriter w, string listen, string script)
    {
        w.WriteStartObject();
        w.WriteString("listen", listen);
        w.WriteStartObject("script");
        w.WriteString("type", "text/javascript");
        w.WriteStartArray("exec");
        foreach (var line in script.Replace("\r\n", "\n").Split('\n'))
            w.WriteStringValue(line);
        w.WriteEndArray();
        w.WriteEndObject();
        w.WriteEndObject();
    }

    private static void WriteKeyValue(Utf8JsonWriter w, KeyValueItem item)
    {
        w.WriteStartObject();
        w.WriteString("key", item.Key);
        if (item.Type == "file")
            w.WriteString("src", item.Value);
        else
            w.WriteString("value", item.Value);
        if (!string.IsNullOrEmpty(item.Description))
            w.WriteString("description", item.Description);
        if (!item.Enabled)
            w.WriteBoolean("disabled", true);
        if (!string.IsNullOrEmpty(item.Type))
            w.WriteString("type", item.Type);
        w.WriteEndObject();
    }
}
