using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AntigravityAccountSwitcher.Services.Interfaces;
using Microsoft.Win32;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Dual-channel auto-updater and privacy-safe anonymous install telemetry service.
/// - Default (Cloud/Private) build: checks https://github.com/hby-software/GravityShift/api/v1/app/latest
///   and sends a zero-PII hashed install ping to /api/v1/app/ping.
/// - PUBLIC_OSS build (#if PUBLIC_OSS): checks GitHub Releases API directly and sends ZERO telemetry.
/// </summary>
public sealed class AppUpdateService : IAppUpdateService
{
    private const string CloudLatestUrl = "https://github.com/hby-software/GravityShift/api/v1/app/latest";
    private const string CloudPingUrl = "https://github.com/hby-software/GravityShift/api/v1/app/ping";
    private const string GitHubReleasesLatestUrl = "https://api.github.com/repos/ByRiasGremory/GravityShift/releases/latest";

    private static readonly Regex Sha256Regex = new(@"\b([a-fA-F0-9]{64})\b", RegexOptions.Compiled);

    private readonly IActivityLogService _log;
    private readonly HttpClient _http;

    public string CurrentVersion { get; }

#if PUBLIC_OSS
    public string UpdateSourceLabel => "GitHub Releases";
#else
    public string UpdateSourceLabel => "GravityShift Cloud";
#endif

    public AppUpdateService(IActivityLogService log)
    {
        _log = log;
        CurrentVersion = ResolveCurrentVersion();

        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
        };
        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        _http.DefaultRequestHeaders.UserAgent.Clear();
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GravityShift", CurrentVersion));
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        try
        {
#if PUBLIC_OSS
            return await CheckGitHubReleaseAsync(ct).ConfigureAwait(false);
#else
            return await CheckCloudReleaseAsync(ct).ConfigureAwait(false);
#endif
        }
        catch (Exception ex)
        {
            _log.Log("Update", $"Güncelleme kontrolü başarısız: {ex.Message}");
            return new UpdateCheckResult(
                Success: false,
                IsUpdateAvailable: false,
                CurrentVersion: CurrentVersion,
                LatestVersion: CurrentVersion,
                DownloadUrl: string.Empty,
                ExpectedSha256: string.Empty,
                ReleaseNotes: string.Empty,
                SourceName: UpdateSourceLabel,
                ErrorMessage: ex.Message);
        }
    }

#if !PUBLIC_OSS
    private async Task<UpdateCheckResult> CheckCloudReleaseAsync(CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, CloudLatestUrl);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var remoteVer = NormalizeVersionString(GetJsonString(root, "version"));
        if (string.IsNullOrWhiteSpace(remoteVer))
            remoteVer = CurrentVersion;

        var downloadUrl = GetJsonString(root, "download_url");
        if (string.IsNullOrWhiteSpace(downloadUrl))
            downloadUrl = GetJsonString(root, "direct_url");

        var sha256 = GetJsonString(root, "sha256").Trim().ToLowerInvariant();
        var notes = GetJsonString(root, "release_notes").Trim();
        var isNewer = IsRemoteVersionNewer(CurrentVersion, remoteVer);

        _log.Log("Update", isNewer
            ? $"Yeni sürüm bulundu: v{remoteVer} (mevcut: v{CurrentVersion})"
            : $"Uygulama güncel: v{CurrentVersion}");

        return new UpdateCheckResult(
            Success: true,
            IsUpdateAvailable: isNewer,
            CurrentVersion: CurrentVersion,
            LatestVersion: remoteVer,
            DownloadUrl: downloadUrl,
            ExpectedSha256: sha256,
            ReleaseNotes: notes,
            SourceName: UpdateSourceLabel);
    }
#endif

#if PUBLIC_OSS
    private async Task<UpdateCheckResult> CheckGitHubReleaseAsync(CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, GitHubReleasesLatestUrl);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var tag = NormalizeVersionString(GetJsonString(root, "tag_name"));
        if (string.IsNullOrWhiteSpace(tag))
            tag = CurrentVersion;

        var notes = GetJsonString(root, "body").Trim();
        var downloadUrl = string.Empty;

        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            string? fallbackExe = null;
            foreach (var asset in assets.EnumerateArray())
            {
                var name = GetJsonString(asset, "name");
                var url = GetJsonString(asset, "browser_download_url");
                if (string.IsNullOrWhiteSpace(url) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                {
                    downloadUrl = url;
                    break;
                }
                fallbackExe ??= url;
            }
            if (string.IsNullOrWhiteSpace(downloadUrl) && !string.IsNullOrWhiteSpace(fallbackExe))
                downloadUrl = fallbackExe;
        }

        // Optional SHA-256 extraction from GitHub release notes
        var sha256 = string.Empty;
        if (!string.IsNullOrWhiteSpace(notes))
        {
            var m = Sha256Regex.Match(notes);
            if (m.Success)
                sha256 = m.Groups[1].Value.ToLowerInvariant();
        }

        var isNewer = IsRemoteVersionNewer(CurrentVersion, tag);

        return new UpdateCheckResult(
            Success: true,
            IsUpdateAvailable: isNewer,
            CurrentVersion: CurrentVersion,
            LatestVersion: tag,
            DownloadUrl: downloadUrl,
            ExpectedSha256: sha256,
            ReleaseNotes: notes,
            SourceName: UpdateSourceLabel);
    }
