using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PostDesk.Services;

/// <summary>
/// GitHub Releases 自动更新检查与流式下载服务（纯托管、System.Text.Json 源码生成，100% NativeAOT 兼容，参照 KeeDesk UpdateService.cs）。
/// </summary>
public sealed class UpdateService
{
    private const string GitHubReleasesApiUrl = "https://api.github.com/repos/pengpercy/PostDesk/releases";
    private const string ReleaseDownloadPrefix = "https://github.com/pengpercy/PostDesk/releases/download/";
    private const string CountryLookupUrl = "https://ipinfo.io/country";
    private static readonly string[] ChinaMirrorPrefixes = ["https://githubproxy.cc/", "https://gh-proxy.com/", "https://ghfast.top/"];
    private readonly HttpClient _httpClient;

    public UpdateService()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = true,
            AutomaticDecompression = System.Net.DecompressionMethods.All
        };
        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "PostDesk");
        _httpClient.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
    }

    public async Task<ReleaseInfo?> CheckForUpdatesAsync(string currentVersion, CancellationToken ct = default)
    {
        var release = await GetLatestReleaseAsync(ct);
        if (release is null) return null;

        var serverVersion = release.TagName.TrimStart('v', 'V');
        if (Version.TryParse(serverVersion, out var sVer) &&
            Version.TryParse(currentVersion.TrimStart('v', 'V'), out var cVer) &&
            sVer > cVer)
        {
            return release;
        }
        return null;
    }

    public async Task<ReleaseInfo?> GetLatestReleaseAsync(CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync(GitHubReleasesApiUrl, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}: {body}");
        }

        var json = await response.Content.ReadAsStringAsync(ct);
        var releases = JsonSerializer.Deserialize(json, GitHubUpdateJsonContext.Default.ListReleaseInfo) ?? [];

        return releases
            .Where(r => !r.Draft && !r.Prerelease && Version.TryParse(r.TagName.TrimStart('v', 'V'), out _))
            .OrderByDescending(r => Version.Parse(r.TagName.TrimStart('v', 'V')))
            .FirstOrDefault();
    }

    public async Task DownloadUpdateAsync(ReleaseAsset asset, string destinationPath, IProgress<(long Received, long Total)> progress, CancellationToken ct = default)
    {
        using var downloadClient = new HttpClient(new HttpClientHandler
        {
            UseProxy = true,
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
        })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        downloadClient.DefaultRequestHeaders.Add("User-Agent", "PostDesk");

        await DownloadAsync(downloadClient, asset, destinationPath, progress, ct, UpdateMirror.Current);
    }

    private static bool HasValidSha256Digest(string? digest)
    {
        if (digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (var ch in digest.AsSpan(7))
        {
            if (!Uri.IsHexDigit(ch))
                return false;
        }
        return true;
    }

    private static async Task<bool> IsMainlandChinaAsync(HttpClient client, CancellationToken token)
    {
        using var probe = CancellationTokenSource.CreateLinkedTokenSource(token);
        probe.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            var country = await client.GetStringAsync(CountryLookupUrl, probe.Token);
            return country.Trim().Equals("CN", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return false;
        }
    }

    internal static async Task DownloadAsync(
        HttpClient client,
        ReleaseAsset asset,
        string destinationPath,
        IProgress<(long Received, long Total)> progress,
        CancellationToken token, string? customMirror = null)
    {
        var url = asset.BrowserDownloadUrl;
        var mirror = UpdateMirror.Normalize(customMirror);
        // Only proxy this repository's public release assets that carry a valid SHA-256 digest from GitHub.
        if (url.StartsWith(ReleaseDownloadPrefix, StringComparison.OrdinalIgnoreCase)
            && HasValidSha256Digest(asset.Digest)
            && (mirror != null || await IsMainlandChinaAsync(client, token)))
        {
            foreach (var prefix in mirror == null ? ChinaMirrorPrefixes : new[] { mirror })
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    await DownloadFromAsync(client, prefix + url, asset, destinationPath, progress, mirror: true, token);
                    return;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    progress.Report((0, asset.Size));
                }
            }
        }

        await DownloadFromAsync(client, url, asset, destinationPath, progress, mirror: false, token);
    }

    private static async Task DownloadFromAsync(
        HttpClient client,
        string url,
        ReleaseAsset asset,
        string destinationPath,
        IProgress<(long Received, long Total)> progress,
        bool mirror,
        CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(mirror ? 2 : 10));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        timeout.CancelAfter(mirror ? TimeSpan.FromSeconds(6) : TimeSpan.FromMinutes(10));
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        var length = response.Content.Headers.ContentLength;
        if (asset.Size > 0 && length.HasValue && length != asset.Size)
            throw new InvalidDataException($"Unexpected size for {asset.Name}.");

        var total = asset.Size > 0 ? asset.Size : length ?? -1L;
        var partial = destinationPath + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            long received = 0;
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                while (true)
                {
                    // ResponseHeadersRead needs a separate timeout for stalled bodies.
                    timeout.CancelAfter(TimeSpan.FromSeconds(mirror ? 10 : 60));
                    var count = await stream.ReadAsync(buffer, timeout.Token);
                    if (count == 0) break;
                    received += count;
                    if (total > 0 && received > total)
                        throw new InvalidDataException($"Unexpected size for {asset.Name}.");
                    await file.WriteAsync(buffer.AsMemory(0, count), token);
                    sha256.AppendData(buffer, 0, count);
                    progress.Report((received, total));
                }
            }

            if (total > 0 && received != total)
                throw new InvalidDataException($"Incomplete download for {asset.Name}.");
            if (asset.Digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true &&
                !Convert.ToHexString(sha256.GetHashAndReset()).Equals(asset.Digest[7..], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Checksum mismatch for {asset.Name}.");

            token.ThrowIfCancellationRequested();
            File.Move(partial, destinationPath, overwrite: true);
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        {
            throw new HttpRequestException($"Download timed out for {asset.Name}.", ex);
        }
        finally
        {
            File.Delete(partial);
        }
    }
}

