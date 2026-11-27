using System.Text;
using System.Text.Json;
using PostDesk.Core.Models;
using PostDesk.Core.Variables;
using PostDesk.Protocols.Http;

namespace PostDesk.Protocols.GraphQL;

public sealed record GraphQLFieldInfo(string Name, string TypeName, string Description);

public sealed class GraphQLSchemaSummary
{
    public string QueryTypeName { get; set; } = "Query";
    public string? MutationTypeName { get; set; }
    public string? SubscriptionTypeName { get; set; }
    public List<GraphQLFieldInfo> Queries { get; } = [];
    public List<GraphQLFieldInfo> Mutations { get; } = [];
    public List<GraphQLFieldInfo> Subscriptions { get; } = [];
}

/// <summary>
/// GraphQL 请求与 Introspection Schema 拉取客户端（零反射，兼容 NativeAOT）。
/// </summary>
public sealed class GraphQLClient
{
    private const string IntrospectionQuery = """
        query IntrospectionQuery {
          __schema {
            queryType { name }
            mutationType { name }
            subscriptionType { name }
            types {
              name
              kind
              fields {
                name
                description
                type {
                  name
                  kind
                  ofType { name kind ofType { name kind } }
                }
              }
            }
          }
        }
        """;

    private readonly HttpRequestExecutor _http = new();

    public Task<HttpResponseSnapshot> ExecuteAsync(
        string url,
        string query,
        string? variablesJson,
        IEnumerable<KeyValueItem>? headers,
        AuthConfig auth,
        VariableScope scope,
        CancellationToken cancellationToken = default)
    {
        var req = new RequestDefinition
        {
            Protocol = RequestProtocol.GraphQL,
            Method = "POST",
            Url = url,
            Headers = headers?.ToList() ?? [],
            Auth = auth,
            Body = new RequestBodyConfig
            {
                Mode = BodyMode.GraphQL,
                GraphQLQuery = query,
                GraphQLVariables = variablesJson ?? "{}"
            }
        };
        return _http.ExecuteAsync(req, scope, auth, cancellationToken);
    }

    public async Task<GraphQLSchemaSummary> IntrospectAsync(
        string url,
        IEnumerable<KeyValueItem>? headers,
        AuthConfig auth,
        VariableScope scope,
        CancellationToken cancellationToken = default)
    {
        var res = await ExecuteAsync(url, IntrospectionQuery, "{}", headers, auth, scope, cancellationToken);
        if (!string.IsNullOrEmpty(res.ErrorMessage))
            throw new InvalidOperationException($"GraphQL introspection failed: {res.ErrorMessage}");
        return ParseIntrospectionResponse(res.BodyText);
    }

    public static GraphQLSchemaSummary ParseIntrospectionResponse(string json)
    {
        var summary = new GraphQLSchemaSummary();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("__schema", out var schema))
            return summary;

        if (schema.TryGetProperty("queryType", out var qt) && qt.ValueKind == JsonValueKind.Object && qt.TryGetProperty("name", out var qn))
            summary.QueryTypeName = qn.GetString() ?? "Query";
        if (schema.TryGetProperty("mutationType", out var mt) && mt.ValueKind == JsonValueKind.Object && mt.TryGetProperty("name", out var mn))
            summary.MutationTypeName = mn.GetString();
        if (schema.TryGetProperty("subscriptionType", out var st) && st.ValueKind == JsonValueKind.Object && st.TryGetProperty("name", out var sn))
            summary.SubscriptionTypeName = sn.GetString();

        if (!schema.TryGetProperty("types", out var types) || types.ValueKind != JsonValueKind.Array)
            return summary;

        foreach (var type in types.EnumerateArray())
        {
            var name = type.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrEmpty(name)) continue;

            List<GraphQLFieldInfo>? target = name == summary.QueryTypeName ? summary.Queries
                : name == summary.MutationTypeName ? summary.Mutations
                : name == summary.SubscriptionTypeName ? summary.Subscriptions
                : null;

            if (target is null || !type.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var f in fields.EnumerateArray())
            {
                var fname = f.TryGetProperty("name", out var fn) ? fn.GetString() ?? "" : "";
                var desc = f.TryGetProperty("description", out var fd) && fd.ValueKind == JsonValueKind.String ? fd.GetString() ?? "" : "";
                var typeName = f.TryGetProperty("type", out var ft) ? FormatGraphQLType(ft) : "Any";
                if (!string.IsNullOrEmpty(fname))
                    target.Add(new GraphQLFieldInfo(fname, typeName, desc));
            }
        }

        return summary;
    }

    private static string FormatGraphQLType(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return "Any";
        var kind = el.TryGetProperty("kind", out var k) ? k.GetString() : "";
        var name = el.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        if (kind == "NON_NULL" && el.TryGetProperty("ofType", out var inner))
            return FormatGraphQLType(inner) + "!";
        if (kind == "LIST" && el.TryGetProperty("ofType", out var item))
            return "[" + FormatGraphQLType(item) + "]";
        return name ?? "Any";
    }
}
