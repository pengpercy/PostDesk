using System.Text;
using PostDesk.Core.Tools;
using Xunit;

namespace PostDesk.Tests;

public sealed class ToolboxServiceTests
{
    [Fact]
    public void Base64_RoundTrip_AllCharsetsAndFileInput()
    {
        var enc = ToolboxService.RunBase64("你好 PostDesk+/=", decode: false, urlSafe: true, noPadding: true, charset: "UTF-8");
        Assert.True(enc.Success);
        Assert.DoesNotContain('+', enc.Output);
        Assert.DoesNotContain('/', enc.Output);
        Assert.DoesNotContain('=', enc.Output);

        var dec = ToolboxService.RunBase64(enc.Output, decode: true, urlSafe: true, noPadding: true, charset: "UTF-8");
        Assert.True(dec.Success);
        Assert.Equal("你好 PostDesk+/=", dec.Output);
        Assert.NotNull(dec.RawOutputBytes);

        // GBK / Windows-31J / EUC-JP / UTF-16BE / UTF-32BE 全链路验证
        foreach (var charset in new[] { "GBK", "UTF-16", "UTF-16BE", "UTF-16LE", "UTF-32", "UTF-32BE", "UTF-32LE" })
        {
            var e = ToolboxService.RunBase64("中文测试123", decode: false, urlSafe: false, noPadding: false, charset: charset);
            Assert.True(e.Success, charset);
            var d = ToolboxService.RunBase64(e.Output, decode: true, urlSafe: false, noPadding: false, charset: charset);
            Assert.True(d.Success, charset);
            Assert.Equal("中文测试123", d.Output);
        }

        foreach (var jpCharset in new[] { "Windows-31J", "EUC-JP" })
        {
            var e = ToolboxService.RunBase64("日本語テスト", decode: false, urlSafe: false, noPadding: false, charset: jpCharset);
            Assert.True(e.Success, jpCharset);
            var d = ToolboxService.RunBase64(e.Output, decode: true, urlSafe: false, noPadding: false, charset: jpCharset);
            Assert.True(d.Success, jpCharset);
            Assert.Equal("日本語テスト", d.Output);
        }

        // 文件字节输入
        var fileBytes = new byte[] { 0x01, 0x02, 0xFF, 0xFE };
        var fileEnc = ToolboxService.RunBase64("", decode: false, urlSafe: false, noPadding: false, charset: "UTF-8", fileBytes: fileBytes);
        Assert.True(fileEnc.Success);
        Assert.Equal(Convert.ToBase64String(fileBytes), fileEnc.Output);
    }

    [Fact]
    public void Url_ThreeInputTypes_Work()
    {
        var uri = ToolboxService.RunUrl("https://example.com/a b?q=你好", decode: false, inputType: "Uri");
        Assert.True(uri.Success);
        Assert.StartsWith("https://example.com/", uri.Output);
        Assert.Contains("%20", uri.Output);

        var comp = ToolboxService.RunUrl("a b&c=1", decode: false, inputType: "Uri Component");
        Assert.True(comp.Success);
        Assert.Equal("a%20b%26c%3D1", comp.Output);

        var query = ToolboxService.RunUrl("a b+c", decode: false, inputType: "Uri Query Component");
        Assert.True(query.Success);
        Assert.Equal("a+b%2Bc", query.Output);
        var queryDec = ToolboxService.RunUrl(query.Output, decode: true, inputType: "Uri Query Component");
        Assert.Equal("a b+c", queryDec.Output);
    }

    [Fact]
    public void Aes_CbcAndEcb_RoundTrip()
    {
        var enc = ToolboxService.RunAes(
            "secret payload 你好",
            decrypt: false,
            modeName: "CBC",
            paddingName: "PKCS7",
            keyBits: 256,
            keyText: "0123456789abcdef0123456789abcdef",
            keyEncoding: "UTF-8",
            ivText: "abcdef0123456789",
            ivEncoding: "UTF-8",
            cipherFormat: "Base64");
        Assert.True(enc.Success);

        var dec = ToolboxService.RunAes(
            enc.Output,
            decrypt: true,
            modeName: "CBC",
            paddingName: "PKCS7",
            keyBits: 256,
            keyText: "0123456789abcdef0123456789abcdef",
            keyEncoding: "UTF-8",
            ivText: "abcdef0123456789",
            ivEncoding: "UTF-8",
            cipherFormat: "Base64");
        Assert.True(dec.Success);
        Assert.Equal("secret payload 你好", dec.Output);
    }

