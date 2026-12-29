using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AntigravityAccountSwitcher.Core.Constants;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Handles read-only live Antigravity Desktop App + Antigravity IDE session detection/capture,
/// native gemini:antigravity-unified credential switching, transactional SQLite state.vscdb injection,
/// timestamped dual backups with auto-rollback, and Safe Dry-Run Sandbox simulation.
/// </summary>
public sealed class AntigravityInjectionService : IInjectionService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions CredentialJsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IActivityLogService _logger;
    private readonly AntigravityIdeStateDbService _ideStateDbService;
    private readonly string _gravityShiftRoot;
    private readonly string _backupsRoot;
    private readonly string _dryRunSandboxRoot;
    private readonly List<InjectionResult> _auditLogs = [];

    public AntigravityInjectionService(
        IActivityLogService logger,
        AntigravityIdeStateDbService? ideStateDbService = null)
    {
        _logger = logger;
        _ideStateDbService = ideStateDbService ?? new AntigravityIdeStateDbService();
        _gravityShiftRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GravityShift");
        _backupsRoot = Path.Combine(_gravityShiftRoot, "Backups");
        _dryRunSandboxRoot = Path.Combine(_gravityShiftRoot, "DryRunSandbox");

        Directory.CreateDirectory(_backupsRoot);
        Directory.CreateDirectory(_dryRunSandboxRoot);
    }

    public string GetBackupsRootPath() => _backupsRoot;

    public string GetDryRunSandboxPath() => _dryRunSandboxRoot;

    public IReadOnlyList<InjectionResult> GetRecentAuditLogs() =>
        _auditLogs.OrderByDescending(x => x.TimestampUtc).Take(50).ToList();

    /// <summary>
    /// Gracefully closes running Antigravity Desktop App / IDE (and companion language_server)
    /// and relaunches them so updated gateway/model settings in ~/.gemini/config/config.json take effect immediately.
    /// </summary>
    public async Task<string> RestartAntigravityForGatewayAsync(AppSettings settings, CancellationToken ct = default)
    {
        var dummyResult = new InjectionResult { TimestampUtc = DateTimeOffset.UtcNow };
        var closeDesktop = settings.TargetMode is SwitchTargetMode.Both or SwitchTargetMode.DesktopAppOnly;
        var closeIde = settings.TargetMode is SwitchTargetMode.Both or SwitchTargetMode.IdeOnly;

        var (wasDesktopRunning, wasIdeRunning) = await CloseTargetedProcessesAsync(
            closeDesktopApp: closeDesktop,
            closeIde: closeIde,
            dummyResult,
            ct);

        var suite = AntigravityPathDetector.DetectSuite();
        var desktopExe = !string.IsNullOrWhiteSpace(settings.AntigravityExecutablePath) && File.Exists(settings.AntigravityExecutablePath)
            ? settings.AntigravityExecutablePath
            : (suite.DesktopExeFound ? suite.DesktopExePath : null);
        var ideExe = !string.IsNullOrWhiteSpace(settings.AntigravityIdeExecutablePath) && File.Exists(settings.AntigravityIdeExecutablePath)
            ? settings.AntigravityIdeExecutablePath
            : (suite.IdeExeFound ? suite.IdeExePath : null);

        var relaunched = new List<string>();
        var anyWasRunning = wasDesktopRunning || wasIdeRunning;

        if (closeDesktop && (wasDesktopRunning || !anyWasRunning) && !string.IsNullOrWhiteSpace(desktopExe) && File.Exists(desktopExe))
        {
            using var _ = Process.Start(new ProcessStartInfo { FileName = desktopExe, UseShellExecute = true });
            relaunched.Add("Antigravity App");
        }

        if (closeIde && wasIdeRunning && !string.IsNullOrWhiteSpace(ideExe) && File.Exists(ideExe))
        {
            using var _ = Process.Start(new ProcessStartInfo { FileName = ideExe, UseShellExecute = true });
            relaunched.Add("Antigravity IDE");
        }

        var summary = relaunched.Count > 0
            ? $"Antigravity yeniden başlatıldı ({string.Join(" + ", relaunched)})."
            : "Antigravity çalışır durumda bulunamadı — yeni ayarlar bir sonraki açılışta geçerli olacak.";

        _logger.Log("GATEWAY", summary);
        return summary;
    }

    public DesktopSessionStatus DetectLiveDesktopSession(string appDataPath) =>
        DetectLiveDesktopSession(new AppSettings { AntigravityAppDataPath = appDataPath });

    public DesktopSessionStatus DetectLiveDesktopSession(AppSettings settings)
    {
        var status = new DesktopSessionStatus
        {
            IsDesktopAppInstalled =
                (!string.IsNullOrWhiteSpace(settings.AntigravityExecutablePath) &&
                 File.Exists(settings.AntigravityExecutablePath) &&
                 !AntigravityPathDetector.IsVsCodeBasedIdeInstall(settings.AntigravityExecutablePath)) ||
                (!string.IsNullOrWhiteSpace(settings.AntigravityAppDataPath) &&
                 Directory.Exists(settings.AntigravityAppDataPath)),

            IsIdeInstalled =
                (!string.IsNullOrWhiteSpace(settings.AntigravityIdeExecutablePath) &&
                 File.Exists(settings.AntigravityIdeExecutablePath)) ||
                (!string.IsNullOrWhiteSpace(settings.AntigravityIdeStateDbPath) &&
                 File.Exists(settings.AntigravityIdeStateDbPath))
        };

        // 1. Read-only process detection split cleanly between Desktop App and VS Code-based IDE
        var desktopProcCount = 0;
        var ideProcCount = 0;

        try
        {
            foreach (var proc in Process.GetProcessesByName("Antigravity"))
            {
                try
                {
                    string? exePath = null;
                    try { exePath = proc.MainModule?.FileName; } catch { /* may lack access */ }

                    if (!string.IsNullOrWhiteSpace(exePath) && AntigravityPathDetector.IsVsCodeBasedIdeInstall(exePath))
                        ideProcCount++;
                    else
                        desktopProcCount++;
                }
                catch { /* ignored */ }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch { /* ignored */ }

        try
        {
            foreach (var proc in Process.GetProcessesByName("Antigravity IDE"))
            {
                ideProcCount++;
                proc.Dispose();
            }
        }
        catch { /* ignored */ }

        status.DesktopAppProcessCount = desktopProcCount;
        status.IdeProcessCount = ideProcCount;
        status.IsIdeRunning = ideProcCount > 0;
        status.RunningProcessCount = desktopProcCount + ideProcCount;
        status.IsAntigravityRunning = desktopProcCount > 0 || ideProcCount > 0;

        // 2. Read-only inspection of Desktop App unified credential & app_storage.json
        try
        {
            var credBytes = ReadWindowsCredential(AntigravityConstants.CredentialTargetName);
            if (credBytes is not null && credBytes.Length > 0)
            {
                status.HasUnifiedCredential = true;
                var utf8 = Encoding.UTF8.GetString(credBytes);
                using var doc = JsonDocument.Parse(utf8);
                var root = doc.RootElement;

                if (root.TryGetProperty("id_token_email", out var emailEl) && emailEl.ValueKind == JsonValueKind.String)
                    status.DesktopActiveEmail = emailEl.GetString()?.Trim();

                if (root.TryGetProperty("writer_id", out var writerEl) && writerEl.ValueKind == JsonValueKind.String)
                    status.WriterId = writerEl.GetString()?.Trim();
            }
        }
        catch { /* read-only inspection */ }

        if (string.IsNullOrWhiteSpace(status.DesktopActiveEmail) &&
            !string.IsNullOrWhiteSpace(settings.AntigravityAppDataPath))
        {
            try
            {
                var storagePath = Path.Combine(settings.AntigravityAppDataPath, "app_storage.json");
                if (File.Exists(storagePath))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(storagePath));
                    if (doc.RootElement.TryGetProperty("agy.onboarding.lastLoginUsername", out var userEl) &&
                        userEl.ValueKind == JsonValueKind.String)
                    {
                        status.DesktopActiveEmail = userEl.GetString()?.Trim();
                    }
                }
            }
            catch { /* read-only inspection */ }
        }

        // 3. Read-only inspection of Antigravity IDE state.vscdb
        if (!string.IsNullOrWhiteSpace(settings.AntigravityIdeStateDbPath))
        {
            status.IdeActiveEmail = _ideStateDbService.TryReadActiveIdeEmail(settings.AntigravityIdeStateDbPath);
        }

        // Backward-compatible primary ActiveEmail prefers Desktop App then falls back to IDE
        status.ActiveEmail = !string.IsNullOrWhiteSpace(status.DesktopActiveEmail)
            ? status.DesktopActiveEmail
            : status.IdeActiveEmail;

        return status;
    }

    public async Task<AccountProfile?> CaptureActiveDesktopAccountAsync(string appDataPath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var credBytes = ReadWindowsCredential(AntigravityConstants.CredentialTargetName);
        if (credBytes is null || credBytes.Length == 0)
            return null;

        try
        {
            var utf8 = Encoding.UTF8.GetString(credBytes);
            using var doc = JsonDocument.Parse(utf8);
            var root = doc.RootElement;

            var email = root.TryGetProperty("id_token_email", out var emailEl) && emailEl.ValueKind == JsonValueKind.String
                ? emailEl.GetString()?.Trim().ToLowerInvariant()
                : null;

            string accessToken = string.Empty;
            string refreshToken = string.Empty;
            DateTimeOffset expiresAt = DateTimeOffset.UtcNow;

            if (root.TryGetProperty("token", out var tokenObj) && tokenObj.ValueKind == JsonValueKind.Object)
            {
                if (tokenObj.TryGetProperty("access_token", out var atEl) && atEl.ValueKind == JsonValueKind.String)
                    accessToken = atEl.GetString() ?? string.Empty;
                if (tokenObj.TryGetProperty("refresh_token", out var rtEl) && rtEl.ValueKind == JsonValueKind.String)
                    refreshToken = rtEl.GetString() ?? string.Empty;
                if (tokenObj.TryGetProperty("expiry", out var expEl) && expEl.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(expEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedExp))
                {
                    expiresAt = parsedExp.ToUniversalTime();
                }
            }

            if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(refreshToken))
                return null;

            var clientId = await OAuthService.InspectAccessTokenClientIdAsync(accessToken, ct);
            var isNative = !string.IsNullOrWhiteSpace(refreshToken) &&
                           !string.IsNullOrWhiteSpace(clientId) &&
                           !string.Equals(clientId, AntigravityConstants.ClientId, StringComparison.OrdinalIgnoreCase);

            var cleanEmail = email ?? $"desktop-{Guid.NewGuid().ToString("N")[..6]}@antigravity.local";
            var profile = new AccountProfile
            {
                Label = cleanEmail.Split('@')[0],
                Email = cleanEmail,
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                TokenExpiresAtUtc = expiresAt,
                LastTokenRefreshAtUtc = DateTimeOffset.UtcNow,
                NativeDesktopRefreshToken = isNative ? refreshToken : null,
                NativeDesktopAccessToken = isNative ? accessToken : null,
                NativeDesktopTokenExpiresAtUtc = isNative ? expiresAt : null,
                Status = AccountStatus.Active
            };

            return profile;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Strictly read-only check of the live Windows Credential Manager entry.
    /// If the user signed into an account natively inside Antigravity desktop (client 884354919052),
    /// saves that native refresh token onto the matching vault profile so future switches preserve it.
    /// </summary>
    public async Task<bool> CaptureNativeDesktopCredentialIfMatchingAsync(
        IReadOnlyList<AccountProfile> allAccounts,
        CancellationToken ct = default)
    {
        if (allAccounts.Count == 0)
            return false;

        var credBytes = ReadWindowsCredential(AntigravityConstants.CredentialTargetName);
        if (credBytes is null || credBytes.Length == 0)
            return false;

        try
        {
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(credBytes));
            var root = doc.RootElement;

            var email = root.TryGetProperty("id_token_email", out var emailEl) && emailEl.ValueKind == JsonValueKind.String
                ? emailEl.GetString()?.Trim()
                : null;
            if (string.IsNullOrWhiteSpace(email))
                return false;

            var matched = allAccounts.FirstOrDefault(a =>
                string.Equals(a.Email, email, StringComparison.OrdinalIgnoreCase));
            if (matched is null)
                return false;

            string accessToken = string.Empty;
            string refreshToken = string.Empty;
            DateTimeOffset? expiresAt = null;

            if (root.TryGetProperty("token", out var tokenObj) && tokenObj.ValueKind == JsonValueKind.Object)
            {
                if (tokenObj.TryGetProperty("access_token", out var atEl) && atEl.ValueKind == JsonValueKind.String)
                    accessToken = atEl.GetString() ?? string.Empty;
                if (tokenObj.TryGetProperty("refresh_token", out var rtEl) && rtEl.ValueKind == JsonValueKind.String)
                    refreshToken = rtEl.GetString() ?? string.Empty;
                if (tokenObj.TryGetProperty("expiry", out var expEl) && expEl.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(expEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedExp))
                {
                    expiresAt = parsedExp.ToUniversalTime();
                }
            }

            if (string.IsNullOrWhiteSpace(refreshToken) ||
                string.Equals(refreshToken, matched.RefreshToken, StringComparison.Ordinal))
            {
                return false;
            }

            var clientId = await OAuthService.InspectAccessTokenClientIdAsync(accessToken, ct);
            if (string.IsNullOrWhiteSpace(clientId) ||
                string.Equals(clientId, AntigravityConstants.ClientId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var changed = !string.Equals(matched.NativeDesktopRefreshToken, refreshToken, StringComparison.Ordinal) ||
                          !string.Equals(matched.NativeDesktopAccessToken, accessToken, StringComparison.Ordinal);

            if (!changed)
                return false;

            matched.NativeDesktopRefreshToken = refreshToken;
            matched.NativeDesktopAccessToken = accessToken;
            matched.NativeDesktopTokenExpiresAtUtc = expiresAt;
            _logger.Log("TOKEN", "Kalıcı Antigravity masaüstü oturumu yakalandı ve kasaya bağlandı.", matched.Email);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Live Desktop Token Keep-Alive &amp; Recovery Bridge:
    /// When Live Mode is enabled:
    /// 1) If gemini:antigravity-unified exists for this account and is managed by GravityShift (or already expired),
    ///    pushes the freshly refreshed access_token (paired with NativeDesktopRefreshToken if available) back into
    ///    Windows Credential Manager so Antigravity never drops to Sign-In.
    /// 2) If allowRestoreIfMissing is true and gemini:antigravity-unified was wiped by Antigravity after a long
    ///    PC shutdown/sleep, restores it for the active account if app_storage.json matches or is empty.
    /// Strict no-op in Dry-Run mode.
    /// </summary>
    public bool SyncRefreshedTokenToLiveDesktopIfManaged(AccountProfile account, AppSettings settings, bool allowRestoreIfMissing = false)
    {
        if (settings.IsDryRunMode)
            return false;

        if (string.IsNullOrWhiteSpace(account.AccessToken) || string.IsNullOrWhiteSpace(account.RefreshToken))
            return false;

        if (account.TokenExpiresAtUtc <= DateTimeOffset.UtcNow.AddMinutes(1))
            return false;

        var credBytes = ReadWindowsCredential(AntigravityConstants.CredentialTargetName);
        if (credBytes is null || credBytes.Length == 0)
        {
            if (!allowRestoreIfMissing)
                return false;

            // Only restore if app_storage.json has no conflicting different user signed in
            var lastUser = TryReadAppStorageLastLoginEmail(settings.AntigravityAppDataPath);
            if (!string.IsNullOrWhiteSpace(lastUser) &&
                !string.Equals(lastUser, account.Email, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                // If Antigravity wiped CredMan, any previously saved NativeDesktopRefreshToken may be dead/revoked.
                // Clear it so we restore with a clean GravityShift-managed token instead of looping on a dead token.
                account.NativeDesktopRefreshToken = null;
                account.NativeDesktopAccessToken = null;
                account.NativeDesktopTokenExpiresAtUtc = null;

                var restoredBlob = BuildBestUnifiedCredentialBytes(account, existingWriterId: null, out _);
                WriteWindowsCredential(
                    AntigravityConstants.CredentialTargetName,
                    AntigravityConstants.CredentialUserName,
                    restoredBlob);
                _logger.Log("TOKEN", "Eksik/silinmiş canlı Antigravity oturumu otomatik geri yüklendi.", account.Email);
                return true;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(credBytes));
            var root = doc.RootElement;

            var liveEmail = root.TryGetProperty("id_token_email", out var emailEl) && emailEl.ValueKind == JsonValueKind.String
                ? emailEl.GetString()?.Trim()
                : null;
            if (!string.Equals(liveEmail, account.Email, StringComparison.OrdinalIgnoreCase))
                return false;

            string liveRefresh = string.Empty;
            string liveAccess = string.Empty;
            DateTimeOffset liveExpiry = DateTimeOffset.MinValue;

            if (root.TryGetProperty("token", out var tokenObj) && tokenObj.ValueKind == JsonValueKind.Object)
            {
                if (tokenObj.TryGetProperty("refresh_token", out var rtEl) && rtEl.ValueKind == JsonValueKind.String)
                    liveRefresh = rtEl.GetString() ?? string.Empty;
                if (tokenObj.TryGetProperty("access_token", out var atEl) && atEl.ValueKind == JsonValueKind.String)
                    liveAccess = atEl.GetString() ?? string.Empty;
                if (tokenObj.TryGetProperty("expiry", out var expEl) && expEl.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(expEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedExp))
                {
                    liveExpiry = parsedExp.ToUniversalTime();
                }
            }

            var isManagedLive = string.Equals(liveRefresh, account.RefreshToken, StringComparison.Ordinal) ||
                                (!string.IsNullOrWhiteSpace(account.NativeDesktopRefreshToken) &&
                                 string.Equals(liveRefresh, account.NativeDesktopRefreshToken, StringComparison.Ordinal) &&
                                 (string.Equals(liveAccess, account.AccessToken, StringComparison.Ordinal) ||
                                  liveExpiry <= DateTimeOffset.UtcNow.AddMinutes(15)));
            var isLiveExpiredOrStale = liveExpiry <= DateTimeOffset.UtcNow.AddMinutes(5);

            // Update if managed by GravityShift, OR if the live token is already expired/stale (<5m left)
            if (!isManagedLive && !isLiveExpiredOrStale)
                return false;

            var needsWrite = isLiveExpiredOrStale ||
                             liveExpiry <= DateTimeOffset.UtcNow.AddMinutes(25) ||
                             !string.Equals(liveAccess, account.AccessToken, StringComparison.Ordinal) ||
                             account.TokenExpiresAtUtc > liveExpiry.AddMinutes(1);
            if (!needsWrite)
                return false;

            // Fresh writer_id signals Antigravity to reload the refreshed access_token seamlessly
            var updatedBlob = BuildBestUnifiedCredentialBytes(account, existingWriterId: null, out _);
            WriteWindowsCredential(
                AntigravityConstants.CredentialTargetName,
                AntigravityConstants.CredentialUserName,
                updatedBlob);

            _logger.Log("TOKEN", "Canlı Antigravity oturum token'ı arka planda tazelendi.", account.Email);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? TryReadAppStorageLastLoginEmail(string? appDataPath)
    {
        if (string.IsNullOrWhiteSpace(appDataPath))
            return null;

        try
        {
            var storagePath = Path.Combine(appDataPath, "app_storage.json");
            if (!File.Exists(storagePath))
                return null;

            using var doc = JsonDocument.Parse(File.ReadAllText(storagePath));
            if (doc.RootElement.TryGetProperty("agy.onboarding.lastLoginUsername", out var userEl) &&
                userEl.ValueKind == JsonValueKind.String)
            {
                return userEl.GetString()?.Trim();
            }
        }
        catch { /* read-only */ }

        return null;
    }

    public IReadOnlyList<BackupEntry> ListBackups()
    {
        if (!Directory.Exists(_backupsRoot))
            return [];

        var list = new List<BackupEntry>();
        foreach (var dir in Directory.GetDirectories(_backupsRoot))
        {
            var info = new DirectoryInfo(dir);
            var files = info.GetFiles("*", SearchOption.AllDirectories);
            list.Add(new BackupEntry
            {
                Name = info.Name,
                FullPath = info.FullName,
                IsDryRun = info.Name.StartsWith("DryRun_", StringComparison.OrdinalIgnoreCase),
                CreatedAtUtc = info.CreationTimeUtc,
                FileCount = files.Length,
                TotalBytes = files.Sum(f => f.Length)
            });
        }

        return list.OrderByDescending(b => b.CreatedAtUtc).ToList();
    }

    public async Task<InjectionResult> ActivateAccountAsync(
        AccountProfile targetAccount,
        IReadOnlyList<AccountProfile> allAccounts,
        AppSettings settings,
        CancellationToken ct = default)
    {
        var result = new InjectionResult
        {
            AccountId = targetAccount.Id,
            AccountLabel = targetAccount.Label,
            AccountEmail = targetAccount.Email,
            IsDryRun = settings.IsDryRunMode,
            TimestampUtc = DateTimeOffset.UtcNow
        };

        try
        {
            var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmss");
            var safeEmail = SanitizeFileName(targetAccount.Email);
            var prefix = settings.IsDryRunMode ? "DryRun" : "Live";
            var backupDir = Path.Combine(_backupsRoot, $"{prefix}_{timestamp}_{safeEmail}");
            Directory.CreateDirectory(backupDir);
            result.BackupDirectoryPath = backupDir;

            if (settings.IsDryRunMode)
            {
                await ExecuteDryRunInjectionAsync(targetAccount, settings, backupDir, result, ct);
            }
            else
            {
                await ExecuteLiveInjectionAsync(targetAccount, allAccounts, settings, backupDir, result, ct);
            }

            foreach (var acc in allAccounts)
            {
                if (acc.Id == targetAccount.Id)
                {
                    acc.Status = AccountStatus.Active;
                    acc.LastInjectedAtUtc = DateTimeOffset.UtcNow;
                }
                else if (acc.Status == AccountStatus.Active)
                {
                    acc.Status = AccountStatus.Standby;
                }
            }

            result.Success = true;
            _logger.Log(
                "SWITCH",
                settings.IsDryRunMode
                    ? $"Güvenli Test (Dry-Run) hesap geçişi tamamlandı ({settings.TargetMode})."
                    : $"Canlı Antigravity hesap geçişi tamamlandı ({settings.TargetMode}).",
                targetAccount.Email,
                $"Yedek: {Path.GetFileName(backupDir)}");
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            result.StepsLog.Add($"[ERROR] {ex.Message}");
            _logger.Log("ERROR", "Hesap geçişi sırasında hata oluştu.", targetAccount.Email, ex.Message);
        }

        _auditLogs.Add(result);
        return result;
    }

    private async Task ExecuteDryRunInjectionAsync(
        AccountProfile targetAccount,
        AppSettings settings,
        string backupDir,
        InjectionResult result,
        CancellationToken ct)
    {
        var sandboxActive = Path.Combine(_dryRunSandboxRoot, "ActiveSession");
        var sandboxDesktop = Path.Combine(sandboxActive, "DesktopApp");
        var sandboxIde = Path.Combine(sandboxActive, "Ide");
        Directory.CreateDirectory(sandboxDesktop);
        Directory.CreateDirectory(sandboxIde);
        result.TargetDirectoryPath = sandboxActive;

        var simDesktop = settings.TargetMode is SwitchTargetMode.Both or SwitchTargetMode.DesktopAppOnly;
        var simIde = settings.TargetMode is SwitchTargetMode.Both or SwitchTargetMode.IdeOnly;

        result.StepsLog.Add($"Güvenli Test Modu aktif (Hedef: {settings.TargetMode}) — çalışan Antigravity / IDE süreçlerine ve canlı %APPDATA% dosyalarına dokunulmadı.");

        // 1. Snapshot existing sandbox state into timestamped backup subfolders
        var backupDesktop = Path.Combine(backupDir, "DesktopApp");
        var backupIde = Path.Combine(backupDir, "Ide");
        Directory.CreateDirectory(backupDesktop);
        Directory.CreateDirectory(backupIde);

        CopyDirectoryFiles(sandboxDesktop, backupDesktop);
        CopyDirectoryFiles(sandboxIde, backupIde);
        result.StepsLog.Add($"Zaman damgalı sandbox yedeği oluşturuldu: {Path.GetFileName(backupDir)}");

        var (effectiveAccessToken, effectiveRefreshToken, effectiveExpiryUtc) = ResolveEffectiveCredentials(
            targetAccount,
            allowDryRunFallback: true);

        // 2. Simulate Desktop App injection in DryRunSandbox\ActiveSession\DesktopApp\
        if (simDesktop)
        {
            var sandboxAppStorage = Path.Combine(sandboxDesktop, "app_storage.json");
            if (!File.Exists(sandboxAppStorage))
            {
                var liveAppStorage = Path.Combine(settings.AntigravityAppDataPath, "app_storage.json");
                if (File.Exists(liveAppStorage))
                {
                    var liveText = await File.ReadAllTextAsync(liveAppStorage, ct);
                    await File.WriteAllTextAsync(sandboxAppStorage, liveText, Utf8NoBom, ct);
                    result.StepsLog.Add("Test DesktopApp\\app_storage.json salt-okunur kopyadan hazırlandı.");
                }
                else
                {
                    await File.WriteAllTextAsync(sandboxAppStorage, "{}", Utf8NoBom, ct);
                }
            }

            await PatchAppStorageUsernameAsync(sandboxAppStorage, targetAccount.Email, ct);
            result.StepsLog.Add($"Test DesktopApp\\app_storage.json (atomik BOM-free) güncellendi → {targetAccount.Email}");

            var scopeValue = string.IsNullOrWhiteSpace(targetAccount.CredentialScopeId)
                ? $"gs_{targetAccount.Id.ToString("N")[..14]}"
                : targetAccount.CredentialScopeId;
            await File.WriteAllTextAsync(Path.Combine(sandboxDesktop, "credential-user-scope"), scopeValue, Utf8NoBom, ct);

            // Read existing writer_id read-only from live credential so dry-run mirrors real format accurately
            var liveSession = DetectLiveDesktopSession(settings);
            var unifiedBytes = BuildUnifiedCredentialBytes(targetAccount, liveSession.WriterId);
            var protectedBlob = ProtectedData.Protect(unifiedBytes, null, DataProtectionScope.CurrentUser);
            await File.WriteAllBytesAsync(Path.Combine(sandboxDesktop, "gemini_antigravity_unified.dpapi"), protectedBlob, ct);

            var redactedPreview = JsonSerializer.Serialize(new
            {
                target = AntigravityConstants.CredentialTargetName,
                userName = AntigravityConstants.CredentialUserName,
                id_token_email = targetAccount.Email,
                auth_method = "consumer",
                unified = true,
                expiry = effectiveExpiryUtc.ToLocalTime().ToString("O"),
                has_access_token = !string.IsNullOrWhiteSpace(effectiveAccessToken),
                has_refresh_token = !string.IsNullOrWhiteSpace(effectiveRefreshToken),
                writer_id = liveSession.WriterId ?? "(generated)"
            }, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(Path.Combine(sandboxDesktop, "gemini_antigravity_unified.preview.json"), redactedPreview, Utf8NoBom, ct);

            result.StepsLog.Add($"Desktop App '{AntigravityConstants.CredentialTargetName}' şifreli test paketi simüle edildi.");
        }

        // 3. Simulate Antigravity IDE SQLite state.vscdb injection using the REAL AntigravityIdeStateDbService!
        if (simIde)
        {
            var sandboxStateDb = Path.Combine(sandboxIde, "state.vscdb");
            await _ideStateDbService.EnsureSandboxStateDbExistsAsync(sandboxStateDb, ct);

            var prevSandboxEmail = _ideStateDbService.TryReadActiveIdeEmail(sandboxStateDb);
            var isAccountChanged = string.IsNullOrWhiteSpace(prevSandboxEmail) ||
                                   !string.Equals(prevSandboxEmail, targetAccount.Email.Trim(), StringComparison.OrdinalIgnoreCase);

            await _ideStateDbService.InjectAccountToStateDbAsync(
                sandboxStateDb,
                targetAccount,
                effectiveAccessToken,
                effectiveRefreshToken,
                effectiveExpiryUtc,
                isAccountChanged,
                ct);

            var verifiedEmail = _ideStateDbService.TryReadActiveIdeEmail(sandboxStateDb);
            var schemaOk = _ideStateDbService.ValidateItemTableSchema(sandboxStateDb);

            var idePreview = JsonSerializer.Serialize(new
            {
                sandbox_state_db = sandboxStateDb,
                schema_valid = schemaOk,
                verified_email = verifiedEmail,
                expected_email = targetAccount.Email.Trim(),
                email_verified = string.Equals(verifiedEmail, targetAccount.Email.Trim(), StringComparison.OrdinalIgnoreCase),
                is_account_changed = isAccountChanged,
                token_expiry_utc = effectiveExpiryUtc.ToUniversalTime().ToString("O"),
                keys_written = new[]
                {
                    AntigravityIdeStateDbService.KeyUssOAuthToken,
                    AntigravityIdeStateDbService.KeyAuthStatus,
                    AntigravityIdeStateDbService.KeyOnboarding
                },
                timestamp_utc = DateTimeOffset.UtcNow.ToString("O")
            }, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(Path.Combine(sandboxIde, "ide_state.preview.json"), idePreview, Utf8NoBom, ct);

            result.StepsLog.Add($"IDE sandbox state.vscdb gerçek SQLite motoruyla güncellendi ve doğrulandı → {verifiedEmail ?? "(okunamadı)"}");
        }
    }

    private async Task ExecuteLiveInjectionAsync(
        AccountProfile targetAccount,
        IReadOnlyList<AccountProfile> allAccounts,
        AppSettings settings,
        string backupDir,
        InjectionResult result,
        CancellationToken ct)
    {
        // -------------------------------------------------------------------
        // 0. PRE-FLIGHT GUARD (STRICTLY BEFORE CLOSING ANY RUNNING PROCESS!)
        // -------------------------------------------------------------------
        var liveAppData = settings.AntigravityAppDataPath;
        var liveIdeStateDb = settings.AntigravityIdeStateDbPath;
        var desktopAvailable = !string.IsNullOrWhiteSpace(liveAppData) && Directory.Exists(liveAppData);
        var ideAvailable = !string.IsNullOrWhiteSpace(liveIdeStateDb) && File.Exists(liveIdeStateDb);

        bool applyDesktopApp;
        bool applyIde;

        switch (settings.TargetMode)
        {
            case SwitchTargetMode.DesktopAppOnly:
                if (!desktopAvailable)
                    throw new DirectoryNotFoundException($"Antigravity Desktop AppData klasörü bulunamadı: {liveAppData}");
                applyDesktopApp = true;
                applyIde = false;
                break;

            case SwitchTargetMode.IdeOnly:
                if (!ideAvailable)
                    throw new FileNotFoundException($"Antigravity IDE state.vscdb dosyası bulunamadı: {liveIdeStateDb}", liveIdeStateDb);
                applyDesktopApp = false;
                applyIde = true;
                break;

            default: // SwitchTargetMode.Both
                applyDesktopApp = desktopAvailable;
                applyIde = ideAvailable;
                if (!applyDesktopApp && !applyIde)
                {
                    throw new DirectoryNotFoundException(
                        $"Ne Antigravity Desktop App ({liveAppData}) ne de Antigravity IDE ({liveIdeStateDb}) kurulumu bulunamadı.");
                }
                break;
        }

        result.TargetDirectoryPath = applyDesktopApp ? liveAppData : (Path.GetDirectoryName(liveIdeStateDb) ?? liveIdeStateDb);
        result.StepsLog.Add($"Hedef modu: {settings.TargetMode} (DesktopApp: {(applyDesktopApp ? "Aktif" : "Atlandı")}, IDE: {(applyIde ? "Aktif" : "Atlandı")})");

        // Pre-flight token safety guard: never inject empty/expired token (avoids Sign-In screen drop)
        var canUseFreshNative = targetAccount.HasFreshNativeDesktopCredential;
        var canUseManaged = !string.IsNullOrWhiteSpace(targetAccount.AccessToken) &&
                            !string.IsNullOrWhiteSpace(targetAccount.RefreshToken) &&
                            targetAccount.TokenExpiresAtUtc > DateTimeOffset.UtcNow.AddMinutes(1);

        if (!canUseFreshNative && !canUseManaged)
        {
            throw new InvalidOperationException(
                $"Geçerli ve taze erişim token'ı olmadığı için geçiş iptal edildi ({targetAccount.Email}). " +
                "Antigravity'de giriş ekranına düşmemek için lütfen bu hesapta 'Yeniden Giriş (Re-Auth)' yapın.");
        }

        // Antigravity v2.42+ requires the 'https://www.googleapis.com/auth/aicode' scope for consumer unified auth.
        if (!canUseFreshNative)
        {
            var hasAiCode = await OAuthService.InspectAccessTokenHasAiCodeScopeAsync(targetAccount.AccessToken, ct);
            if (!hasAiCode)
            {
                throw new InvalidOperationException(
                    $"Bu hesabın token'ında Antigravity masaüstü yetkisi (aicode) eksik ({targetAccount.Email}). " +
                    "'Google ile girin' ekranına düşmemek için geçiş durduruldu — lütfen bu hesapta bir kez 'Yeniden Giriş (Re-Auth)' yapın.");
            }
        }

        // Verify IDE state.vscdb ItemTable schema BEFORE closing any process
        if (applyIde && !_ideStateDbService.ValidateItemTableSchema(liveIdeStateDb))
        {
            throw new InvalidOperationException(
                $"Antigravity IDE veritabanı geçerli bir ItemTable şeması içermiyor veya okunamıyor: {liveIdeStateDb}");
        }

        var (effectiveAccessToken, effectiveRefreshToken, effectiveExpiryUtc) = ResolveEffectiveCredentials(
            targetAccount,
            allowDryRunFallback: false);

        // -------------------------------------------------------------------
        // 1. GRACEFUL SHUTDOWN (ONLY TARGETED PROCESSES!)
        // -------------------------------------------------------------------
        var (wasDesktopAppRunning, wasIdeRunning) = await CloseTargetedProcessesAsync(
            closeDesktopApp: applyDesktopApp,
            closeIde: applyIde,
            result,
            ct);

        // -------------------------------------------------------------------
        // 2. DUAL TIMESTAMPED BACKUP (DesktopApp\ + Ide\)
        // -------------------------------------------------------------------
        var desktopBackupDir = Path.Combine(backupDir, "DesktopApp");
        var ideBackupDir = Path.Combine(backupDir, "Ide");
        Directory.CreateDirectory(desktopBackupDir);
        if (applyIde)
            Directory.CreateDirectory(ideBackupDir);

        var liveStoragePath = Path.Combine(liveAppData, "app_storage.json");
        var liveScopePath = Path.Combine(liveAppData, "credential-user-scope");

        if (applyDesktopApp)
        {
            if (File.Exists(liveStoragePath))
                File.Copy(liveStoragePath, Path.Combine(desktopBackupDir, "app_storage.json"), overwrite: true);

            if (File.Exists(liveScopePath))
                File.Copy(liveScopePath, Path.Combine(desktopBackupDir, "credential-user-scope"), overwrite: true);

            var geminiStatePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".gemini",
                "antigravity",
                "antigravity_state.pbtxt");
            if (File.Exists(geminiStatePath))
                File.Copy(geminiStatePath, Path.Combine(desktopBackupDir, "antigravity_state.pbtxt"), overwrite: true);
        }

        string? existingWriterId = null;
        string? existingDesktopEmail = null;
        var existingCred = ReadWindowsCredential(AntigravityConstants.CredentialTargetName);
        if (existingCred is not null && existingCred.Length > 0)
        {
            var protectedBackup = ProtectedData.Protect(existingCred, null, DataProtectionScope.CurrentUser);
            await File.WriteAllBytesAsync(Path.Combine(desktopBackupDir, "gemini_antigravity_unified.dpapi.bak"), protectedBackup, ct);

            try
            {
                using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(existingCred));
                var root = doc.RootElement;
                if (root.TryGetProperty("writer_id", out var wEl) && wEl.ValueKind == JsonValueKind.String)
                    existingWriterId = wEl.GetString();
                if (root.TryGetProperty("id_token_email", out var eEl) && eEl.ValueKind == JsonValueKind.String)
                    existingDesktopEmail = eEl.GetString();

                // Preserve outgoing account's native desktop credential so switching back never expires
                if (!string.IsNullOrWhiteSpace(existingDesktopEmail) &&
                    root.TryGetProperty("token", out var tokObj) &&
                    tokObj.ValueKind == JsonValueKind.Object)
                {
                    var prevAcc = allAccounts.FirstOrDefault(a =>
                        string.Equals(a.Email, existingDesktopEmail, StringComparison.OrdinalIgnoreCase));
                    var prevRt = tokObj.TryGetProperty("refresh_token", out var prt) ? prt.GetString() : null;
                    var prevAt = tokObj.TryGetProperty("access_token", out var pat) ? pat.GetString() : null;
                    DateTimeOffset? prevExp = null;
                    if (tokObj.TryGetProperty("expiry", out var pexp) &&
                        pexp.ValueKind == JsonValueKind.String &&
                        DateTimeOffset.TryParse(pexp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedExp))
                    {
                        prevExp = parsedExp.ToUniversalTime();
                    }

                    if (prevAcc is not null &&
                        !string.IsNullOrWhiteSpace(prevRt) &&
                        !string.IsNullOrWhiteSpace(prevAt) &&
                        !string.Equals(prevRt, prevAcc.RefreshToken, StringComparison.Ordinal))
                    {
                        var prevClientId = await OAuthService.InspectAccessTokenClientIdAsync(prevAt, ct);
                        if (!string.IsNullOrWhiteSpace(prevClientId) &&
                            !string.Equals(prevClientId, AntigravityConstants.ClientId, StringComparison.OrdinalIgnoreCase))
                        {
                            prevAcc.NativeDesktopRefreshToken = prevRt;
                            prevAcc.NativeDesktopAccessToken = prevAt;
                            prevAcc.NativeDesktopTokenExpiresAtUtc = prevExp;
                            result.StepsLog.Add($"Önceki hesabın kalıcı masaüstü oturumu kasaya kaydedildi ({prevAcc.Email}).");
                        }
                    }
                }
            }
            catch { /* keep null to generate fresh writer_id */ }
        }

        string? existingIdeEmail = null;
        if (applyIde)
        {
            existingIdeEmail = _ideStateDbService.TryReadActiveIdeEmail(liveIdeStateDb);
            BackupIdeSqliteFiles(liveIdeStateDb, ideBackupDir);
            result.StepsLog.Add("IDE state.vscdb (+ WAL/SHM) yedeği alındı.");
        }

        var outgoingEmail = !string.IsNullOrWhiteSpace(existingDesktopEmail) ? existingDesktopEmail : existingIdeEmail;
        var isAccountChanged = string.IsNullOrWhiteSpace(outgoingEmail) ||
                               !string.Equals(outgoingEmail.Trim(), targetAccount.Email.Trim(), StringComparison.OrdinalIgnoreCase);

        result.StepsLog.Add($"Tam yedek alındı: {Path.GetFileName(backupDir)}");

        // -------------------------------------------------------------------
        // 3. DUAL INJECTION + AUTO-ROLLBACK FOR IDE SQLITE
        // -------------------------------------------------------------------
        if (applyDesktopApp)
        {
            await PatchAppStorageUsernameAsync(liveStoragePath, targetAccount.Email, ct);
            result.StepsLog.Add($"app_storage.json (atomik BOM-free) kullanıcı adı güncellendi → {targetAccount.Email}");

            if (isAccountChanged && File.Exists(liveScopePath))
            {
                try
                {
                    File.Delete(liveScopePath);
                    result.StepsLog.Add("Farklı hesaba geçildi: eski credential-user-scope temizlendi.");
                }
                catch { /* non-fatal */ }
            }
        }

        // Keep Windows Credential Manager target 'gemini:antigravity-unified' synced when Desktop App is targeted
        // (or when Desktop App is not installed and we're writing the shared unified credential).
        var wroteUnifiedCred = false;
        if (applyDesktopApp || !desktopAvailable)
        {
            var blobToWrite = BuildBestUnifiedCredentialBytes(targetAccount, existingWriterId: null, out var credentialModeNote);
            result.StepsLog.Add(credentialModeNote);

            WriteWindowsCredential(
                AntigravityConstants.CredentialTargetName,
                AntigravityConstants.CredentialUserName,
                blobToWrite);

            // Post-write exact byte verification: confirm Windows Credential Manager persisted our exact payload
            var verifiedBytes = ReadWindowsCredential(AntigravityConstants.CredentialTargetName);
            if (verifiedBytes is null || !verifiedBytes.AsSpan().SequenceEqual(blobToWrite))
            {
                throw new InvalidOperationException(
                    $"Windows Credential Manager '{AntigravityConstants.CredentialTargetName}' yazma doğrulaması başarısız oldu.");
            }
            wroteUnifiedCred = true;
            result.StepsLog.Add($"Windows Credential Manager '{AntigravityConstants.CredentialTargetName}' güncellendi ve doğrulandı.");
        }

        if (applyIde)
        {
            var isIdeAccountChanged = string.IsNullOrWhiteSpace(existingIdeEmail) ||
                                      !string.Equals(existingIdeEmail.Trim(), targetAccount.Email.Trim(), StringComparison.OrdinalIgnoreCase);
            try
            {
                await _ideStateDbService.InjectAccountToStateDbAsync(
                    liveIdeStateDb,
                    targetAccount,
                    effectiveAccessToken,
                    effectiveRefreshToken,
                    effectiveExpiryUtc,
                    isIdeAccountChanged,
                    ct);

                result.StepsLog.Add($"Antigravity IDE state.vscdb güncellendi → {targetAccount.Email}");
            }
            catch (Exception ex)
            {
                result.StepsLog.Add($"[ROLLBACK] IDE state.vscdb yazma hatası ({ex.Message}) — yedekten geri yükleniyor...");
                RestoreIdeSqliteFilesFromBackup(liveIdeStateDb, ideBackupDir);
                if (wroteUnifiedCred && existingCred is not null && existingCred.Length > 0)
                {
                    try
                    {
                        WriteWindowsCredential(
                            AntigravityConstants.CredentialTargetName,
                            AntigravityConstants.CredentialUserName,
                            existingCred);
                        result.StepsLog.Add("[ROLLBACK] Windows Credential Manager eski oturuma geri yüklendi.");
                    }
                    catch { /* best-effort rollback */ }
                }
                result.StepsLog.Add("[ROLLBACK] IDE state.vscdb (+ WAL/SHM) başarıyla geri yüklendi.");
                throw;
            }
        }

        // -------------------------------------------------------------------
        // 4. SMART AUTO-RELAUNCH
        // -------------------------------------------------------------------
        if (settings.AutoRelaunchAntigravity)
        {
            var suite = AntigravityPathDetector.DetectSuite();
            var desktopExe = !string.IsNullOrWhiteSpace(settings.AntigravityExecutablePath) && File.Exists(settings.AntigravityExecutablePath)
                ? settings.AntigravityExecutablePath
                : (suite.DesktopExeFound ? suite.DesktopExePath : null);
            var ideExe = !string.IsNullOrWhiteSpace(settings.AntigravityIdeExecutablePath) && File.Exists(settings.AntigravityIdeExecutablePath)
                ? settings.AntigravityIdeExecutablePath
                : (suite.IdeExeFound ? suite.IdeExePath : null);

            var anyTargetedWasRunning = (applyDesktopApp && wasDesktopAppRunning) || (applyIde && wasIdeRunning);

            var launchDesktop = applyDesktopApp && (anyTargetedWasRunning ? wasDesktopAppRunning : !string.IsNullOrWhiteSpace(desktopExe));
            var launchIde = applyIde && (anyTargetedWasRunning ? wasIdeRunning : !string.IsNullOrWhiteSpace(ideExe));

            if (launchDesktop)
            {
                if (!string.IsNullOrWhiteSpace(desktopExe) && File.Exists(desktopExe))
                {
                    using var _ = Process.Start(new ProcessStartInfo { FileName = desktopExe, UseShellExecute = true });
                    result.StepsLog.Add($"Antigravity Desktop App yeniden başlatıldı: {desktopExe}");
                }
                else
                {
                    result.StepsLog.Add("Uyarı: Antigravity.exe bulunamadı; lütfen Ayarlar'dan yolu kontrol edin.");
                }
            }

            if (launchIde)
            {
                if (!string.IsNullOrWhiteSpace(ideExe) && File.Exists(ideExe))
                {
                    using var _ = Process.Start(new ProcessStartInfo { FileName = ideExe, UseShellExecute = true });
                    result.StepsLog.Add($"Antigravity IDE yeniden başlatıldı: {ideExe}");
                }
                else
                {
                    result.StepsLog.Add("Uyarı: Antigravity IDE.exe bulunamadı; lütfen Ayarlar'dan yolu kontrol edin.");
                }
            }
        }
        else
        {
            result.StepsLog.Add("Otomatik yeniden başlatma kapalı — yeni hesapla devam etmek için Antigravity uygulamasını açın.");
        }
    }

    private static (string AccessToken, string RefreshToken, DateTimeOffset ExpiryUtc) ResolveEffectiveCredentials(
        AccountProfile account,
        bool allowDryRunFallback)
    {
        // IDE state.vscdb uses client 1071006060591, so prefer GravityShift's managed OAuth token whenever fresh
        var hasFreshManaged = !string.IsNullOrWhiteSpace(account.AccessToken) &&
                              !string.IsNullOrWhiteSpace(account.RefreshToken) &&
                              !string.Equals(account.RefreshToken, account.NativeDesktopRefreshToken, StringComparison.Ordinal) &&
                              account.TokenExpiresAtUtc > DateTimeOffset.UtcNow.AddMinutes(5);

        if (hasFreshManaged)
        {
            return (account.AccessToken, account.RefreshToken, account.TokenExpiresAtUtc.ToUniversalTime());
        }

        if (account.HasFreshNativeDesktopCredential)
        {
            return (
                account.NativeDesktopAccessToken!,
                account.NativeDesktopRefreshToken!,
                account.NativeDesktopTokenExpiresAtUtc!.Value.ToUniversalTime());
        }

        var access = account.AccessToken;
        var refresh = account.RefreshToken;
        var expiry = account.TokenExpiresAtUtc > DateTimeOffset.MinValue
            ? account.TokenExpiresAtUtc.ToUniversalTime()
            : DateTimeOffset.UtcNow.AddMinutes(55);

        if (allowDryRunFallback && string.IsNullOrWhiteSpace(access))
            access = $"dryrun-access-{account.Id:N}";

        if (allowDryRunFallback && string.IsNullOrWhiteSpace(refresh))
            refresh = $"dryrun-refresh-{account.Id:N}";

        return (access, refresh, expiry);
    }

    private static async Task<(bool WasDesktopRunning, bool WasIdeRunning)> CloseTargetedProcessesAsync(
        bool closeDesktopApp,
        bool closeIde,
        InjectionResult result,
        CancellationToken ct)
    {
        var desktopPids = new List<int>();
        var idePids = new List<int>();

        foreach (var proc in Process.GetProcessesByName("Antigravity"))
        {
            try
            {
                string? exePath = null;
                try { exePath = proc.MainModule?.FileName; } catch { /* ignore */ }
                if (!string.IsNullOrWhiteSpace(exePath) && AntigravityPathDetector.IsVsCodeBasedIdeInstall(exePath))
                    idePids.Add(proc.Id);
                else
                    desktopPids.Add(proc.Id);
            }
            catch { /* ignore */ }
            finally { proc.Dispose(); }
        }

        foreach (var proc in Process.GetProcessesByName("Antigravity IDE"))
        {
            try { idePids.Add(proc.Id); }
            catch { /* ignore */ }
            finally { proc.Dispose(); }
        }

        var wasDesktopRunning = desktopPids.Count > 0;
        var wasIdeRunning = idePids.Count > 0;

        var targetPids = new HashSet<int>();
        if (closeDesktopApp)
            targetPids.UnionWith(desktopPids);
        if (closeIde)
            targetPids.UnionWith(idePids);

        if (targetPids.Count > 0)
        {
            result.StepsLog.Add($"Hedeflenen {targetPids.Count} Antigravity süreci nazikçe kapatılıyor...");
            foreach (var pid in targetPids)
            {
                try
                {
                    using var proc = Process.GetProcessById(pid);
                    if (!proc.HasExited)
                        proc.CloseMainWindow();
                }
                catch { /* already exited */ }
            }

            // Poll up to 2.5s for graceful close instead of unconditionally blocking
            for (var wait = 0; wait < 16; wait++)
            {
                var anyRunning = false;
                foreach (var pid in targetPids)
                {
                    try
                    {
                        using var proc = Process.GetProcessById(pid);
                        if (!proc.HasExited) { anyRunning = true; break; }
                    }
                    catch { /* exited */ }
                }
                if (!anyRunning) break;
                await Task.Delay(150, ct);
            }

            foreach (var pid in targetPids)
            {
                try
                {
                    using var proc = Process.GetProcessById(pid);
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                        await proc.WaitForExitAsync(ct);
                    }
                }
                catch { /* already exited */ }
            }

            await Task.Delay(500, ct);
            result.StepsLog.Add("Hedeflenen Antigravity süreçleri kapatıldı.");
        }
        else
        {
            result.StepsLog.Add("Hedeflenen çalışan Antigravity / IDE süreci bulunamadı.");
        }

        // Close ONLY targeted companion language_server processes (Desktop App vs IDE) so untargeted app stays live
        var closedLangServers = 0;
        foreach (var lsName in new[] { "language_server", "language_server_windows_x64" })
        {
            foreach (var ls in Process.GetProcessesByName(lsName))
            {
                try
                {
                    string? exePath = null;
                    try { exePath = ls.MainModule?.FileName; } catch { /* ignore */ }
                    if (!string.IsNullOrWhiteSpace(exePath) &&
                        exePath.Contains("antigravity", StringComparison.OrdinalIgnoreCase) &&
                        !ls.HasExited)
                    {
                        var isIdeLs = AntigravityPathDetector.IsVsCodeBasedIdeInstall(exePath) ||
                                      exePath.Contains(@"\extensions\", StringComparison.OrdinalIgnoreCase);
                        if ((isIdeLs && !closeIde) || (!isIdeLs && !closeDesktopApp))
                            continue;

                        ls.Kill(entireProcessTree: true);
                        await ls.WaitForExitAsync(ct);
                        closedLangServers++;
                    }
                }
                catch { /* ignored */ }
                finally
                {
                    ls.Dispose();
                }
            }
        }

        if (closedLangServers > 0)
            result.StepsLog.Add($"Antigravity yardımcı süreçleri (language_server × {closedLangServers}) kapatıldı.");

        // Poll up to 4s until all targeted Antigravity / language_server processes have fully exited
        // so no late-exiting process can overwrite our freshly written credential or app_storage.json
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var anyStillAlive = false;
            foreach (var pid in targetPids)
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    if (!p.HasExited)
                    {
                        anyStillAlive = true;
                        break;
                    }
                }
                catch { /* exited */ }
            }

            if (!anyStillAlive)
                break;

            await Task.Delay(200, ct);
        }

        await Task.Delay(400, ct);
        return (wasDesktopRunning, wasIdeRunning);
    }

    private static void BackupIdeSqliteFiles(string stateDbPath, string ideBackupDir)
    {
        Directory.CreateDirectory(ideBackupDir);
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var src = stateDbPath + suffix;
            if (File.Exists(src))
            {
                var dst = Path.Combine(ideBackupDir, Path.GetFileName(src));
                File.Copy(src, dst, overwrite: true);
            }
        }
    }

    private static void RestoreIdeSqliteFilesFromBackup(string stateDbPath, string ideBackupDir)
    {
        var baseName = Path.GetFileName(stateDbPath);
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var dst = stateDbPath + suffix;
            var src = Path.Combine(ideBackupDir, baseName + suffix);
            if (File.Exists(src))
            {
                File.Copy(src, dst, overwrite: true);
            }
            else if (!string.IsNullOrEmpty(suffix) && File.Exists(dst))
            {
                try { File.Delete(dst); } catch { /* best-effort cleanup */ }
            }
        }
    }

    private static void CopyDirectoryFiles(string sourceDir, string destinationDir)
    {
        if (!Directory.Exists(sourceDir))
            return;

        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        }
    }

    /// <summary>
    /// Chooses the strongest unified credential payload for Antigravity Desktop App:
    /// 1) Fresh Native Desktop token (client 884354919052) -> instant login + infinite self-refresh.
    /// 2) Hybrid (fresh GravityShift access_token + saved NativeDesktopRefreshToken 884354919052) ->
    ///    instant login NOW + Antigravity natively self-refreshes across PC shutdowns/sleep!
    /// 3) Managed GravityShift OAuth token -> instant login + kept alive by startup/wake/background bridge.
    /// </summary>
    private static byte[] BuildBestUnifiedCredentialBytes(
        AccountProfile account,
        string? existingWriterId,
        out string modeDescription)
    {
        if (account.HasFreshNativeDesktopCredential)
        {
            modeDescription = "Kalıcı yerel Antigravity oturumu (taze Native Client token) enjekte edildi.";
            return BuildNativeUnifiedCredentialBytes(account, existingWriterId);
        }

        if (account.HasNativeDesktopCredential &&
            !string.IsNullOrWhiteSpace(account.AccessToken) &&
            account.TokenExpiresAtUtc > DateTimeOffset.UtcNow.AddMinutes(1))
        {
            var writerId = !string.IsNullOrWhiteSpace(existingWriterId)
                ? existingWriterId
                : Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

            var expiry = account.TokenExpiresAtUtc.ToLocalTime().ToString("O");
            var payload = new
            {
                token = new
                {
                    access_token = account.AccessToken,
                    token_type = "Bearer",
                    refresh_token = account.NativeDesktopRefreshToken!,
                    expiry
                },
                auth_method = "consumer",
                unified = true,
                id_token_email = account.Email,
                writer_id = writerId
            };

            modeDescription = "Hibrit kalıcı oturum (taze Access Token + Native Refresh Token) enjekte edildi — PC kapansa da otomatik yenilenir.";
            var json = JsonSerializer.Serialize(payload, CredentialJsonOptions);
            return Encoding.UTF8.GetBytes(json);
        }

        modeDescription = "Taze GravityShift OAuth token'ı enjekte edildi — başlangıç/uyku dönüşü canlı tutma köprüsü aktif.";
        return BuildUnifiedCredentialBytes(account, existingWriterId);
    }

    private static byte[] BuildUnifiedCredentialBytes(AccountProfile account, string? existingWriterId)
    {
        var writerId = !string.IsNullOrWhiteSpace(existingWriterId)
            ? existingWriterId
            : Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        var expiry = account.TokenExpiresAtUtc > DateTimeOffset.MinValue
            ? account.TokenExpiresAtUtc.ToLocalTime().ToString("O")
            : DateTimeOffset.Now.AddMinutes(55).ToString("O");

        var payload = new
        {
            token = new
            {
                access_token = account.AccessToken,
                token_type = "Bearer",
                refresh_token = account.RefreshToken,
                expiry
            },
            auth_method = "consumer",
            unified = true,
            id_token_email = account.Email,
            writer_id = writerId
        };

        var json = JsonSerializer.Serialize(payload, CredentialJsonOptions);
        return Encoding.UTF8.GetBytes(json);
    }

    private static byte[] BuildNativeUnifiedCredentialBytes(AccountProfile account, string? existingWriterId)
    {
        if (!account.HasFreshNativeDesktopCredential)
            return BuildUnifiedCredentialBytes(account, existingWriterId);

        var writerId = !string.IsNullOrWhiteSpace(existingWriterId)
            ? existingWriterId
            : Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        var expiry = account.NativeDesktopTokenExpiresAtUtc!.Value.ToLocalTime().ToString("O");

        var payload = new
        {
            token = new
            {
                access_token = account.NativeDesktopAccessToken!,
                token_type = "Bearer",
                refresh_token = account.NativeDesktopRefreshToken!,
                expiry
            },
            auth_method = "consumer",
            unified = true,
            id_token_email = account.Email,
            writer_id = writerId
        };

        var json = JsonSerializer.Serialize(payload, CredentialJsonOptions);
        return Encoding.UTF8.GetBytes(json);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    /// <summary>
    /// Atomically updates app_storage.json with UTF-8 without BOM via a temp file + overwrite move.
    /// </summary>
    private static async Task PatchAppStorageUsernameAsync(string filePath, string email, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        JsonObject rootObj;
        if (File.Exists(filePath))
        {
            var raw = await File.ReadAllTextAsync(filePath, ct);
            rootObj = JsonNode.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw) as JsonObject ?? new JsonObject();
        }
        else
        {
            rootObj = new JsonObject();
        }

        rootObj["agy.onboarding.lastLoginUsername"] = email;
        var updatedJson = rootObj.ToJsonString(new JsonSerializerOptions { WriteIndented = false });

        var tempPath = filePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, updatedJson, Utf8NoBom, ct);
        File.Move(tempPath, filePath, overwrite: true);
    }

    private static string SanitizeFileName(string input)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        }
        return sb.ToString();
    }

    #region Win32 Credential Manager Interop (Advapi32)

    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredRead(string target, uint type, uint reservedFlag, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredWrite([In] ref CREDENTIAL userCredential, [In] uint flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree([In] IntPtr buffer);

    private static byte[]? ReadWindowsCredential(string target)
    {
        if (!CredRead(target, CredTypeGeneric, 0, out var credPtr))
            return null;

        try
        {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(credPtr);
            if (cred.CredentialBlobSize == 0 || cred.CredentialBlob == IntPtr.Zero)
                return null;

            var bytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            CredFree(credPtr);
        }
    }

    private static void WriteWindowsCredential(string target, string userName, byte[] blob)
    {
        var blobPtr = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, blobPtr, blob.Length);
            var cred = new CREDENTIAL
            {
                Type = CredTypeGeneric,
                TargetName = target,
                UserName = userName,
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine
            };

            if (!CredWrite(ref cred, 0))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "CredWrite failed.");
        }
        finally
        {
            Marshal.FreeHGlobal(blobPtr);
        }
    }

    #endregion
}
