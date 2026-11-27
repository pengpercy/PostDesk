using PostDesk.Core.Auth;
using PostDesk.Core.Models;
using PostDesk.Core.Variables;
using PostDesk.Protocols.Http;
using PostDesk.Scripting;

namespace PostDesk.Protocols;

/// <summary>
/// 端到端请求执行流水线：
/// Collection/Folder/Request Pre-request 脚本 -> pm.sendRequest 异步子请求 -> 最终变量与 Auth 解析 -> 主 HTTP 请求 -> After-response/Test 脚本 -> 变量回写。
/// </summary>
public sealed class RequestExecutionPipeline
{
    private readonly HttpRequestExecutor _httpExecutor = new();
    private readonly PostmanScriptRunner _scriptRunner = new();

    public async Task<HttpResponseSnapshot> ExecuteHttpAsync(
        RequestDefinition request,
        ApiCollection? collection,
        IReadOnlyList<CollectionFolder>? folderChain,
        VariableEnvironment? activeEnvironment,
        List<KeyValueItem>? globals,
        CancellationToken cancellationToken = default)
    {
        var scope = VariableScope.FromSources(
            globals: globals,
            collection: collection?.Variables,
            environment: activeEnvironment?.Values);

        // 1. 收集三层 Pre-request 脚本（Collection -> Folders -> Request）
        var preScripts = new List<string>();
        if (!string.IsNullOrWhiteSpace(collection?.Scripts.PreRequest))
            preScripts.Add(collection.Scripts.PreRequest);
        if (folderChain is not null)
        {
            foreach (var f in folderChain)
                if (!string.IsNullOrWhiteSpace(f.Scripts.PreRequest))
                    preScripts.Add(f.Scripts.PreRequest);
        }
        if (!string.IsNullOrWhiteSpace(request.Scripts.PreRequest))
            preScripts.Add(request.Scripts.PreRequest);

        var preResult = await _scriptRunner.RunScriptsAsync(
            preScripts,
            request,
            scope,
            response: null,
            sendSubRequest: (subReq, ct) => _httpExecutor.SendRawAsync(subReq, ct),
            cancellationToken);

        // 2. 解析 Auth 继承链（Request -> Folders(倒序) -> Collection）
        var authChain = new List<AuthConfig?> { request.Auth };
        if (folderChain is not null)
        {
            for (var i = folderChain.Count - 1; i >= 0; i--)
                authChain.Add(folderChain[i].Auth);
        }
        authChain.Add(collection?.Auth);
        var effectiveAuth = AuthApplier.ResolveEffectiveAuth(authChain.ToArray());

        // 3. 发送主请求
        var response = await _httpExecutor.ExecuteAsync(request, scope, effectiveAuth, cancellationToken);
        response.ConsoleLogs.InsertRange(0, preResult.ConsoleLogs);
        response.TestResults.AddRange(preResult.TestResults);

        // 4. 收集并执行三层 After-response (Test) 脚本
        if (string.IsNullOrEmpty(response.ErrorMessage))
        {
            var postScripts = new List<string>();
            if (!string.IsNullOrWhiteSpace(collection?.Scripts.PostResponse))
                postScripts.Add(collection.Scripts.PostResponse);
            if (folderChain is not null)
            {
                foreach (var f in folderChain)
                    if (!string.IsNullOrWhiteSpace(f.Scripts.PostResponse))
                        postScripts.Add(f.Scripts.PostResponse);
            }
            if (!string.IsNullOrWhiteSpace(request.Scripts.PostResponse))
                postScripts.Add(request.Scripts.PostResponse);

            var postResult = await _scriptRunner.RunScriptsAsync(
                postScripts,
                request,
                scope,
                response,
                sendSubRequest: (subReq, ct) => _httpExecutor.SendRawAsync(subReq, ct),
                cancellationToken);

            response.ConsoleLogs.AddRange(postResult.ConsoleLogs);
            response.TestResults.AddRange(postResult.TestResults);
        }

        // 5. 将脚本写入的变更回写到对应作用域列表
        SyncBackVariables(collection?.Variables, scope.Collection);
        SyncBackVariables(activeEnvironment?.Values, scope.Environment);
        SyncBackVariables(globals, scope.Globals);

        return response;
    }

    private static void SyncBackVariables(List<KeyValueItem>? target, Dictionary<string, string> updated)
    {
        if (target is null) return;
        foreach (var kv in updated)
        {
            var existing = target.FirstOrDefault(x => string.Equals(x.Key, kv.Key, StringComparison.Ordinal));
            if (existing is not null)
            {
                existing.Value = kv.Value;
                existing.Enabled = true;
            }
            else
            {
                target.Add(new KeyValueItem { Key = kv.Key, Value = kv.Value, Enabled = true });
            }
        }
    }
}
