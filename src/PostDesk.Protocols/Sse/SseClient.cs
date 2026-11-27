using System.Runtime.CompilerServices;
using System.Text;
using PostDesk.Core.Models;

namespace PostDesk.Protocols.Sse;

public sealed record SseEvent(
    DateTimeOffset Timestamp,
    string EventType,
    string Id,
    string Data,
    int? RetryMs);

/// <summary>
/// Server-Sent Events (text/event-stream) 流式解析客户端。
/// </summary>
public sealed class SseClient
{
    public async IAsyncEnumerable<SseEvent> StreamAsync(
        string url,
        IEnumerable<KeyValueItem>? headers = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("Accept", "text/event-stream");
        req.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");

        if (headers is not null)
        {
            foreach (var h in headers.Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.Key)))
                req.Headers.TryAddWithoutValidation(h.Key, h.Value);
        }

        using var response = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var eventType = "message";
        var id = string.Empty;
        int? retry = null;
        var dataBuilder = new StringBuilder();

        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null) break;

            if (line.Length == 0)
            {
                if (dataBuilder.Length > 0)
                {
                    if (dataBuilder[^1] == '\n') dataBuilder.Length--;
                    yield return new SseEvent(DateTimeOffset.Now, eventType, id, dataBuilder.ToString(), retry);
                    dataBuilder.Clear();
                    eventType = "message";
                    retry = null;
                }
                continue;
            }

            if (line.StartsWith(':')) continue; // SSE comment

            var colon = line.IndexOf(':');
            var field = colon >= 0 ? line[..colon] : line;
            var value = colon >= 0 ? line[(colon + 1)..] : string.Empty;
            if (value.StartsWith(' ')) value = value[1..];

            switch (field)
            {
                case "event": eventType = value; break;
                case "id": id = value; break;
                case "data": dataBuilder.Append(value).Append('\n'); break;
                case "retry":
                    if (int.TryParse(value, out var ms)) retry = ms;
                    break;
            }
        }
    }
}
