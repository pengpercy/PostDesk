using PostDesk.Core.Auth;
using PostDesk.Core.CodeGen;
using PostDesk.Core.Exporters;
using PostDesk.Core.Importers;
using PostDesk.Core.Models;
using PostDesk.Core.Storage;
using PostDesk.Core.Variables;
using PostDesk.Scripting;

namespace PostDesk.Tests;

public class TrackBCoreTests
{
    [Fact]
    public void VariableScope_RespectsPriorityAndDynamicVariables()
    {
        var scope = VariableScope.FromSources(
            globals: [new KeyValueItem { Key = "host", Value = "global.test" }, new KeyValueItem { Key = "onlyGlobal", Value = "g" }],
            collection: [new KeyValueItem { Key = "host", Value = "col.test" }],
            environment: [new KeyValueItem { Key = "host", Value = "env.test" }],
            local: new Dictionary<string, string> { ["host"] = "local.test" });

        Assert.Equal("local.test", scope.Get("host"));
        Assert.Equal("g", scope.Get("onlyGlobal"));

        var url = scope.ResolveUrl("https://{{host}}/services/:serviceCode?g={{onlyGlobal}}",
            [new KeyValueItem { Key = "serviceCode", Value = "FAL1" }]);
        Assert.Equal("https://local.test/services/FAL1?g=g", url);

        var guid = scope.Resolve("{{$guid}}");
        Assert.True(Guid.TryParse(guid, out _));
    }

    [Fact]
    public void BulkEditParser_RoundTripsDisabledLinesAndPreservesDescriptions()
    {
        var original = new List<KeyValueItem>
        {
            new() { Key = "KeyId", Value = "{{keyId}}", Description = "API Portal KeyId", Enabled = true },
            new() { Key = "shipcomp", Value = "0001", Description = "Shipping company", Enabled = false },
            new() { Key = "range", Value = "0-49", Description = "Pagination", Enabled = true }
        };

        var bulk = BulkEditParser.ToBulkText(original);
        Assert.Contains("KeyId:{{keyId}}", bulk);
        Assert.Contains("//shipcomp:0001", bulk);

        var parsed = BulkEditParser.ParseBulkText(bulk + "\n//lang:EN_US\nAccept:application/json", original);
        Assert.Equal(5, parsed.Count);
        Assert.Equal("API Portal KeyId", parsed[0].Description);
        Assert.False(parsed[1].Enabled);
        Assert.Equal("Shipping company", parsed[1].Description);
        Assert.False(parsed[3].Enabled);
        Assert.Equal("lang", parsed[3].Key);
        Assert.Equal("EN_US", parsed[3].Value);
        Assert.True(parsed[4].Enabled);

        var pathVars = BulkEditParser.ExtractPathVariableNames("{{baseUrl}}/vesseloperation/v1/services/:serviceCode/legs/:legId?a=1");
        Assert.Equal(["serviceCode", "legId"], pathVars);
    }

    [Fact]
    public void CurlImporter_ParsesComplexMultilineCurlCommand()
    {
        const string curl = """
            curl -L -X POST 'https://apis.example.com/v1/quotes/:quoteId?dryRun=true' \
              -H 'Content-Type: application/json' \
              -H 'KeyId: abc-123' \
              -u 'myUser:myPass' \
              --data-raw '{"containers":2}'
            """;

        Assert.True(CurlImporter.LooksLikeCurl(curl));
        var req = CurlImporter.Parse(curl);

        Assert.Equal("POST", req.Method);
        Assert.Equal(AuthType.Basic, req.Auth.Type);
        Assert.Equal(BodyMode.Raw, req.Body.Mode);
        Assert.Equal(RawBodyLanguage.Json, req.Body.RawLanguage);
        Assert.Equal("{\"containers\":2}", req.Body.Raw);
        Assert.Contains(req.Headers, h => h.Key == "KeyId" && h.Value == "abc-123");
        Assert.Contains(req.QueryParams, q => q.Key == "dryRun" && q.Value == "true");
        Assert.Contains(req.PathVariables, p => p.Key == "quoteId");
    }

    [Fact]
    public void CodeGeneratorRegistry_GeneratesAllSupportedTargets()
    {
        var req = new RequestDefinition
        {
            Method = "POST",
            Url = "{{baseUrl}}/v1/orders",
            Headers = [new KeyValueItem { Key = "Content-Type", Value = "application/json" }],
            Auth = new AuthConfig
            {
                Type = AuthType.Bearer,
                Parameters = [new KeyValueItem { Key = "token", Value = "tok_123" }]
            },
            Body = new RequestBodyConfig { Mode = BodyMode.Raw, Raw = "{\"id\":1}" }
        };

        var scope = VariableScope.FromSources(environment: [new KeyValueItem { Key = "baseUrl", Value = "https://api.postdesk.dev" }]);
        var resolved = ResolvedHttpRequest.Build(req, scope, req.Auth);

        Assert.True(CodeGeneratorRegistry.Targets.Count >= 30);
        foreach (var target in CodeGeneratorRegistry.Targets)
        {
            var code = CodeGeneratorRegistry.Generate(target.Id, resolved);
            Assert.False(string.IsNullOrWhiteSpace(code), $"Target {target.Id} produced empty code");
            Assert.Contains("api.postdesk.dev", code);
            Assert.Contains("Bearer tok_123", code);
        }
    }

