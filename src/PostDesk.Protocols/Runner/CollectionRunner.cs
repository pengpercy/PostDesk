using System.Diagnostics;
using System.Text;
using System.Text.Json;
using PostDesk.Core.Models;

namespace PostDesk.Protocols.Runner;

public sealed class CollectionRunOptions
{
    public int Iterations { get; set; } = 1;
    public int DelayMs { get; set; }
    public bool StopOnError { get; set; }
    public List<Dictionary<string, string>> DataRows { get; set; } = [];
}

public sealed record RunnerStepResult(
    int Iteration,
    string Breadcrumb,
    string RequestName,
    string Method,
    string Url,
    int StatusCode,
    double DurationMs,
    int TestsPassed,
    int TestsFailed,
    string? ErrorMessage)
{
    public bool Succeeded => string.IsNullOrEmpty(ErrorMessage) && TestsFailed == 0;
}

public sealed class CollectionRunReport
{
    public string CollectionName { get; init; } = string.Empty;
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.Now;
    public double TotalDurationMs { get; set; }
    public List<RunnerStepResult> Steps { get; } = [];

    public int TotalRequests => Steps.Count;
    public int PassedRequests => Steps.Count(s => s.Succeeded);
    public int FailedRequests => Steps.Count(s => !s.Succeeded);
    public int TotalTestsPassed => Steps.Sum(s => s.TestsPassed);
    public int TotalTestsFailed => Steps.Sum(s => s.TestsFailed);

    public string ExportJson()
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("collection", CollectionName);
            w.WriteString("startedAt", StartedAt.ToString("O"));
            w.WriteNumber("totalDurationMs", Math.Round(TotalDurationMs, 2));
            w.WriteNumber("totalRequests", TotalRequests);
            w.WriteNumber("passedRequests", PassedRequests);
            w.WriteNumber("failedRequests", FailedRequests);
            w.WriteNumber("testsPassed", TotalTestsPassed);
            w.WriteNumber("testsFailed", TotalTestsFailed);
            w.WriteStartArray("steps");
            foreach (var s in Steps)
            {
                w.WriteStartObject();
                w.WriteNumber("iteration", s.Iteration);
                w.WriteString("breadcrumb", s.Breadcrumb);
                w.WriteString("request", s.RequestName);
                w.WriteString("method", s.Method);
                w.WriteString("url", s.Url);
                w.WriteNumber("statusCode", s.StatusCode);
                w.WriteNumber("durationMs", Math.Round(s.DurationMs, 2));
                w.WriteNumber("testsPassed", s.TestsPassed);
                w.WriteNumber("testsFailed", s.TestsFailed);
                if (!string.IsNullOrEmpty(s.ErrorMessage))
                    w.WriteString("error", s.ErrorMessage);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}

public delegate Task<HttpResponseSnapshot> RunnerStepExecutorDelegate(
    RequestDefinition request,
    ApiCollection collection,
    IReadOnlyList<CollectionFolder> folderChain,
    VariableEnvironment? environment,
    List<KeyValueItem>? globals,
    Dictionary<string, string>? dataRow,
    CancellationToken ct);

/// <summary>
/// Postman 兼容的 Collection Runner：支持按集合/文件夹顺序执行、多迭代、CSV/JSON 数据驱动与测试报告导出（零反射，AOT 兼容）。
/// </summary>
public sealed class CollectionRunner
{
    private readonly RequestExecutionPipeline _pipeline = new();

