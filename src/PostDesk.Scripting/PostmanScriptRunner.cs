using System.Text;
using Jint;
using Jint.Native;
using Jint.Native.Array;
using Jint.Native.Function;
using Jint.Native.Json;
using Jint.Native.Object;
using Jint.Runtime.Interop;
using PostDesk.Core.Models;
using PostDesk.Core.Variables;

namespace PostDesk.Scripting;

public delegate Task<HttpResponseSnapshot> SendSubRequestDelegate(RequestDefinition subRequest, CancellationToken ct);

public sealed class ScriptExecutionResult
{
    public List<ScriptTestResult> TestResults { get; } = [];
    public List<ConsoleLogEntry> ConsoleLogs { get; } = [];
    public List<string> Errors { get; } = [];
    public bool Success => Errors.Count == 0;
}

/// <summary>
/// 零反射（完全兼容 NativeAOT + TrimMode=full）Postman 兼容 JS 脚本沙箱引擎（基于 Jint 4.x）。
/// 支持：
/// - pm.variables / pm.collectionVariables / pm.environment / pm.globals (get/set/unset/has/clear/toObject/replaceIn)
/// - pm.request (method/url/headers/body.urlencoded/body.raw/body.formdata)
/// - pm.response (code/status/headers/responseTime/responseSize/text()/json()/to.have.status())
/// - pm.test(name, fn) & pm.expect(...) (Chai BDD 断言子集)
/// - pm.sendRequest(req, (err, res) => ...) 异步子请求队列
/// - btoa / atob / console.log|info|warn|error
/// </summary>
public sealed class PostmanScriptRunner
{
    private const string ChaiShimJs = """
        (function(global) {
            function formatVal(v) {
                try { return JSON.stringify(v); } catch (_) { return String(v); }
            }
            function deepEqual(a, b) {
                if (a === b) return true;
                if (!a || !b || typeof a !== 'object' || typeof b !== 'object') return false;
                const ka = Object.keys(a), kb = Object.keys(b);
                if (ka.length !== kb.length) return false;
                for (const k of ka) {
                    if (!Object.prototype.hasOwnProperty.call(b, k) || !deepEqual(a[k], b[k])) return false;
                }
                return true;
            }
            global.__postdesk_expect = function(actual) {
                let negated = false;
                let deep = false;
                function assert(cond, msg) {
                    const ok = negated ? !cond : !!cond;
                    if (!ok) throw new Error(msg);
                }
                const api = {
                    get to() { return api; },
                    get be() { return api; },
                    get been() { return api; },
                    get is() { return api; },
                    get that() { return api; },
                    get which() { return api; },
                    get and() { return api; },
                    get has() { return api; },
                    get have() { return api; },
                    get with() { return api; },
                    get at() { return api; },
                    get of() { return api; },
                    get same() { return api; },
                    get not() { negated = !negated; return api; },
                    get deep() { deep = true; return api; },
                    get true() { assert(actual === true, `expected ${formatVal(actual)} to be true`); return api; },
                    get false() { assert(actual === false, `expected ${formatVal(actual)} to be false`); return api; },
                    get null() { assert(actual === null, `expected ${formatVal(actual)} to be null`); return api; },
                    get undefined() { assert(actual === undefined, `expected ${formatVal(actual)} to be undefined`); return api; },
                    get ok() { assert(Boolean(actual), `expected ${formatVal(actual)} to be truthy`); return api; },
                    get empty() {
                        const len = actual == null ? 0 : (actual.length !== undefined ? actual.length : Object.keys(actual).length);
                        assert(len === 0, `expected ${formatVal(actual)} to be empty`);
                        return api;
                    },
                    a(type) {
                        const t = String(type).toLowerCase();
                        const actualType = Array.isArray(actual) ? 'array' : (actual === null ? 'null' : typeof actual);
                        assert(actualType === t, `expected ${formatVal(actual)} to be a ${t}, got ${actualType}`);
                        return api;
                    },
                    an(type) { return api.a(type); },
                    equal(expected) {
                        const eq = deep ? deepEqual(actual, expected) : actual === expected;
                        assert(eq, `expected ${formatVal(actual)} to equal ${formatVal(expected)}`);
                        return api;
                    },
                    eql(expected) {
                        assert(deepEqual(actual, expected), `expected ${formatVal(actual)} to deeply equal ${formatVal(expected)}`);
                        return api;
                    },
                    include(sub) {
                        const ok = typeof actual === 'string' || Array.isArray(actual)
                            ? actual.includes(sub)
                            : (actual && typeof actual === 'object' && Object.keys(sub).every(k => deepEqual(actual[k], sub[k])));
                        assert(ok, `expected ${formatVal(actual)} to include ${formatVal(sub)}`);
                        return api;
                    },
                    contains(sub) { return api.include(sub); },
                    property(name, val) {
                        const hasProp = actual != null && Object.prototype.hasOwnProperty.call(actual, name);
                        if (arguments.length > 1) {
                            assert(hasProp && (deep ? deepEqual(actual[name], val) : actual[name] === val),
                                `expected property '${name}' to equal ${formatVal(val)}`);
                        } else {
                            assert(hasProp, `expected object to have property '${name}'`);
                        }
                        return api;
                    },
                    lengthOf(n) {
                        const len = actual != null ? actual.length : -1;
                        assert(len === n, `expected length ${len} to equal ${n}`);
                        return api;
                    },
                    above(n) { assert(actual > n, `expected ${actual} to be above ${n}`); return api; },
                    below(n) { assert(actual < n, `expected ${actual} to be below ${n}`); return api; },
                    oneOf(list) { assert(Array.isArray(list) && list.includes(actual), `expected ${formatVal(actual)} to be one of ${formatVal(list)}`); return api; },
                    match(re) { assert(re.test(String(actual)), `expected ${formatVal(actual)} to match ${re}`); return api; }
                };
                return api;
            };
        })(globalThis);
        """;

