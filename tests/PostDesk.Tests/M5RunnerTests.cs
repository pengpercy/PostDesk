using PostDesk.Core.Models;
using PostDesk.Protocols.Runner;

namespace PostDesk.Tests;

public class M5RunnerTests
{
    [Fact]
    public void CollectionRunner_ParsesCsvAndJsonDataDrivenFiles()
    {
        const string csv = "env,portCode,note\nuat,CNSHA,\"Shanghai, CN\"\nprod,NLRTM,Rotterdam";
        var csvRows = CollectionRunner.ParseCsvData(csv);
        Assert.Equal(2, csvRows.Count);
        Assert.Equal("Shanghai, CN", csvRows[0]["note"]);
        Assert.Equal("NLRTM", csvRows[1]["portCode"]);

        const string json = """[{"portCode":"CNSHA","limit":10},{"portCode":"NLRTM","limit":20}]""";
        var jsonRows = CollectionRunner.ParseJsonData(json);
        Assert.Equal(2, jsonRows.Count);
        Assert.Equal("20", jsonRows[1]["limit"]);
    }

    [Fact]
    public async Task CollectionRunner_ExecutesAllRequestsAcrossDataIterationsAndExportsReport()
    {
        var collection = new ApiCollection
        {
            Name = "Smoke Suite",
            Folders =
            [
                new CollectionFolder
                {
                    Name = "Pricing",
                    Requests =
                    [
                        new RequestDefinition { Name = "Quote", Method = "POST", Url = "https://api.test/quote" },
                        new RequestDefinition { Name = "Detail", Method = "GET", Url = "https://api.test/quote/1" }
                    ]
                }
            ]
        };

        var runner = new CollectionRunner();
        var seenPorts = new List<string>();
        var progressCount = 0;

        var report = await runner.RunAsync(
            collection,
            options: new CollectionRunOptions
            {
                DataRows =
                [
                    new() { ["port"] = "CNSHA" },
                    new() { ["port"] = "NLRTM" }
                ]
            },
            progress: new Progress<RunnerStepResult>(_ => Interlocked.Increment(ref progressCount)),
            customExecutor: (req, _, _, _, _, row, _) =>
            {
                if (row is not null) seenPorts.Add(row["port"]);
                return Task.FromResult(new HttpResponseSnapshot
                {
                    StatusCode = 200,
                    ReasonPhrase = "OK",
                    Timing = new ResponseTiming { TotalMs = 15 },
                    TestResults = [new ScriptTestResult { Name = "200 OK", Passed = true }]
                });
            });

        Assert.Equal(4, report.TotalRequests);
        Assert.Equal(4, report.PassedRequests);
        Assert.Equal(0, report.FailedRequests);
        Assert.Equal(4, report.TotalTestsPassed);
        Assert.Equal(["CNSHA", "CNSHA", "NLRTM", "NLRTM"], seenPorts);

        var reportJson = report.ExportJson();
        Assert.Contains("\"collection\": \"Smoke Suite\"", reportJson);
        Assert.Contains("\"passedRequests\": 4", reportJson);
    }
}