public sealed class ReleaseInfo
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = string.Empty;

    [JsonPropertyName("html_url")]
    public string HtmlUrl { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("draft")]
    public bool Draft { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("assets")]
    public List<ReleaseAsset> Assets { get; set; } = [];
}

public sealed class ReleaseAsset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("digest")]
    public string? Digest { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = false, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ReleaseInfo))]
[JsonSerializable(typeof(List<ReleaseInfo>))]
public partial class GitHubUpdateJsonContext : JsonSerializerContext;

/// <summary>
/// 按当前操作系统与 CPU 架构（x64 / arm64 / win7-x64）自动匹配最合适的 GitHub Release 安装包。
/// </summary>
public static class UpdateAssetSelector
{
    public static bool CanInstallCurrentPlatform => !OperatingSystem.IsLinux() ||
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPIMAGE")) ||
        LinuxPackageKind() != null;

    private static readonly Lazy<string?> InstalledLinuxPackageKind = new(DetectLinuxPackageKind);

    internal static string? LinuxPackageKind() => InstalledLinuxPackageKind.Value;

    private static string? DetectLinuxPackageKind()
    {
        if (!OperatingSystem.IsLinux() || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPIMAGE"))) return null;
        var executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable)) return null;
        foreach (var (manager, query, kind) in new[] { ("/usr/bin/dpkg-query", "-S", "deb"), ("/usr/bin/rpm", "-qf", "rpm") })
        {
            if (!File.Exists(manager)) continue;
            try
            {
                var start = new ProcessStartInfo(manager) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                start.ArgumentList.Add(query);
                if (kind == "rpm")
                {
                    start.ArgumentList.Add("--qf");
                    start.ArgumentList.Add("%{NAME}");
                }
                start.ArgumentList.Add(executable);
                using var process = Process.Start(start);
                if (process is null) continue;
                var stdout = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(1000)) { process.Kill(); continue; }
                if (process.ExitCode != 0) continue;
                var owner = stdout.GetAwaiter().GetResult().Trim();
                if (kind == "deb")
                    owner = owner.Split(':', 2)[0];
                if (owner.Equals("postdesk", StringComparison.OrdinalIgnoreCase))
                    return kind;
            }
            catch (Exception) { }
        }
        return null;
    }

    internal static ReleaseAsset? SelectLinuxPackage(ReleaseInfo release, string kind, Architecture arch)
    {
        if (kind is not ("deb" or "rpm") || arch is not (Architecture.X64 or Architecture.Arm64)) return null;
        var suffix = kind == "deb" ? (arch == Architecture.Arm64 ? "_arm64.deb" : "_amd64.deb")
            : (arch == Architecture.Arm64 ? ".aarch64.rpm" : ".x86_64.rpm");
        return release.Assets.FirstOrDefault(a => a.Name.StartsWith("PostDesk", StringComparison.OrdinalIgnoreCase)
            && a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            && a.Digest is { Length: 71 } digest && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            && digest.AsSpan(7).ToString().All(Uri.IsHexDigit));
    }

    public static ReleaseAsset? SelectPreferredAsset(ReleaseInfo release)
    {
        var version = release.TagName.TrimStart('v', 'V');
        var arch = RuntimeInformation.ProcessArchitecture;

        if (OperatingSystem.IsWindows())
        {
            var runtime = arch == Architecture.Arm64 ? "win-arm64"
                : OperatingSystem.IsWindowsVersionAtLeast(10) ? "win-x64"
                : "win7-x64";
            var exact = $"PostDesk_{version}.{runtime}.zip";
            return release.Assets.FirstOrDefault(a => a.Name.Equals(exact, StringComparison.OrdinalIgnoreCase))
                   ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith($".{runtime}.zip", StringComparison.OrdinalIgnoreCase))
                   ?? release.Assets.FirstOrDefault(a => a.Name.Contains(runtime, StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        }

        if (OperatingSystem.IsMacOS())
        {
            var runtime = arch == Architecture.Arm64 ? "osx-arm64" : "osx-x64";
            var zipExact = $"PostDesk_{version}.{runtime}.zip";
            var dmgExact = $"PostDesk_{version}.{runtime}.dmg";

            // 优先匹配 ditto 打包的 .zip（可直接在进程内解压替换，无需挂载 hdiutil）
            return release.Assets.FirstOrDefault(a => a.Name.Equals(zipExact, StringComparison.OrdinalIgnoreCase))
                   ?? release.Assets.FirstOrDefault(a => a.Name.Equals(dmgExact, StringComparison.OrdinalIgnoreCase))
                   ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith($".{runtime}.zip", StringComparison.OrdinalIgnoreCase))
                   ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith($".{runtime}.dmg", StringComparison.OrdinalIgnoreCase));
        }

        if (LinuxPackageKind() is { } kind) return SelectLinuxPackage(release, kind, arch);
        var linuxRuntime = arch == Architecture.Arm64 ? "aarch64" : "x86_64";
        var appImageExact = $"PostDesk-{version}.linux.{linuxRuntime}.AppImage";
        return release.Assets.FirstOrDefault(a => a.Name.Equals(appImageExact, StringComparison.OrdinalIgnoreCase))
               ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith($".linux.{linuxRuntime}.AppImage", StringComparison.OrdinalIgnoreCase))
               ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase));
    }
}