    public async Task<ScriptExecutionResult> RunScriptsAsync(
        IEnumerable<string> scripts,
        RequestDefinition request,
        VariableScope scope,
        HttpResponseSnapshot? response,
        SendSubRequestDelegate? sendSubRequest,
        CancellationToken cancellationToken = default)
    {
        var result = new ScriptExecutionResult();
        var scriptList = scripts.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        if (scriptList.Count == 0)
            return result;

        var pendingSubRequests = new Queue<(RequestDefinition SubReq, Function Callback)>();

        var engine = new Engine(options =>
        {
            options.TimeoutInterval(TimeSpan.FromSeconds(30));
            options.LimitRecursion(128);
            options.MaxStatements(500_000);
            options.CancellationToken(cancellationToken);
        });

        // 1. 注入全局工具：btoa, atob, console
        engine.SetValue("btoa", new ClrFunction(engine, "btoa", (_, args) =>
        {
            var str = args.Length > 0 ? args[0].ToString() : string.Empty;
            return Convert.ToBase64String(Encoding.Latin1.GetBytes(str));
        }));

        engine.SetValue("atob", new ClrFunction(engine, "atob", (_, args) =>
        {
            var b64 = args.Length > 0 ? args[0].ToString() : string.Empty;
            return Encoding.Latin1.GetString(Convert.FromBase64String(b64));
        }));

        var consoleObj = new JsObject(engine);
        consoleObj.Set("log", CreateConsoleFn(engine, "log", result.ConsoleLogs));
        consoleObj.Set("info", CreateConsoleFn(engine, "info", result.ConsoleLogs));
        consoleObj.Set("warn", CreateConsoleFn(engine, "warn", result.ConsoleLogs));
        consoleObj.Set("error", CreateConsoleFn(engine, "error", result.ConsoleLogs));
        engine.SetValue("console", consoleObj);

        // 2. 加载 Chai 断言垫片
        engine.Execute(ChaiShimJs);

        // 3. 构建零反射 pm 对象
        var pm = new JsObject(engine);
        pm.Set("globals", CreateVarBag(engine, scope.Globals, scope));
        pm.Set("collectionVariables", CreateVarBag(engine, scope.Collection, scope));
        pm.Set("environment", CreateVarBag(engine, scope.Environment, scope));
        pm.Set("variables", CreateMergedVarBag(engine, scope));
        pm.Set("request", CreateRequestJsObject(engine, request));

        if (response is not null)
            pm.Set("response", CreateResponseJsObject(engine, response));

        pm.Set("expect", engine.GetValue("__postdesk_expect"));
        pm.Set("test", new ClrFunction(engine, "test", (_, args) =>
        {
            var testName = args.Length > 0 ? args[0].ToString() : "Unnamed test";
            if (args.Length > 1 && args[1] is Function fn)
            {
                try
                {
                    engine.Invoke(fn);
                    result.TestResults.Add(new ScriptTestResult { Name = testName, Passed = true });
                }
                catch (Exception ex)
                {
                    result.TestResults.Add(new ScriptTestResult { Name = testName, Passed = false, ErrorMessage = ex.Message });
                }
            }
            return JsValue.Undefined;
        }));

        pm.Set("sendRequest", new ClrFunction(engine, "sendRequest", (_, args) =>
        {
            if (args.Length < 1) return JsValue.Undefined;
            var subReq = ParseJsSubRequest(args[0]);
            var cb = args.Length > 1 ? args[1] as Function : null;
            if (cb is not null)
                pendingSubRequests.Enqueue((subReq, cb));
            return JsValue.Undefined;
        }));

        engine.SetValue("pm", pm);

        // 4. 按层级顺序执行脚本并排空异步 pm.sendRequest 队列
        foreach (var script in scriptList)
        {
            try
            {
                engine.Execute(script);
                await DrainPendingSubRequestsAsync(engine, pendingSubRequests, sendSubRequest, result, cancellationToken);
            }
            catch (Exception ex)
            {
                result.Errors.Add(ex.Message);
                result.ConsoleLogs.Add(new ConsoleLogEntry
                {
                    Level = "error",
                    Message = $"Script error: {ex.Message}"
                });
            }
        }

        return result;
    }

