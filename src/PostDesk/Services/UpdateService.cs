using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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

    public async Task DownloadUpdateAsync(ReleaseAsset asset, string destinationPath, IProgress<double> progress, CancellationToken ct = default)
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

        var byteProgress = new Progress<(long Received, long Total)>(p =>
        {
            if (p.Total > 0)
                progress.Report((double)p.Received / p.Total);
            else if (p.Received == 0)
                progress.Report(0);
        });
        await DownloadAsync(downloadClient, asset, destinationPath, byteProgress, ct, UpdateMirror.Current);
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

        var linuxRuntime = arch == Architecture.Arm64 ? "aarch64" : "x86_64";
        var appImageExact = $"PostDesk-{version}.linux.{linuxRuntime}.AppImage";
        return release.Assets.FirstOrDefault(a => a.Name.Equals(appImageExact, StringComparison.OrdinalIgnoreCase))
               ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith($".linux.{linuxRuntime}.AppImage", StringComparison.OrdinalIgnoreCase))
               ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// 跨平台静默热替换升级器（macOS .app 替换、Windows ZIP 覆盖、Linux AppImage 替换并自动重启）。
/// </summary>
public static class UpdateApplier
{
    public static Task<bool> TryApplyUpdateAsync(string downloadedFilePath)
    {
        if (OperatingSystem.IsWindows()) return TryApplyWindowsZipAsync(downloadedFilePath);
        if (OperatingSystem.IsMacOS()) return TryApplyMacBundleAsync(downloadedFilePath);
        return TryApplyLinuxAppImageAsync(downloadedFilePath);
    }

    private static Task<bool> TryApplyWindowsZipAsync(string zipPath)
    {
        if (!zipPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(false);
        var processPath = Environment.ProcessPath;
        var targetDir = string.IsNullOrWhiteSpace(processPath) ? null : Path.GetDirectoryName(processPath);
        if (string.IsNullOrWhiteSpace(processPath) || string.IsNullOrWhiteSpace(targetDir)) return Task.FromResult(false);

        var updaterDir = Path.Combine(Path.GetTempPath(), "PostDesk", "updater");
        Directory.CreateDirectory(updaterDir);
        var extractedDir = Path.Combine(updaterDir, "extracted");
        var scriptPath = Path.Combine(updaterDir, "apply_update.bat");
        var executableName = $"{BuildInfo.AppName}.exe";
        var updatedProcessPath = Path.Combine(targetDir, executableName);

        var bat = $"""
            @echo off
            set PID={Environment.ProcessId}
            :wait
            tasklist /fi "PID eq %PID%" | find "%PID%" >nul
            if "%ERRORLEVEL%"=="0" (timeout /t 1 /nobreak >nul & goto wait)
            rmdir /s /q "{extractedDir}" 2>nul
            mkdir "{extractedDir}"
            powershell -NoProfile -ExecutionPolicy Bypass -Command "Expand-Archive -LiteralPath '{zipPath}' -DestinationPath '{extractedDir}' -Force -ErrorAction Stop"
            if errorlevel 1 exit /b 1
            set "PACKAGE_DIR={extractedDir}"
            if exist "{extractedDir}\{BuildInfo.AppName}\{executableName}" set "PACKAGE_DIR={extractedDir}\{BuildInfo.AppName}"
            if not exist "%PACKAGE_DIR%\{executableName}" exit /b 1
            robocopy "%PACKAGE_DIR%" "{targetDir}" /E /NFL /NDL /NJH /NJS /NP
            if errorlevel 8 exit /b 1
            start "" "{updatedProcessPath}"
            """;
        File.WriteAllText(scriptPath, bat, Encoding.UTF8);

        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{scriptPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = updaterDir
        });
        return Task.FromResult(true);
    }

    private static Task<bool> TryApplyMacBundleAsync(string archivePath)
    {
        var processPath = Environment.ProcessPath;
        var appBundlePath = FindAppBundlePath(processPath);
        if (string.IsNullOrWhiteSpace(appBundlePath)) return Task.FromResult(false);

        var updaterDir = Path.Combine(Path.GetTempPath(), "PostDesk", "updater");
        Directory.CreateDirectory(updaterDir);
        var scriptPath = Path.Combine(updaterDir, "apply_update.sh");

        var sh = $$"""
            #!/usr/bin/env bash
            set -e
            PID={{Environment.ProcessId}}
            ARCHIVE='{{QuoteSh(archivePath)}}'
            TARGET_APP='{{QuoteSh(appBundlePath)}}'
            while kill -0 "$PID" 2>/dev/null; do sleep 1; done
            TMPDIR=$(mktemp -d)
            trap 'rm -rf "$TMPDIR"' EXIT
            if [[ "$ARCHIVE" == *.zip ]]; then
              ditto -x -k "$ARCHIVE" "$TMPDIR"
            elif [[ "$ARCHIVE" == *.dmg ]]; then
              MOUNT_POINT=$(hdiutil attach -nobrowse -readonly "$ARCHIVE" | awk -F'\t' '/\/Volumes\//{print $NF; exit}')
              cp -R "$MOUNT_POINT"/*.app "$TMPDIR"/ || true
              hdiutil detach "$MOUNT_POINT" || true
            else
              exit 1
            fi
            NEW_APP=$(find "$TMPDIR" -maxdepth 2 -name '*.app' -print -quit)
            if [[ -z "$NEW_APP" ]]; then exit 1; fi
            BACKUP_APP="$TARGET_APP.bak"
            rm -rf "$BACKUP_APP" || true
            mv "$TARGET_APP" "$BACKUP_APP"
            ditto "$NEW_APP" "$TARGET_APP"
            xattr -dr com.apple.quarantine "$TARGET_APP" >/dev/null 2>&1 || true
            open "$TARGET_APP"
            rm -rf "$BACKUP_APP"
            """;
        File.WriteAllText(scriptPath, sh, new UTF8Encoding(false));

        Process.Start(new ProcessStartInfo("/bin/bash", $"\"{scriptPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = updaterDir
        });
        return Task.FromResult(true);
    }

    private static Task<bool> TryApplyLinuxAppImageAsync(string downloadedPath)
    {
        var appImagePath = Environment.GetEnvironmentVariable("APPIMAGE");
        if (string.IsNullOrWhiteSpace(appImagePath) || !downloadedPath.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(false);

        var updaterDir = Path.Combine(Path.GetTempPath(), "PostDesk", "updater");
        Directory.CreateDirectory(updaterDir);
        var scriptPath = Path.Combine(updaterDir, "apply_update.sh");

        var sh = $"""
            #!/usr/bin/env bash
            set -e
            PID={Environment.ProcessId}
            while kill -0 "$PID" 2>/dev/null; do sleep 1; done
            chmod +x '{QuoteSh(downloadedPath)}'
            mv -f '{QuoteSh(downloadedPath)}' '{QuoteSh(appImagePath)}'
            '{QuoteSh(appImagePath)}' >/dev/null 2>&1 &
            """;
        File.WriteAllText(scriptPath, sh, new UTF8Encoding(false));

        Process.Start(new ProcessStartInfo("/bin/bash", $"\"{scriptPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = updaterDir
        });
        return Task.FromResult(true);
    }

    private static string? FindAppBundlePath(string? processPath)
    {
        var dir = string.IsNullOrWhiteSpace(processPath) ? null : Path.GetDirectoryName(processPath);
        while (!string.IsNullOrWhiteSpace(dir))
        {
            if (dir.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Directory.Exists(dir))
                return dir;
            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }

    private static string QuoteSh(string s) => s.Replace("'", "'\"'\"'");
}