    [Theory]
    [InlineData("\\", "\"\\$HOME \\`name\\` \\\"value\\\"\nnext line\"")]
    [InlineData("`", "\"`$HOME ``name`` `\"value`\"\nnext line\"")]
    public void CurlGenerator_DoubleQuotesShellMetacharactersWithoutChangingNewlines(string continuation, string quotedBody)
    {
        var request = new RequestDefinition
        {
            Method = "POST",
            Url = "https://api.example.com",
            Body = new RequestBodyConfig { Mode = BodyMode.Raw, Raw = "$HOME `name` \"value\"\nnext line" }
        };
        var resolved = ResolvedHttpRequest.Build(request, VariableScope.FromSources(), request.Auth);

        var code = CodeGeneratorRegistry.Generate("shell-curl", resolved,
            new CodeGenOptions(LineContinuation: continuation, QuoteType: "double"));

        Assert.Contains($"--data-raw {quotedBody}", code);
    }

    [Fact]
    public async Task PostmanScriptRunner_ExecutesRealCmaCgmCollectionImportAndOAuthPreRequestAndTestScripts()
    {
        const string cmaPath = "/Users/percy/Downloads/CMACGM_APIs.postman_collection.json";
        if (!File.Exists(cmaPath))
            return; // Skip if local sample file is not present in CI

        var json = await File.ReadAllTextAsync(cmaPath);
        var imported = PostmanImporter.ImportJson(json);

        Assert.Single(imported.Collections);
        var collection = imported.Collections[0];
        Assert.Equal("CMA CGM APIs", collection.Name);
        Assert.NotEmpty(collection.Variables);
        Assert.NotEmpty(collection.Folders);

        // 1. 测试导出再导入无损往返
        var exportedJson = PostmanExporter.ExportCollectionV21(collection);
        var reimported = PostmanImporter.ImportJson(exportedJson);
        Assert.Equal(collection.Name, reimported.Collections[0].Name);
        Assert.Equal(collection.Variables.Count, reimported.Collections[0].Variables.Count);

        // 2. 找出含 OAuth prerequest 脚本的真实请求，验证 pm.sendRequest + btoa + pm.collectionVariables 缓存
        RequestDefinition? oauthReq = FindFirstRequest(collection.Folders, r => !string.IsNullOrWhiteSpace(r.Scripts.PreRequest));
        Assert.NotNull(oauthReq);

        var scope = VariableScope.FromSources(collection: collection.Variables);
        scope.Collection["clientId"] = "demo_client";
        scope.Collection["clientSecret"] = "demo_secret";

        RequestDefinition? capturedSubReq = null;
        var runner = new PostmanScriptRunner();
        var preResult = await runner.RunScriptsAsync(
            [oauthReq!.Scripts.PreRequest],
            oauthReq,
            scope,
            response: null,
            sendSubRequest: (subReq, _) =>
            {
                capturedSubReq = subReq;
                return Task.FromResult(new HttpResponseSnapshot
                {
                    StatusCode = 200,
                    ReasonPhrase = "OK",
                    BodyText = "{\"access_token\":\"mock_jwt_token_999\",\"expires_in\":3600}"
                });
            });

        Assert.True(preResult.Success, string.Join("; ", preResult.Errors));
        Assert.NotNull(capturedSubReq);
        Assert.Equal("POST", capturedSubReq!.Method);
        Assert.Contains(capturedSubReq.Headers, h => h.Key == "Authorization" && h.Value.StartsWith("Basic ", StringComparison.Ordinal));
        Assert.Equal("mock_jwt_token_999", scope.Get("accessToken"));

        // 3. 找出含 test 脚本的真实 Token 请求，验证 pm.test + pm.expect + pm.request.body.urlencoded.find
        RequestDefinition? tokenReq = FindFirstRequest(collection.Folders, r => !string.IsNullOrWhiteSpace(r.Scripts.PostResponse));
        Assert.NotNull(tokenReq);

        var testScope = VariableScope.FromSources(collection: collection.Variables);
        var mockRes = new HttpResponseSnapshot
        {
            StatusCode = 200,
            ReasonPhrase = "OK",
            BodyText = "{\"access_token\":\"manual_tok_777\",\"expires_in\":600}"
        };

        var postResult = await runner.RunScriptsAsync(
            [tokenReq!.Scripts.PostResponse],
            tokenReq,
            testScope,
            mockRes,
            sendSubRequest: null);

        Assert.True(postResult.Success, string.Join("; ", postResult.Errors));
        Assert.NotEmpty(postResult.TestResults);
        Assert.All(postResult.TestResults, t => Assert.True(t.Passed, t.ErrorMessage));
        Assert.Equal("manual_tok_777", testScope.Get("accessToken"));
    }

    [Fact]
    public void PostDeskStore_PersistsAndReloadsCollectionsAndEnvironments()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"postdesk_test_{Guid.NewGuid():N}.db");
        try
        {
            var store = new PostDeskStore(dbPath);
            var col = new ApiCollection
            {
                Name = "Smoke API",
                Requests = [new RequestDefinition { Name = "Ping", Method = "GET", Url = "https://example.com/ping" }]
            };
            store.SaveCollection(col);

            var env = new VariableEnvironment
            {
                Name = "Prod",
                Values = [new KeyValueItem { Key = "baseUrl", Value = "https://example.com" }]
            };
            store.SaveEnvironment(env);

            var loadedCols = store.LoadCollections();
            Assert.Single(loadedCols);
            Assert.Equal("Smoke API", loadedCols[0].Name);
            Assert.Single(loadedCols[0].Requests);

            var loadedEnvs = store.LoadEnvironments();
            Assert.Single(loadedEnvs);
            Assert.Equal("Prod", loadedEnvs[0].Name);
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    private static RequestDefinition? FindFirstRequest(IEnumerable<CollectionFolder> folders, Func<RequestDefinition, bool> predicate)
    {
        foreach (var f in folders)
        {
            var direct = f.Requests.FirstOrDefault(predicate);
            if (direct is not null) return direct;
            var nested = FindFirstRequest(f.Folders, predicate);
            if (nested is not null) return nested;
        }
        return null;
    }
}