#endif

    public async Task<string> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(update.DownloadUrl) ||
            !Uri.TryCreate(update.DownloadUrl, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Geçerli bir HTTPS güncelleme paketi bağlantısı bulunamadı.");
        }

        var updateDir = Path.Combine(Path.GetTempPath(), "GravityShiftUpdate");
        Directory.CreateDirectory(updateDir);

        var safeVer = Regex.Replace(update.LatestVersion, @"[^0-9A-Za-z._-]", "");
        if (string.IsNullOrWhiteSpace(safeVer))
            safeVer = "latest";

        var targetPath = Path.Combine(updateDir, $"GravityShift-Setup-{safeVer}.exe");
        var tempPath = targetPath + ".part";

        using var downloadClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        downloadClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GravityShift", CurrentVersion));

        using var resp = await downloadClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength ?? -1L;
        await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            var buffer = new byte[81920];
            long totalRead = 0;
            int read;
            while ((read = await remoteStream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                totalRead += read;
                if (totalBytes > 0)
                {
                    progress?.Report(Math.Clamp(totalRead * 100.0 / totalBytes, 0, 100));
                }
            }
        }

        // Verify SHA-256 if provided by server/release
        var expected = update.ExpectedSha256?.Trim().ToLowerInvariant() ?? string.Empty;
        if (expected.Length == 64 && Sha256Regex.IsMatch(expected))
        {
            await using var verifyStream = File.OpenRead(tempPath);
            var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(verifyStream, ct).ConfigureAwait(false)).ToLowerInvariant();
            if (!string.Equals(actualHash, expected, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(tempPath); } catch { }
                throw new CryptographicException($"SHA-256 doğrulama hatası! Beklenen: {expected[..12]}..., Alınan: {actualHash[..12]}...");
            }
        }

        File.Move(tempPath, targetPath, overwrite: true);
        progress?.Report(100);
        _log.Log("Update", $"Güncelleme paketi indirildi ve doğrulandı: {targetPath}");
        return targetPath;
    }

    public void LaunchSilentInstallerAndExit(string installerPath)
    {
        if (!File.Exists(installerPath))
            throw new FileNotFoundException("Kurulum paketi bulunamadı.", installerPath);

        _log.Log("Update", $"Sessiz kurulum başlatılıyor: {Path.GetFileName(installerPath)}");

        Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
            UseShellExecute = true
        });
    }

    public async Task SendAnonymousInstallPingAsync(CancellationToken ct = default)
    {
#if PUBLIC_OSS
        await Task.CompletedTask;
        return;
#else
        try
        {
            var installHash = ComputeAnonymousInstallHash();
            var payload = JsonSerializer.Serialize(new
            {
                install_id_hash = installHash,
                app_version = CurrentVersion,
                os_version = RuntimeInformation.OSDescription.Trim(),
                channel = "cloud"
            });

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));

            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(CloudPingUrl, content, cts.Token).ConfigureAwait(false);
            // Silently ignore non-2xx so offline startup is never affected
        }
        catch
        {
            // Fire-and-forget telemetry must never disturb user experience
        }
#endif
    }

    private static string ComputeAnonymousInstallHash()
    {
        var rawSeed = string.Empty;
        try
        {
            using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                .OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            rawSeed = key?.GetValue("MachineGuid")?.ToString() ?? string.Empty;
        }
        catch { /* fallback below */ }

        if (string.IsNullOrWhiteSpace(rawSeed))
            rawSeed = $"{Environment.MachineName}|{Environment.UserDomainName}";

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{rawSeed}|gs-anon-telemetry-v1"));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string ResolveCurrentVersion()
    {
        var v = typeof(AppUpdateService).Assembly.GetName().Version;
        if (v is null)
            return "1.0.0";
        return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }

    private static string NormalizeVersionString(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        var s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            s = s[1..];
        var dash = s.IndexOf('-');
        if (dash > 0)
            s = s[..dash];
        return s.Trim();
    }

    private static bool IsRemoteVersionNewer(string currentRaw, string remoteRaw)
    {
        if (!Version.TryParse(NormalizeVersionString(currentRaw), out var current))
            current = new Version(1, 0, 0);
        if (!Version.TryParse(NormalizeVersionString(remoteRaw), out var remote))
            return false;

        var cNorm = new Version(current.Major, current.Minor, Math.Max(0, current.Build), Math.Max(0, current.Revision));
        var rNorm = new Version(remote.Major, remote.Minor, Math.Max(0, remote.Build), Math.Max(0, remote.Revision));
        return rNorm > cNorm;
    }

    private static string GetJsonString(JsonElement el, string propName)
    {
        if (el.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String)
            return prop.GetString() ?? string.Empty;
        return string.Empty;
    }
}
