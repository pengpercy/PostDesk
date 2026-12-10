using PostDesk.Protocols.Http;
using Xunit;

namespace PostDesk.Tests;

public sealed class JsonFormattingTests
{
    [Fact]
    public void TryPrettyFormatJson_PreservesUnicodeAndSpecialCharactersWithoutEscaping()
    {
        var raw = """{"msg":"你好，PostDesk!","expr":"a+b&c<d>e'f","url":"https://example.com/?a=1&b=2"}""";

        var formatted = HttpRequestExecutor.TryPrettyFormatJson(raw);

        Assert.Contains("你好，PostDesk!", formatted);
        Assert.Contains("a+b&c<d>e'f", formatted);
        Assert.Contains("https://example.com/?a=1&b=2", formatted);
        Assert.DoesNotContain("\\u", formatted, StringComparison.OrdinalIgnoreCase);
    }
}