    private static async Task DrainPendingSubRequestsAsync(
        Engine engine,
        Queue<(RequestDefinition SubReq, Function Callback)> queue,
        SendSubRequestDelegate? sender,
        ScriptExecutionResult result,
        CancellationToken ct)
    {
        var guard = 0;
        while (queue.Count > 0 && guard++ < 20)
        {
            var (subReq, callback) = queue.Dequeue();
            if (sender is null)
            {
                engine.Invoke(callback, new JsValue[] { "pm.sendRequest is unavailable in this context.", JsValue.Undefined });
                continue;
            }

            try
            {
                var subRes = await sender(subReq, ct);
                result.ConsoleLogs.AddRange(subRes.ConsoleLogs);
                if (!string.IsNullOrEmpty(subRes.ErrorMessage))
                {
                    engine.Invoke(callback, new JsValue[] { subRes.ErrorMessage, JsValue.Undefined });
                }
                else
                {
                    var jsRes = CreateResponseJsObject(engine, subRes);
                    engine.Invoke(callback, new JsValue[] { JsValue.Null, jsRes });
                }
            }
            catch (Exception ex)
            {
                engine.Invoke(callback, new JsValue[] { ex.Message, JsValue.Undefined });
            }
        }
    }

    private static ClrFunction CreateConsoleFn(Engine engine, string level, List<ConsoleLogEntry> logs) =>
        new(engine, level, (_, args) =>
        {
            var text = string.Join(' ', args.Select(FormatJsValue));
            logs.Add(new ConsoleLogEntry { Level = level, Message = text });
            return JsValue.Undefined;
        });

    private static string FormatJsValue(JsValue v)
    {
        if (v.IsNull()) return "null";
        if (v.IsUndefined()) return "undefined";
        if (v.IsString()) return v.AsString();
        return v.ToString();
    }

