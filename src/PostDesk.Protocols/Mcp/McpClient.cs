using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace PostDesk.Protocols.Mcp;

public sealed record McpToolInfo(string Name, string Description, string InputSchemaJson);

/// <summary>
/// Model Context Protocol (MCP) 客户端（对齐 Postman 12.x），支持 STDIO 与 Streamable HTTP JSON-RPC 2.0，零反射适配 NativeAOT。
/// </summary>
public sealed class McpClient : IDisposable
{
    private Process? _stdioProcess;
    private int _nextId = 1;

    public async Task<string> SendHttpRpcAsync(string endpointUrl, string method, string? paramsJson = null, CancellationToken ct = default)
    {
        var id = Interlocked.Increment(ref _nextId);
        var body = BuildRpcPayload(id, method, paramsJson);
        using var client = new HttpClient();
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var req = new HttpRequestMessage(HttpMethod.Post, endpointUrl) { Content = content };
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        using var res = await client.SendAsync(req, ct);
        return await res.Content.ReadAsStringAsync(ct);
    }

    public void StartStdio(string command, string arguments = "")
    {
        Dispose();
        var psi = new ProcessStartInfo(command, arguments)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        _stdioProcess = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start MCP server: {command}");
    }

    public async Task<string> SendStdioRpcAsync(string method, string? paramsJson = null, CancellationToken ct = default)
    {
        if (_stdioProcess is null || _stdioProcess.HasExited)
            throw new InvalidOperationException("MCP STDIO process is not running.");

        var id = Interlocked.Increment(ref _nextId);
        var payload = BuildRpcPayload(id, method, paramsJson);
        await _stdioProcess.StandardInput.WriteLineAsync(payload.AsMemory(), ct);
        await _stdioProcess.StandardInput.FlushAsync(ct);

        while (!ct.IsCancellationRequested)
        {
            var line = await _stdioProcess.StandardOutput.ReadLineAsync(ct);
            if (line is null) throw new EndOfStreamException("MCP STDIO server closed stdout.");
            if (string.IsNullOrWhiteSpace(line)) continue;
            return line;
        }
        throw new OperationCanceledException(ct);
    }

    public static List<McpToolInfo> ParseToolsListResponse(string rpcResponseJson)
    {
        var tools = new List<McpToolInfo>();
        using var doc = JsonDocument.Parse(rpcResponseJson);
        if (!doc.RootElement.TryGetProperty("result", out var res)
            || !res.TryGetProperty("tools", out var toolsEl)
            || toolsEl.ValueKind != JsonValueKind.Array)
            return tools;

        foreach (var t in toolsEl.EnumerateArray())
        {
            var name = t.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var desc = t.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
            var schema = t.TryGetProperty("inputSchema", out var s) ? s.GetRawText() : "{}";
            if (!string.IsNullOrEmpty(name))
                tools.Add(new McpToolInfo(name, desc, schema));
        }
        return tools;
    }

    private static string BuildRpcPayload(int id, string method, string? paramsJson)
    {
        var p = string.IsNullOrWhiteSpace(paramsJson) ? "{}" : paramsJson.Trim();
        return $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{JsonEncodedText.Encode(method)}\",\"params\":{p}}}";
    }

    public void Dispose()
    {
        if (_stdioProcess is not null)
        {
            try { if (!_stdioProcess.HasExited) _stdioProcess.Kill(entireProcessTree: true); } catch { }
            _stdioProcess.Dispose();
            _stdioProcess = null;
        }
    }
}