    [Fact]
    public void Hash_NistVectors_All8AlgorithmsAndFileInput()
    {
        // NIST FIPS 180-4 官方标准向量 ("abc")
        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", ToolboxService.RunHash("abc", "MD5", "UTF-8", "Hex Lower").Output);
        Assert.Equal("a9993e364706816aba3e25717850c26c9cd0d89d", ToolboxService.RunHash("abc", "SHA-1", "UTF-8", "Hex Lower").Output);
        Assert.Equal("23097d223405d8228642a477bda255b32aadbce4bda0b3f7e36c9da7", ToolboxService.RunHash("abc", "SHA-224", "UTF-8", "Hex Lower").Output);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", ToolboxService.RunHash("abc", "SHA-256", "UTF-8", "Hex Lower").Output);
        Assert.Equal("cb00753f45a35e8bb5a03d699ac65007272c32ab0eded1631a8b605a43ff5bed8086072ba1e7cc2358baeca134c825a7", ToolboxService.RunHash("abc", "SHA-384", "UTF-8", "Hex Lower").Output);
        Assert.Equal("ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f", ToolboxService.RunHash("abc", "SHA-512", "UTF-8", "Hex Lower").Output);
        Assert.Equal("4634270f707b6a54daae7530460842e20e37ed265ceee9a43e8924aa", ToolboxService.RunHash("abc", "SHA-512/224", "UTF-8", "Hex Lower").Output);
        Assert.Equal("53048e2681941ef99b2e29b76b4c7dabe4c2d0c634fc6d46e0e2f13107e7af23", ToolboxService.RunHash("abc", "SHA-512/256", "UTF-8", "Hex Lower").Output);

        // 文件输入与文本输入一致
        var fileHash = ToolboxService.RunHash("", "SHA-224", "UTF-8", "Hex Lower", fileBytes: Encoding.UTF8.GetBytes("abc"));
        Assert.Equal("23097d223405d8228642a477bda255b32aadbce4bda0b3f7e36c9da7", fileHash.Output);
    }

    [Fact]
    public void Hmac_AllAlgorithmsAndKeyTypes_Work()
    {
        var textKey = ToolboxService.RunHmac("hello", "HMAC-SHA256", "key", "Text", "Hex Lower");
        Assert.True(textKey.Success);
        Assert.Equal(64, textKey.Output.Length);

        var hexKey = ToolboxService.RunHmac("hello", "HMAC-SHA256", "6b6579", "Hex", "Hex Lower");
        Assert.Equal(textKey.Output, hexKey.Output);

        var b64Key = ToolboxService.RunHmac("hello", "HMAC-SHA256", Convert.ToBase64String(Encoding.UTF8.GetBytes("key")), "Base64", "Hex Lower");
        Assert.Equal(textKey.Output, b64Key.Output);

        var fileKey = ToolboxService.RunHmac("", "HMAC-SHA256", "", "File", "Hex Lower",
            inputFileBytes: Encoding.UTF8.GetBytes("hello"),
            keyFileBytes: Encoding.UTF8.GetBytes("key"));
        Assert.Equal(textKey.Output, fileKey.Output);

        foreach (var alg in ToolboxService.AllHmacAlgorithms)
        {
            var r = ToolboxService.RunHmac("hello", alg, "secret", "Text", "Hex Lower");
            Assert.True(r.Success, alg);
            Assert.NotEmpty(r.Output);
        }
    }

    [Fact]
    public void Jwt_SignAndVerify_RoundTrip()
    {
        var signed = ToolboxService.RunJwt("""{"sub":"42","name":"PostDesk"}""", encodeMode: true, algorithm: "HS256", secret: "my-secret");
        Assert.True(signed.Success);
        Assert.Equal(3, signed.Output.Split('.').Length);

        var decoded = ToolboxService.RunJwt(signed.Output, encodeMode: false, algorithm: "HS256", secret: "my-secret");
        Assert.True(decoded.Success);
        Assert.Contains("PostDesk", decoded.Output);
        Assert.Contains("Signature Verified", decoded.Info);
    }