    private static JsObject CreateVarBag(Engine engine, Dictionary<string, string> dict, VariableScope scope)
    {
        var obj = new JsObject(engine);
        obj.Set("get", new ClrFunction(engine, "get", (_, args) =>
        {
            if (args.Length == 0) return JsValue.Undefined;
            return dict.TryGetValue(args[0].ToString(), out var v) ? (JsValue)v : JsValue.Undefined;
        }));
        obj.Set("set", new ClrFunction(engine, "set", (_, args) =>
        {
            if (args.Length >= 2)
                dict[args[0].ToString()] = args[1].IsNull() || args[1].IsUndefined() ? string.Empty : args[1].ToString();
            return JsValue.Undefined;
        }));
        obj.Set("unset", new ClrFunction(engine, "unset", (_, args) =>
        {
            if (args.Length > 0) dict.Remove(args[0].ToString());
            return JsValue.Undefined;
        }));
        obj.Set("has", new ClrFunction(engine, "has", (_, args) =>
            args.Length > 0 && dict.ContainsKey(args[0].ToString())));
        obj.Set("clear", new ClrFunction(engine, "clear", (_, _) =>
        {
            dict.Clear();
            return JsValue.Undefined;
        }));
        obj.Set("replaceIn", new ClrFunction(engine, "replaceIn", (_, args) =>
            args.Length > 0 ? scope.Resolve(args[0].ToString()) : string.Empty));
        obj.Set("toObject", new ClrFunction(engine, "toObject", (_, _) =>
        {
            var res = new JsObject(engine);
            foreach (var kv in dict) res.Set(kv.Key, kv.Value);
            return res;
        }));
        return obj;
    }

    private static JsObject CreateMergedVarBag(Engine engine, VariableScope scope)
    {
        var obj = new JsObject(engine);
        obj.Set("get", new ClrFunction(engine, "get", (_, args) =>
        {
            if (args.Length == 0) return JsValue.Undefined;
            return scope.TryGet(args[0].ToString(), out var v) ? (JsValue)v : JsValue.Undefined;
        }));
        obj.Set("set", new ClrFunction(engine, "set", (_, args) =>
        {
            if (args.Length >= 2)
                scope.Local[args[0].ToString()] = args[1].IsNull() || args[1].IsUndefined() ? string.Empty : args[1].ToString();
            return JsValue.Undefined;
        }));
        obj.Set("unset", new ClrFunction(engine, "unset", (_, args) =>
        {
            if (args.Length > 0) scope.Local.Remove(args[0].ToString());
            return JsValue.Undefined;
        }));
        obj.Set("has", new ClrFunction(engine, "has", (_, args) =>
            args.Length > 0 && scope.Has(args[0].ToString())));
        obj.Set("replaceIn", new ClrFunction(engine, "replaceIn", (_, args) =>
            args.Length > 0 ? scope.Resolve(args[0].ToString()) : string.Empty));
        return obj;
    }