    public async Task<CollectionRunReport> RunAsync(
        ApiCollection collection,
        VariableEnvironment? environment = null,
        List<KeyValueItem>? globals = null,
        CollectionRunOptions? options = null,
        IProgress<RunnerStepResult>? progress = null,
        RunnerStepExecutorDelegate? customExecutor = null,
        CancellationToken cancellationToken = default)
    {
        var opt = options ?? new CollectionRunOptions();
        var sw = Stopwatch.StartNew();
        var report = new CollectionRunReport { CollectionName = collection.Name };

        var flatRequests = new List<(RequestDefinition Request, IReadOnlyList<CollectionFolder> Chain, string Path)>();
        CollectRequests(collection.Folders, collection.Requests, [], collection.Name, flatRequests);

        var iterations = opt.DataRows.Count > 0 ? opt.DataRows.Count : Math.Max(1, opt.Iterations);

        for (var iter = 1; iter <= iterations; iter++)
        {
            var dataRow = opt.DataRows.Count >= iter ? opt.DataRows[iter - 1] : null;
            foreach (var (req, chain, path) in flatRequests)
            {
                cancellationToken.ThrowIfCancellationRequested();

                HttpResponseSnapshot response;
                if (customExecutor is not null)
                {
                    response = await customExecutor(req, collection, chain, environment, globals, dataRow, cancellationToken);
                }
                else
                {
                    // 将数据驱动行临时注入当前环境拷贝以便流水线解析
                    var iterEnv = BuildIterationEnvironment(environment, dataRow);
                    response = await _pipeline.ExecuteHttpAsync(req, collection, chain, iterEnv, globals, cancellationToken);
                }

                var passed = response.TestResults.Count(t => t.Passed);
                var failed = response.TestResults.Count(t => !t.Passed);
                var step = new RunnerStepResult(
                    iter,
                    path,
                    req.Name,
                    req.Method,
                    req.Url,
                    response.StatusCode,
                    response.Timing.TotalMs,
                    passed,
                    failed,
                    response.ErrorMessage);

                report.Steps.Add(step);
                progress?.Report(step);

                if (opt.StopOnError && !step.Succeeded)
                {
                    report.TotalDurationMs = sw.Elapsed.TotalMilliseconds;
                    return report;
                }

                if (opt.DelayMs > 0)
                    await Task.Delay(opt.DelayMs, cancellationToken);
            }
        }

        report.TotalDurationMs = sw.Elapsed.TotalMilliseconds;
        return report;
    }

    public static List<Dictionary<string, string>> ParseCsvData(string csvText)
    {
        var rows = new List<Dictionary<string, string>>();
        if (string.IsNullOrWhiteSpace(csvText)) return rows;

        using var reader = new StringReader(csvText);
        var headerLine = reader.ReadLine();
        if (string.IsNullOrWhiteSpace(headerLine)) return rows;
        var headers = SplitCsvLine(headerLine);

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var cols = SplitCsvLine(line);
            var row = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < headers.Count; i++)
                row[headers[i]] = i < cols.Count ? cols[i] : string.Empty;
            rows.Add(row);
        }
        return rows;
    }

    public static List<Dictionary<string, string>> ParseJsonData(string jsonText)
    {
        var rows = new List<Dictionary<string, string>>();
        if (string.IsNullOrWhiteSpace(jsonText)) return rows;
        using var doc = JsonDocument.Parse(jsonText);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return rows;

        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            var row = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var prop in el.EnumerateObject())
                row[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? "" : prop.Value.ToString();
            rows.Add(row);
        }
        return rows;
    }

    private static List<string> SplitCsvLine(string line)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                else inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                result.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        result.Add(current.ToString().Trim());
        return result;
    }

    private static VariableEnvironment? BuildIterationEnvironment(VariableEnvironment? baseEnv, Dictionary<string, string>? dataRow)
    {
        if (dataRow is null || dataRow.Count == 0) return baseEnv;
        var merged = new VariableEnvironment { Id = baseEnv?.Id ?? "runner", Name = baseEnv?.Name ?? "Runner" };
        if (baseEnv is not null)
            merged.Values.AddRange(baseEnv.Values.Select(v => new KeyValueItem { Key = v.Key, Value = v.Value, Enabled = v.Enabled, Type = v.Type }));
        foreach (var kv in dataRow)
        {
            var existing = merged.Values.FirstOrDefault(v => v.Key == kv.Key);
            if (existing is not null) { existing.Value = kv.Value; existing.Enabled = true; }
            else merged.Values.Add(new KeyValueItem { Key = kv.Key, Value = kv.Value, Enabled = true });
        }
        return merged;
    }

    private static void CollectRequests(
        IEnumerable<CollectionFolder> folders,
        IEnumerable<RequestDefinition> requests,
        IReadOnlyList<CollectionFolder> chain,
        string path,
        List<(RequestDefinition, IReadOnlyList<CollectionFolder>, string)> target)
    {
        foreach (var req in requests)
            target.Add((req, chain, path));
        foreach (var folder in folders)
        {
            var nextChain = chain.Append(folder).ToList();
            CollectRequests(folder.Folders, folder.Requests, nextChain, $"{path} / {folder.Name}", target);
        }
    }
}