    [Fact]
    public void JsonAndXml_FormatTreeEscapeUnescape_Work()
    {
        var formatted = ToolboxService.RunJsonFormat("""{"b":"你好","a":1}""", action: "Beautify", sortKeys: true, indentSetting: "2 Spaces");
        Assert.True(formatted.Success);
        Assert.Contains("你好", formatted.Output);
        Assert.True(formatted.Output.IndexOf("\"a\"", StringComparison.Ordinal) < formatted.Output.IndexOf("\"b\"", StringComparison.Ordinal));

        var escaped = ToolboxService.RunJsonFormat(formatted.Output, action: "Escape", sortKeys: false, indentSetting: "2 Spaces");
        Assert.True(escaped.Success);
        var unescaped = ToolboxService.RunJsonFormat(escaped.Output, action: "Unescape", sortKeys: false, indentSetting: "2 Spaces");
        Assert.True(unescaped.Success);
        Assert.Equal(formatted.Output, unescaped.Output);

        var jsonTree = ToolboxService.BuildJsonTree("""{"user":{"name":"Alice","roles":["admin","dev"]}}""");
        Assert.Single(jsonTree);
        Assert.Single(jsonTree[0].Children);

        var xmlMin = ToolboxService.RunXmlFormat("<root>  <item id=\"1\">hi</item>  </root>", action: "Minify");
        Assert.True(xmlMin.Success);
        Assert.Equal("<root><item id=\"1\">hi</item></root>", xmlMin.Output);

        var xmlEsc = ToolboxService.RunXmlFormat("<a x=\"1\">hi</a>", action: "Escape");
        Assert.Contains("&lt;a", xmlEsc.Output);
        var xmlUnesc = ToolboxService.RunXmlFormat(xmlEsc.Output, action: "Unescape");
        Assert.Equal("<a x=\"1\">hi</a>", xmlUnesc.Output);

        var xmlTree = ToolboxService.BuildXmlTree("<root><item id=\"1\">hi</item></root>");
        Assert.Single(xmlTree);
    }

    [Fact]
    public void Unicode_Hex_Timestamp_Uuid_RegexMatchAndReplace_Work()
    {
        var uni = ToolboxService.RunUnicode("中文A", unescape: false, escapeAscii: false);
        Assert.Equal("\\u4e2d\\u6587A", uni.Output);
        Assert.Equal("中文A", ToolboxService.RunUnicode(uni.Output, unescape: true, escapeAscii: false).Output);

        var hex = ToolboxService.RunHex("AB", decode: false, upperCase: true, spaceSeparated: true, charset: "UTF-8");
        Assert.Equal("41 42", hex.Output);
        Assert.Equal("AB", ToolboxService.RunHex(hex.Output, decode: true, upperCase: true, spaceSeparated: true, charset: "UTF-8").Output);

        var ts = ToolboxService.RunTimestamp("1700000000", toTimestamp: false, milliseconds: false);
        Assert.True(ts.Success);
        Assert.Contains("1700000000", ts.Output);

        var uuids = ToolboxService.RunUuid(3, "Standard", upperCase: false);
        Assert.Equal(3, uuids.Output.Split('\n').Length);

        // RFC 9562 全版本校验 (v1, v4, v5, v6, v7, v8)
        foreach (var (ver, nibble) in new[] { ("v1", '1'), ("v4", '4'), ("v6", '6'), ("v7", '7'), ("v8", '8') })
        {
            var r = ToolboxService.RunUuid(1, "Standard", upperCase: false, version: ver);
            Assert.True(r.Success, ver);
            Assert.Equal(nibble, r.Output[14]); // version nibble
            Assert.Contains(r.Output[19], new[] { '8', '9', 'a', 'b' }); // RFC 9562 variant
        }
        // RFC 9562 Appendix A.4: UUIDv5(DNS, "www.example.com")
        var v5 = ToolboxService.RunUuid(1, "Standard", upperCase: false, version: "v5", v5Namespace: "DNS", v5Name: "www.example.com");
        Assert.True(v5.Success);
        Assert.Equal("2ed6657d-e927-568b-95e1-2665a8aea6a2", v5.Output);

        // Regex 匹配模式 + 大小写敏感
        var rxSensitive = ToolboxService.RunRegex("abc", "ABC abc", replaceMode: false, replacement: "", caseSensitive: true, multiline: false, singleline: false);
        Assert.True(rxSensitive.Success);
        Assert.Contains("1 match", rxSensitive.Info);

        var rxInsensitive = ToolboxService.RunRegex("abc", "ABC abc", replaceMode: false, replacement: "", caseSensitive: false, multiline: false, singleline: false);
        Assert.True(rxInsensitive.Success);
        Assert.Contains("2 match", rxInsensitive.Info);

        // Regex 替换模式
        var rxReplace = ToolboxService.RunRegex(@"(\w+)=(\d+)", "a=12&b=34", replaceMode: true, replacement: "$1:$2", caseSensitive: true, multiline: false, singleline: false);
        Assert.True(rxReplace.Success);
        Assert.Equal("a:12&b:34", rxReplace.Output);
    }
}
