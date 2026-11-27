using PostDesk.Core.Models;

namespace PostDesk.ViewModels;

internal static class DemoRequests
{
    public const string QuoteJson = """
        {
          "quoteReference": "SPOT-260914-08142",
          "status": "AVAILABLE",
          "validUntil": "2026-09-17T23:59:59Z",
          "origin": {
            "unLocationCode": "CNSHA",
            "name": "Shanghai"
          },
          "destination": {
            "unLocationCode": "NLRTM",
            "name": "Rotterdam"
          },
          "equipment": { "type": "40HC", "quantity": 1 },
          "rates": [
            { "currency": "USD", "totalAmount": 1840.00 }
          ],
          "transitTimeDays": 34,
          "directService": false
        }
        """;

    private const string QuoteBody = """
        {
          "origin": "CNSHA",
          "destination": "NLRTM",
          "equipment": "40HC"
        }
        """;

    private const string BeforeQuote = """
        // 按需自动获取 OAuth token (client_credentials + Basic, 按 scope 缓存)
        const scope = "instantquote:write:be";
        const tokenUrl = pm.collectionVariables.get("tokenUrl");
        const clientId = pm.collectionVariables.get("clientId");
        const clientSecret = pm.collectionVariables.get("clientSecret");
        if (!clientId || !clientSecret) {
            throw new Error("请先在 Collection Variables 中填写 clientId / clientSecret");
        }
        const key = "token." + scope.replace(/[^a-zA-Z0-9]/g, "_");
        const expKey = key + ".expiresAt";
        const now = Math.floor(Date.now() / 1000);
        const cached = pm.collectionVariables.get(key);
        const expiresAt = Number(pm.collectionVariables.get(expKey) || 0);
        if (cached && expiresAt - 30 > now) {
            pm.variables.set("accessToken", cached);
        } else {
            pm.sendRequest({
                url: tokenUrl,
                method: "POST",
                header: {
                    "Content-Type": "application/x-www-form-urlencoded",
                    "Authorization": "Basic " + btoa(clientId + ":" + clientSecret)
                },
                body: {
                    mode: "urlencoded",
                    urlencoded: [
                        { key: "grant_type", value: "client_credentials" },
                        { key: "scope", value: scope }
                    ]
                }
            }, function (err, res) {
                if (err) { throw new Error("获取 access token 失败: " + err); }
                const json = res.json();
                if (!json.access_token) { throw new Error("token 响应缺少 access_token: " + JSON.stringify(json)); }
                pm.collectionVariables.set(key, json.access_token);
                pm.collectionVariables.set(expKey, String(now + (json.expires_in || 300)));
                pm.variables.set("accessToken", json.access_token);
            });
        }
        """;

    private const string AfterQuote = """
        pm.test("Status is 200", () => pm.response.to.have.status(200));
        pm.test("Quote reference is present", () => {
            pm.expect(pm.response.json()).to.have.property("quoteReference");
        });
        console.log(pm.response.json().quoteReference);
        """;

    public static RequestDefinition Quote() => new()
    {
        Name = "Create quote", Method = "POST", Url = "{{baseUrl}}/instantquote/v1/quotes",
        QueryParams =
        [
            Item("carrier", "CMDU", "Carrier SCAC code"),
            Item("currency", "USD", "Quote settlement currency"),
            Item("includeSurcharges", "true", "Include charge breakdown"),
            Item("dryRun", "false", "Preview without creating a quote", false)
        ],
        Headers =
        [
            Item("accept", "application/json"), Item("content-type", "application/json"),
            Item("x-correlation-id", "{{correlationId}}"), Item("x-debug", "true", enabled: false)
        ],
        Auth = new AuthConfig { Type = AuthType.Bearer, Parameters = [Item("token", "{{accessToken}}") ] },
        Body = new RequestBodyConfig { Mode = BodyMode.Raw, Raw = QuoteBody },
        Scripts = new ScriptBlock { PreRequest = BeforeQuote, PostResponse = AfterQuote }
    };

    public static KeyValueItem Item(string key, string value, string description = "", bool enabled = true) =>
        new() { Key = key, Value = value, Description = description, Enabled = enabled };

    public static RequestDefinition New(RequestProtocol protocol, string? name = null) => new()
    {
        Protocol = protocol,
        Method = protocol is RequestProtocol.GraphQL or RequestProtocol.Soap ? "POST" : "GET",
        Name = name ?? protocol switch
        {
            RequestProtocol.Grpc => "Watch updates",
            RequestProtocol.WebSocket => "Tracking Feed",
            RequestProtocol.SocketIO => "Realtime Socket.IO",
            RequestProtocol.Sse => "Event Stream",
            RequestProtocol.Mqtt => "Shipment Telemetry",
            RequestProtocol.GraphQL => "GraphQL Query",
            RequestProtocol.Soap => "SOAP Request",
            RequestProtocol.Kafka => "Kafka Broker",
            RequestProtocol.Mcp => "MCP Server",
            _ => "Untitled Request"
        },
        Url = protocol switch
        {
            RequestProtocol.Grpc => "grpcs://shipment-gateway.example.test:443",
            RequestProtocol.WebSocket => "wss://stream.example.test/tracking",
            RequestProtocol.SocketIO => "https://realtime.example.test",
            RequestProtocol.Sse => "https://stream.example.test/events",
            RequestProtocol.Mqtt => "mqtts://broker.example.test:8883",
            RequestProtocol.GraphQL => "https://api.example.test/graphql",
            RequestProtocol.Soap => "https://api.example.test/soap",
            RequestProtocol.Kafka => "localhost:9092",
            RequestProtocol.Mcp => "http://127.0.0.1:3000/mcp",
            _ => string.Empty
        },
        Body = protocol == RequestProtocol.GraphQL
            ? new RequestBodyConfig { Mode = BodyMode.GraphQL, GraphQLQuery = "query {\n  __typename\n}", GraphQLVariables = "{}" }
            : protocol == RequestProtocol.Soap
                ? new RequestBodyConfig { Mode = BodyMode.Raw, RawLanguage = RawBodyLanguage.Xml, Raw = PostDesk.Protocols.Soap.SoapWsdlClient.BuildEnvelope("http://tempuri.org/", "Ping") }
                : new RequestBodyConfig()
    };

    public static HttpResponseSnapshot Response(string json, bool failedExample = false) => new()
    {
        StatusCode = 200, ReasonPhrase = "OK", HttpVersion = "2", BodyText = json,
        ContentType = "application/json", BodyBytes = 4301, Timing = new ResponseTiming { TotalMs = 184 },
        Headers =
        [
            Item("content-type", "application/json; charset=utf-8"), Item("content-length", "4301"),
            Item("date", "Mon, 14 Sep 2026 14:28:31 GMT"), Item("server", "gateway"),
            Item("cache-control", "no-cache"), Item("x-correlation-id", "pd-sandbox-8142"),
            Item("vary", "Accept-Encoding"), Item("content-encoding", "gzip")
        ],
        Cookies = [Item("sandbox_session", "pd-demo", "Secure · HttpOnly")],
        TestResults =
        [
            new() { Name = "Status is 200", Passed = true },
            new() { Name = "Quote reference is present", Passed = !failedExample,
                ErrorMessage = failedExample ? "Expected a quoteReference in the response." : null }
        ]
    };
}
