using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PostDesk.Core.Auth;
using PostDesk.Core.Models;
using PostDesk.Core.Variables;

namespace PostDesk.Protocols.Http;

public interface ISubRequestSender
{
    Task<HttpResponseSnapshot> SendRawAsync(RequestDefinition request, CancellationToken cancellationToken = default);
}

/// <summary>
/// 高性能 HTTP/1.1 / HTTP/2 / HTTP/3 请求执行器（AOT 兼容），支持耗时采集、SSL 控制、Cookie 提取与重定向控制。
/// </summary>
public sealed class HttpRequestExecutor : ISubRequestSender
{
    public async Task<HttpResponseSnapshot> ExecuteAsync(
        RequestDefinition request,
        VariableScope scope,
        AuthConfig effectiveAuth,
        CancellationToken cancellationToken = default)
    {
        var totalSw = Stopwatch.StartNew();
        var snapshot = new HttpResponseSnapshot();

        try
        {
            var rawUrl = BulkEditParser.ApplyQueryParamsToUrl(request.Url, request.QueryParams);
            var resolvedUrl = scope.ResolveUrl(rawUrl, request.PathVariables);
            if (!resolvedUrl.Contains("://", StringComparison.Ordinal))
                resolvedUrl = "https://" + resolvedUrl;

            var headers = request.Headers
                .Where(h => h.Enabled && !string.IsNullOrWhiteSpace(h.Key))
                .Select(h => new KeyValueItem
                {
                    Key = scope.Resolve(h.Key),
                    Value = scope.Resolve(h.Value),
                    Enabled = true
                })
                .ToList();

            var (content, bodyBytes) = BuildContent(request.Body, scope, headers);
            AuthApplier.Apply(effectiveAuth, scope, request.Method, ref resolvedUrl, headers, bodyBytes);

            if (!Uri.TryCreate(resolvedUrl, UriKind.Absolute, out var uri))
                throw new UriFormatException($"Invalid request URL: {resolvedUrl}");

            using var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = request.Settings.FollowRedirects
                                    && !request.Settings.FollowOriginalHttpMethod
                                    && !request.Settings.FollowAuthorizationHeader
                                    && !request.Settings.RemoveRefererHeaderOnRedirect,
                MaxAutomaticRedirections = Math.Max(1, request.Settings.MaxRedirects),
                AutomaticDecompression = DecompressionMethods.All,
                UseCookies = false
            };

            if (!request.Settings.VerifySsl)
            {
                handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
            }

            if (!string.Equals(request.Settings.DisabledTlsProtocols, "None", StringComparison.OrdinalIgnoreCase))
            {
                handler.SslOptions.EnabledSslProtocols = request.Settings.DisabledTlsProtocols switch
                {
                    "TLS 1.0" => System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13,
                    "TLS 1.1" => System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13,
                    "TLS 1.0 + 1.1" => System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13,
                    _ => System.Security.Authentication.SslProtocols.None
                };
            }

            using var client = new HttpClient(handler)
            {
                Timeout = request.Settings.TimeoutMs <= 0
                    ? Timeout.InfiniteTimeSpan
                    : TimeSpan.FromMilliseconds(Math.Max(1000, request.Settings.TimeoutMs))
            };

            var manualRedirect = request.Settings.FollowRedirects
                                 && (request.Settings.FollowOriginalHttpMethod
                                     || request.Settings.FollowAuthorizationHeader
                                     || request.Settings.RemoveRefererHeaderOnRedirect);
            var maxRedirects = Math.Max(1, request.Settings.MaxRedirects);

            double socketInitMs = 0, dnsMs = 0, tcpMs = 0, tlsMs = 0;
            double connectDoneMs = 0;
            var networkInfo = new ResponseNetworkInfo();
            var sendStart = totalSw.Elapsed.TotalMilliseconds;

            // 通过 ConnectCallback + PlaintextStreamFilter 精确采集 DNS / TCP / TLS 各阶段耗时与网络/证书信息（零反射，NativeAOT 兼容）
            handler.ConnectCallback = async (ctx, ct) =>
            {
                var cbStart = totalSw.Elapsed.TotalMilliseconds;
                socketInitMs = Math.Max(0, cbStart - sendStart);

                var dnsStart = totalSw.Elapsed.TotalMilliseconds;
                var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
                var dnsEnd = totalSw.Elapsed.TotalMilliseconds;
                dnsMs = Math.Max(0, dnsEnd - dnsStart);

                var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp)
                {
                    NoDelay = true
                };
                try
                {
                    var tcpStart = totalSw.Elapsed.TotalMilliseconds;
                    await socket.ConnectAsync(addresses, ctx.DnsEndPoint.Port, ct);
                    connectDoneMs = totalSw.Elapsed.TotalMilliseconds;
                    tcpMs = Math.Max(0, connectDoneMs - tcpStart);
                    if (socket.LocalEndPoint is IPEndPoint localEp)
                        networkInfo.LocalAddress = localEp.Address.IsIPv4MappedToIPv6 ? localEp.Address.MapToIPv4().ToString() : localEp.Address.ToString();
                    if (socket.RemoteEndPoint is IPEndPoint remoteEp)
                        networkInfo.RemoteAddress = remoteEp.Address.IsIPv4MappedToIPv6 ? remoteEp.Address.MapToIPv4().ToString() : remoteEp.Address.ToString();
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            };

            handler.PlaintextStreamFilter = (ctx, _) =>
            {
                if (connectDoneMs > 0 && string.Equals(ctx.InitialRequestMessage.RequestUri?.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                {
                    tlsMs = Math.Max(0, totalSw.Elapsed.TotalMilliseconds - connectDoneMs);
                }
                if (ctx.PlaintextStream is System.Net.Security.SslStream ssl)
                {
                    networkInfo.TlsProtocol = ssl.SslProtocol.ToString() switch
                    {
                        "Tls13" => "TLSv1.3",
                        "Tls12" => "TLSv1.2",
                        "Tls11" => "TLSv1.1",
                        "Tls" => "TLSv1.0",
                        var other => other
                    };
                    networkInfo.CipherName = ssl.NegotiatedCipherSuite.ToString();
                    if (ssl.RemoteCertificate is { } rawCert)
                    {
                        using var cert = new System.Security.Cryptography.X509Certificates.X509Certificate2(rawCert);
                        networkInfo.CertificateCn = cert.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false);
                        networkInfo.IssuerCn = cert.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, true);
                        networkInfo.ValidUntil = cert.NotAfter.ToUniversalTime().ToString("MMM dd HH:mm:ss yyyy 'GMT'", System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                return ValueTask.FromResult(ctx.PlaintextStream);
            };

            var currentUri = uri;
            var currentMethod = new HttpMethod(request.Method.ToUpperInvariant());
            HttpResponseMessage response;
            int redirectCount = 0;

            while (true)
            {
                using var message = new HttpRequestMessage(currentMethod, currentUri);
                message.Version = request.Settings.HttpVersion switch
                {
                    "1.1" => HttpVersion.Version11,
                    "2" => HttpVersion.Version20,
                    "3" => HttpVersion.Version30,
                    _ => HttpVersion.Version20
                };
                message.VersionPolicy = request.Settings.HttpVersion == "auto"
                    ? HttpVersionPolicy.RequestVersionOrLower
                    : HttpVersionPolicy.RequestVersionExact;

                if (content is not null && (redirectCount == 0 || request.Settings.FollowOriginalHttpMethod))
                {
                    if (redirectCount == 0)
                        message.Content = content;
                    else if (bodyBytes.Length > 0 || request.Body.Mode == BodyMode.Raw)
                    {
                        message.Content = new ByteArrayContent(bodyBytes);
                        if (request.Body.Mode == BodyMode.Raw)
                            message.Content.Headers.ContentType = content.Headers.ContentType;
                    }
                }

                foreach (var h in headers)
                {
                    if (request.Body.Mode == BodyMode.Raw && message.Content?.Headers.ContentType is not null
                        && h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (redirectCount > 0 && request.Settings.RemoveRefererHeaderOnRedirect
                        && h.Key.Equals("Referer", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (redirectCount > 0 && !request.Settings.FollowAuthorizationHeader
                        && !string.Equals(currentUri.Host, uri.Host, StringComparison.OrdinalIgnoreCase)
                        && h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!message.Headers.TryAddWithoutValidation(h.Key, h.Value))
                        message.Content?.Headers.TryAddWithoutValidation(h.Key, h.Value);
                }

                if (request.Settings.SendNoCacheHeader
                    && !headers.Any(h => h.Key.Equals("Cache-Control", StringComparison.OrdinalIgnoreCase)))
                {
                    message.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
                }

                if (redirectCount == 0)
                {
                    long reqHeaderBytes = $"{message.Method} {currentUri.PathAndQuery} HTTP/{message.Version}\r\nHost: {currentUri.Authority}\r\n".Length + 2;
                    foreach (var h in headers)
                        reqHeaderBytes += h.Key.Length + h.Value.Length + 4;
                    snapshot.RequestHeaderBytes = reqHeaderBytes;
                    snapshot.RequestBodyBytes = bodyBytes.Length;

                    snapshot.ConsoleLogs.Add(new ConsoleLogEntry
                    {
                        Level = "request",
                        Message = $"{message.Method} {currentUri}",
                        Detail = string.Join('\n', headers.Select(h => $"{h.Key}: {h.Value}"))
                    });
                }

                response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

                if (manualRedirect
                    && (int)response.StatusCode is 301 or 302 or 303 or 307 or 308
                    && response.Headers.Location is { } location
                    && redirectCount < maxRedirects)
                {
                    var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                    if (!request.Settings.FollowOriginalHttpMethod && (int)response.StatusCode is 301 or 302 or 303)
                        currentMethod = HttpMethod.Get;
                    response.Dispose();
                    currentUri = nextUri;
                    redirectCount++;
                    continue;
                }

                break;
            }

            using var finalResponse = response;
            var headersDone = totalSw.Elapsed.TotalMilliseconds;

            // 对齐最大响应大小限制（默认 50 MB，设为 0 表示不限制）
            var maxBytes = request.Settings.MaxResponseSizeMb > 0
                ? request.Settings.MaxResponseSizeMb * 1024L * 1024L
                : long.MaxValue;
            byte[] responseBytes;
            if (maxBytes == long.MaxValue)
            {
                responseBytes = await finalResponse.Content.ReadAsByteArrayAsync(cancellationToken);
            }
            else
            {
                await using var respStream = await finalResponse.Content.ReadAsStreamAsync(cancellationToken);
                using var ms = new MemoryStream();
                var buf = new byte[16384];
                long totalRead = 0;
                int read;
                while ((read = await respStream.ReadAsync(buf, cancellationToken)) > 0)
                {
                    totalRead += read;
                    if (totalRead > maxBytes)
                        throw new InvalidOperationException(
                            $"Maximum response size reached ({request.Settings.MaxResponseSizeMb} MB). Use 'Send and Download' or increase Max Response Size in Settings.");
                    ms.Write(buf, 0, read);
                }
                responseBytes = ms.ToArray();
            }
            var downloadDone = totalSw.Elapsed.TotalMilliseconds;

            snapshot.StatusCode = (int)finalResponse.StatusCode;
            snapshot.ReasonPhrase = finalResponse.ReasonPhrase ?? finalResponse.StatusCode.ToString();
            snapshot.HttpVersion = finalResponse.Version.ToString();
            snapshot.RawBytes = responseBytes;
            snapshot.UncompressedBodyBytes = responseBytes.Length;
            snapshot.BodyBytes = finalResponse.Content.Headers.ContentLength is { } wireLen && wireLen > 0 && wireLen < responseBytes.Length
                ? wireLen
                : responseBytes.Length;
            snapshot.BodyText = DecodeBodyText(responseBytes, finalResponse.Content.Headers.ContentType);
            snapshot.ContentType = finalResponse.Content.Headers.ContentType?.ToString() ?? string.Empty;

            long headerSize = 0;
            foreach (var h in finalResponse.Headers)
            {
                foreach (var val in h.Value)
                {
                    snapshot.Headers.Add(new KeyValueItem { Key = h.Key, Value = val, Enabled = true });
                    headerSize += h.Key.Length + val.Length + 4;
                    if (!request.Settings.DisableCookieJar && h.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                        ParseSetCookie(val, snapshot.Cookies);
                }
            }
            foreach (var h in finalResponse.Content.Headers)
            {
                foreach (var val in h.Value)
                {
                    snapshot.Headers.Add(new KeyValueItem { Key = h.Key, Value = val, Enabled = true });
                    headerSize += h.Key.Length + val.Length + 4;
                }
            }

            var processDone = totalSw.Elapsed.TotalMilliseconds;
            var networkSetupMs = socketInitMs + dnsMs + tcpMs + tlsMs;
            snapshot.HeaderBytes = headerSize;
            snapshot.Network = networkInfo;
            snapshot.Timing = new ResponseTiming
            {
                PrepareMs = Math.Max(0, sendStart),
                SocketInitMs = socketInitMs,
                DnsMs = dnsMs,
                TcpMs = tcpMs,
                TlsMs = tlsMs,
                FirstByteMs = Math.Max(0, headersDone - sendStart - networkSetupMs),
                DownloadMs = Math.Max(0, downloadDone - headersDone),
                ProcessMs = Math.Max(0, processDone - downloadDone),
                TotalMs = processDone
            };
        }
        catch (Exception ex)
        {
            snapshot.ErrorMessage = ex.Message;
            snapshot.Timing.TotalMs = totalSw.Elapsed.TotalMilliseconds;
            snapshot.ConsoleLogs.Add(new ConsoleLogEntry
            {
                Level = "error",
                Message = $"Request failed: {ex.Message}"
            });
        }

        return snapshot;
    }

    public Task<HttpResponseSnapshot> SendRawAsync(RequestDefinition request, CancellationToken cancellationToken = default)
        => ExecuteAsync(request, new VariableScope(), request.Auth, cancellationToken);

    private static (HttpContent? Content, byte[] Bytes) BuildContent(
        RequestBodyConfig body,
        VariableScope scope,
        List<KeyValueItem> headers)
    {
        switch (body.Mode)
        {
            case BodyMode.Raw:
            {
                var raw = scope.Resolve(body.Raw);
                var bytes = Encoding.UTF8.GetBytes(raw);
                var ct = headers.FirstOrDefault(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value;
                var mediaType = body.RawLanguage switch
                {
                    RawBodyLanguage.Json => "application/json",
                    RawBodyLanguage.Xml => "application/xml",
                    RawBodyLanguage.Html => "text/html",
                    RawBodyLanguage.JavaScript => "application/javascript",
                    _ => "text/plain"
                };
                var contentType = MediaTypeHeaderValue.TryParse(ct, out var specified)
                    ? specified
                    : new MediaTypeHeaderValue(mediaType) { CharSet = "utf-8" };
                return (new ByteArrayContent(bytes) { Headers = { ContentType = contentType } }, bytes);
            }
            case BodyMode.UrlEncoded:
            {
                var pairs = body.UrlEncoded
                    .Where(x => x.Enabled && !string.IsNullOrEmpty(x.Key))
                    .Select(x => new KeyValuePair<string, string>(scope.Resolve(x.Key), scope.Resolve(x.Value)))
                    .ToList();
                var formContent = new FormUrlEncodedContent(pairs);
                var encoded = string.Join('&', pairs.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
                return (formContent, Encoding.UTF8.GetBytes(encoded));
            }
            case BodyMode.FormData:
            {
                var multipart = new MultipartFormDataContent();
                foreach (var item in body.FormData.Where(x => x.Enabled && !string.IsNullOrEmpty(x.Key)))
                {
                    var key = scope.Resolve(item.Key);
                    var val = scope.Resolve(item.Value);
                    if (item.Type == "file" && File.Exists(val))
                    {
                        var fileBytes = File.ReadAllBytes(val);
                        multipart.Add(new ByteArrayContent(fileBytes), key, Path.GetFileName(val));
                    }
                    else
                    {
                        multipart.Add(new StringContent(val, Encoding.UTF8), key);
                    }
                }
                return (multipart, []);
            }
            case BodyMode.Binary when !string.IsNullOrWhiteSpace(body.BinaryFilePath) && File.Exists(body.BinaryFilePath):
            {
                var bytes = File.ReadAllBytes(body.BinaryFilePath);
                return (new ByteArrayContent(bytes), bytes);
            }
            case BodyMode.GraphQL:
            {
                var query = scope.Resolve(body.GraphQLQuery);
                var vars = scope.Resolve(body.GraphQLVariables);
                var escapedQuery = JsonEncodedText.Encode(query).ToString();
                var json = $"{{\"query\":\"{escapedQuery}\",\"variables\":{(string.IsNullOrWhiteSpace(vars) ? "{}" : vars.Trim())}}}";
                var bytes = Encoding.UTF8.GetBytes(json);
                return (new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" } } }, bytes);
            }
            default:
                return (null, []);
        }
    }

    private static string DecodeBodyText(byte[] bytes, MediaTypeHeaderValue? contentType)
    {
        if (bytes.Length == 0) return string.Empty;
        try
        {
            if (!string.IsNullOrWhiteSpace(contentType?.CharSet))
            {
                var enc = Encoding.GetEncoding(contentType.CharSet.Trim('"'));
                return enc.GetString(bytes);
            }
        }
        catch
        {
            // fallback to UTF-8
        }
        return Encoding.UTF8.GetString(bytes);
    }

    private static void ParseSetCookie(string setCookieHeader, List<KeyValueItem> cookies)
    {
        var firstSemi = setCookieHeader.IndexOf(';');
        var pair = firstSemi >= 0 ? setCookieHeader[..firstSemi] : setCookieHeader;
        var eq = pair.IndexOf('=');
        if (eq <= 0) return;
        cookies.Add(new KeyValueItem
        {
            Key = pair[..eq].Trim(),
            Value = pair[(eq + 1)..].Trim(),
            Description = firstSemi >= 0 ? setCookieHeader[(firstSemi + 1)..].Trim() : string.Empty,
            Enabled = true
        });
    }

    public static string TryPrettyFormatJson(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        try
        {
            using var doc = JsonDocument.Parse(text);
            using var ms = new MemoryStream();
            // 使用 UnsafeRelaxedJsonEscaping 保留中文、+、&、<、>、' 等原始字符，避免响应体被转成 \uXXXX
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions
            {
                Indented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }))
                doc.WriteTo(w);
            return Encoding.UTF8.GetString(ms.ToArray());
        }
        catch
        {
            return text;
        }
    }
}