    private static JsObject CreateRequestJsObject(Engine engine, RequestDefinition request)
    {
        var reqObj = new JsObject(engine);
        reqObj.Set("method", request.Method);
        reqObj.Set("url", request.Url);

        var headersObj = new JsObject(engine);
        headersObj.Set("get", new ClrFunction(engine, "get", (_, args) =>
        {
            if (args.Length == 0) return JsValue.Undefined;
            var key = args[0].ToString();
            var found = request.Headers.FirstOrDefault(h => h.Enabled && h.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            return found is null ? JsValue.Undefined : (JsValue)found.Value;
        }));
        headersObj.Set("upsert", new ClrFunction(engine, "upsert", (_, args) =>
        {
            if (args.Length > 0 && args[0] is ObjectInstance o)
            {
                var k = o.Get("key").ToString();
                var v = o.Get("value").ToString();
                var existing = request.Headers.FirstOrDefault(h => h.Key.Equals(k, StringComparison.OrdinalIgnoreCase));
                if (existing is not null) { existing.Value = v; existing.Enabled = true; }
                else request.Headers.Add(new KeyValueItem { Key = k, Value = v, Enabled = true });
            }
            return JsValue.Undefined;
        }));
        reqObj.Set("headers", headersObj);

        var bodyObj = new JsObject(engine);
        bodyObj.Set("mode", request.Body.Mode.ToString().ToLowerInvariant());
        bodyObj.Set("raw", request.Body.Raw);

        var urlEncArr = new JsArray(engine);
        foreach (var kv in request.Body.UrlEncoded.Where(x => x.Enabled))
        {
            var item = new JsObject(engine);
            item.Set("key", kv.Key);
            item.Set("value", kv.Value);
            urlEncArr.Push(item);
        }
        bodyObj.Set("urlencoded", urlEncArr);

        var formArr = new JsArray(engine);
        foreach (var kv in request.Body.FormData.Where(x => x.Enabled))
        {
            var item = new JsObject(engine);
            item.Set("key", kv.Key);
            item.Set("value", kv.Value);
            item.Set("type", kv.Type);
            formArr.Push(item);
        }
        bodyObj.Set("formdata", formArr);

        reqObj.Set("body", bodyObj);
        return reqObj;
    }

    private static JsObject CreateResponseJsObject(Engine engine, HttpResponseSnapshot response)
    {
        var resObj = new JsObject(engine);
        resObj.Set("code", response.StatusCode);
        resObj.Set("status", response.ReasonPhrase);
        resObj.Set("responseTime", response.Timing.TotalMs);
        resObj.Set("responseSize", response.BodyBytes);

        resObj.Set("text", new ClrFunction(engine, "text", (_, _) => response.BodyText));
        resObj.Set("json", new ClrFunction(engine, "json", (_, _) =>
        {
            var parser = new JsonParser(engine);
            return parser.Parse(string.IsNullOrWhiteSpace(response.BodyText) ? "{}" : response.BodyText);
        }));

        var headersObj = new JsObject(engine);
        headersObj.Set("get", new ClrFunction(engine, "get", (_, args) =>
        {
            if (args.Length == 0) return JsValue.Undefined;
            var key = args[0].ToString();
            var found = response.Headers.FirstOrDefault(h => h.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            return found is null ? JsValue.Undefined : (JsValue)found.Value;
        }));
        resObj.Set("headers", headersObj);

        // pm.response.to.have.status(200)
        var haveObj = new JsObject(engine);
        haveObj.Set("status", new ClrFunction(engine, "status", (_, args) =>
        {
            if (args.Length > 0 && args[0].IsNumber() && (int)args[0].AsNumber() != response.StatusCode)
                throw new InvalidOperationException($"Expected status {args[0]} but received {response.StatusCode}");
            return JsValue.Undefined;
        }));
        var toObj = new JsObject(engine);
        toObj.Set("have", haveObj);
        resObj.Set("to", toObj);

        return resObj;
    }

    private static RequestDefinition ParseJsSubRequest(JsValue arg)
    {
        if (arg.IsString())
            return new RequestDefinition { Method = "GET", Url = arg.AsString() };

        var req = new RequestDefinition { Method = "GET" };
        if (arg is not ObjectInstance obj) return req;

        var urlVal = obj.Get("url");
        if (!urlVal.IsUndefined() && !urlVal.IsNull()) req.Url = urlVal.ToString();

        var methodVal = obj.Get("method");
        if (!methodVal.IsUndefined() && !methodVal.IsNull()) req.Method = methodVal.ToString().ToUpperInvariant();

        var headerVal = obj.Get("header");
        if (headerVal is ObjectInstance hObj)
        {
            if (hObj is JsArray hArr)
            {
                for (uint i = 0; i < hArr.Length; i++)
                {
                    if (hArr[i] is ObjectInstance item)
                        req.Headers.Add(new KeyValueItem { Key = item.Get("key").ToString(), Value = item.Get("value").ToString(), Enabled = true });
                }
            }
            else
            {
                foreach (var prop in hObj.GetOwnProperties())
                {
                    var key = prop.Key.AsString();
                    var val = prop.Value.Value;
                    if (!val.IsUndefined() && !val.IsNull())
                        req.Headers.Add(new KeyValueItem { Key = key, Value = val.ToString(), Enabled = true });
                }
            }
        }

        var bodyVal = obj.Get("body");
        if (bodyVal is ObjectInstance bObj)
        {
            var mode = bObj.Get("mode").IsUndefined() ? "raw" : bObj.Get("mode").ToString().ToLowerInvariant();
            if (mode == "urlencoded" && bObj.Get("urlencoded") is JsArray uArr)
            {
                req.Body.Mode = BodyMode.UrlEncoded;
                for (uint i = 0; i < uArr.Length; i++)
                {
                    if (uArr[i] is ObjectInstance kv)
                        req.Body.UrlEncoded.Add(new KeyValueItem { Key = kv.Get("key").ToString(), Value = kv.Get("value").ToString(), Enabled = true });
                }
            }
            else if (mode == "raw")
            {
                req.Body.Mode = BodyMode.Raw;
                var raw = bObj.Get("raw");
                req.Body.Raw = raw.IsUndefined() || raw.IsNull() ? string.Empty : raw.ToString();
            }
        }

        return req;
    }
}
