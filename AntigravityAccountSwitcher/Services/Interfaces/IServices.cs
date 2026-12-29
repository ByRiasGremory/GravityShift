using System.ComponentModel;
using AntigravityAccountSwitcher.Core.Models;
using Microsoft.UI.Xaml;

namespace AntigravityAccountSwitcher.Services.Interfaces;

public interface IVaultService
{
    Task<IReadOnlyList<AccountProfile>> LoadAccountsAsync(CancellationToken ct = default);
    Task SaveAccountsAsync(IEnumerable<AccountProfile> accounts, CancellationToken ct = default);
    Task UpsertAccountAsync(AccountProfile account, CancellationToken ct = default);
    Task DeleteAccountAsync(Guid accountId, CancellationToken ct = default);
    Task<AppSettings> LoadSettingsAsync(CancellationToken ct = default);
    Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default);
    string? TryReadLiveAntigravityUsername(string appDataPath);
}

public interface IOAuthService
{
    OAuthSessionStart StartPkceSession(string label, bool useConsumerScopes = false, string? manualProjectId = null);
    Task<string> WaitForLoopbackCallbackAsync(string expectedState, CancellationToken ct);
    Task<AccountProfile> CompleteOAuthExchangeAsync(
        string callbackUrlOrCode,
        string? expectedState = null,
        string? labelOverride = null,
        string? projectIdOverride = null,
        CancellationToken ct = default);
    Task<AccountProfile> ImportWithRefreshTokenAsync(
        string label,
        string refreshToken,
        string? manualProjectId = null,
        bool useConsumerScopes = false,
        CancellationToken ct = default);
    Task<string> EnsureValidAccessTokenAsync(AccountProfile account, CancellationToken ct = default);
    Task<string> ForceRefreshTokenAsync(AccountProfile account, CancellationToken ct = default);
}

public interface IQuotaService
{
    Task DiscoverProjectAndPlanAsync(AccountProfile account, string accessToken, CancellationToken ct = default);
    Task<AccountQuotaSnapshot> SyncAccountQuotasAsync(AccountProfile account, CancellationToken ct = default);
}

public interface IInjectionService
{
    DesktopSessionStatus DetectLiveDesktopSession(string appDataPath);
    DesktopSessionStatus DetectLiveDesktopSession(AppSettings settings);
    Task<AccountProfile?> CaptureActiveDesktopAccountAsync(string appDataPath, CancellationToken ct = default);
    Task<bool> CaptureNativeDesktopCredentialIfMatchingAsync(IReadOnlyList<AccountProfile> allAccounts, CancellationToken ct = default);
    bool SyncRefreshedTokenToLiveDesktopIfManaged(AccountProfile account, AppSettings settings, bool allowRestoreIfMissing = false);
    Task<InjectionResult> ActivateAccountAsync(
        AccountProfile targetAccount,
        IReadOnlyList<AccountProfile> allAccounts,
        AppSettings settings,
        CancellationToken ct = default);
    Task<string> RestartAntigravityForGatewayAsync(AppSettings settings, CancellationToken ct = default);
    IReadOnlyList<BackupEntry> ListBackups();
    IReadOnlyList<InjectionResult> GetRecentAuditLogs();
    string GetBackupsRootPath();
    string GetDryRunSandboxPath();
}

public interface IActivityLogService
{
    event Action<ActivityLogEntry>? EntryAdded;
    event Action? LogsCleared;
    IReadOnlyList<ActivityLogEntry> GetAllEntries();
    Task LoadAsync(CancellationToken ct = default);
    void Log(string category, string message, string? accountEmail = null, string? details = null);
    Task ClearAsync(CancellationToken ct = default);
    string GetLogDirectoryPath();
}

public interface ILocalizationService : INotifyPropertyChanged
{
    string CurrentLanguage { get; }
    void SetLanguage(string languageCode);
    string Get(string key);
    string Format(string key, params object[] args);
}

public interface IThemeService
{
    ElementTheme CurrentTheme { get; }
    bool IsDarkTheme { get; }
    void Initialize(FrameworkElement rootElement, string themeName);
    void SetTheme(FrameworkElement rootElement, string themeName);
}

public interface ITrayIconService : IDisposable
{
    void Initialize(Window window);
    void UpdateAccounts(IReadOnlyList<AccountProfile> accounts, bool isDryRunMode);
    void ShowBalloon(string title, string message);
    event Action? OpenRequested;
    event Action? RefreshQuotasRequested;
    event Action? ExitRequested;
    event Action<Guid>? SwitchAccountRequested;
    event Action? PowerResumed;
}

public interface IEncryptedBackupService
{
    Task ExportEncryptedBackupAsync(
        string filePath,
        string password,
        IReadOnlyList<AccountProfile> accounts,
        AppSettings settings,
        bool includeSettings = true,
        CancellationToken ct = default);

    Task<EncryptedBackupEnvelope> InspectBackupMetadataAsync(string filePath, CancellationToken ct = default);

    Task<BackupPayload> ImportEncryptedBackupAsync(string filePath, string password, CancellationToken ct = default);
}

public interface IUsageAnalyticsService
{
    event Action? DataChanged;
    Task LoadAsync(CancellationToken ct = default);
    void RecordQuotaSnapshot(AccountProfile account);
    void RecordAccountSwitch(AccountProfile account);
    IReadOnlyList<UsageSample> GetSamples(DateTimeOffset? sinceUtc = null, Guid? accountId = null);
    Task ClearAsync(CancellationToken ct = default);
    Task ExportCsvAsync(string filePath, CancellationToken ct = default);
    string GetAnalyticsDirectoryPath();
}

public interface IQuotaExhaustionWatcherService : IDisposable
{
    event EventHandler<QuotaExhaustionEventArgs>? QuotaExhaustedDetected;
    bool IsWatching { get; }
    void Start(string antigravityAppDataPath, int cooldownSeconds = 90);
    void UpdateCooldown(int cooldownSeconds);
    void Stop();
}

public interface ICustomGatewayService : IDisposable
{
    event Action? StatusChanged;
    bool IsProxyRunning { get; }
    string LocalEndpointUrl { get; }
    CustomGatewayConfig CurrentConfig { get; }
    Task<CustomGatewayConfig> LoadConfigAsync(CancellationToken ct = default);
    Task SaveConfigAsync(CustomGatewayConfig config, CancellationToken ct = default);
    Task<bool> StartProxyAsync(CancellationToken ct = default);
    void StopProxy();
    Task ApplyToAntigravityConfigAsync(bool enableGateway, CancellationToken ct = default);
    Task<GatewayTestResult> TestModelConnectionAsync(CustomModelEntry entry, CancellationToken ct = default);
}

public interface IStartupService
{
    bool IsStartupEnabled();
    bool IsStartMinimizedConfigured();
    void ApplyStartupPreference(bool enableStartup, bool startMinimizedToTray);
}

public sealed record UpdateCheckResult(
    bool Success,
    bool IsUpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string DownloadUrl,
    string ExpectedSha256,
    string ReleaseNotes,
    string SourceName,
    string? ErrorMessage = null);

public interface IAppUpdateService
{
    string CurrentVersion { get; }
    string UpdateSourceLabel { get; }
    Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default);
    Task<string> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken ct = default);
    void LaunchSilentInstallerAndExit(string installerPath);
    Task SendAnonymousInstallPingAsync(CancellationToken ct = default);
}

public sealed record OAuthSessionStart(
    string State,
    string AuthorizationUrl,
    string RedirectUri,
    string Label,
    bool UseConsumerScopes,
    string? ManualProjectId);
