using System.Net;
using AntigravityAccountSwitcher.Core.Models;

namespace AntigravityAccountSwitcher.Services.Interfaces;

public sealed record EnvelopedHttpResult(HttpStatusCode StatusCode, string JsonBody, bool WasEncrypted);

public interface ICloudEnvelopeCryptoService
{
    string ValidateAndNormalizeBaseUrl(string baseUrl);
    Task<CloudConnectionTestResult> TestConnectionAsync(string baseUrl, CancellationToken ct = default);
    Task<CloudHandshakeResponse> GetHandshakeAsync(string baseUrl, bool forceRefresh = false, CancellationToken ct = default);
    Task<EnvelopedHttpResult> SendEncryptedRequestAsync(
        string baseUrl,
        HttpMethod method,
        string relativePath,
        object? payload = null,
        string? bearerToken = null,
        CancellationToken ct = default);
}

public interface IDeviceTelemetryService
{
    DeviceTelemetryPayload BuildTelemetryPayload(AppSettings settings);
    string GetMachineFingerprintHash();
}

public interface IUriProtocolRegistrar
{
    void EnsureRegistered();
    bool TryParseCloudAuthUri(string? rawUri, out string? code, out string? serverUrl);
    void WritePendingUri(string rawUri);
    string? ConsumePendingUri();
}

public interface ICloudAuthService
{
    event Action<CloudSessionState?>? SessionChanged;
    event Action<string>? SessionInvalidated;
    event Action<string>? RemoteWipeDetected;

    CloudSessionState? CurrentSession { get; }
    bool HasActiveSession { get; }

    Task<CloudSessionState?> LoadSessionAsync(CancellationToken ct = default);
    Task SaveSessionAsync(CloudSessionState session, CancellationToken ct = default);
    Task<CloudConnectionTestResult> TestConnectionAsync(string baseUrl, CancellationToken ct = default);

    Task<CloudAuthOperationResult> RegisterAsync(string baseUrl, string email, string password, string? displayName, CancellationToken ct = default);
    Task<CloudAuthOperationResult> VerifyEmailAsync(string baseUrl, string email, string code, AppSettings settings, CancellationToken ct = default);
    Task<CloudAuthOperationResult> ResendVerificationAsync(string baseUrl, string email, CancellationToken ct = default);
    Task<CloudAuthOperationResult> LoginAsync(string baseUrl, string email, string password, AppSettings settings, CancellationToken ct = default);
    Task<CloudAuthOperationResult> ExchangeWebCodeAsync(string baseUrl, string code, AppSettings settings, CancellationToken ct = default);
    CloudOAuthSessionStart StartOAuthPkceSession(string baseUrl, AppSettings settings);
    Task<string> WaitForCloudLoopbackCallbackAsync(string expectedState, CancellationToken ct = default);
    Task<CloudAuthOperationResult> CompleteOAuthPkceExchangeAsync(
        string baseUrl,
        string code,
        string codeVerifier,
        AppSettings settings,
        CancellationToken ct = default);
    Task<CloudAuthOperationResult> ForgotPasswordAsync(string baseUrl, string email, CancellationToken ct = default);
    Task<CloudAuthOperationResult> ResetPasswordAsync(string baseUrl, string email, string code, string newPassword, CancellationToken ct = default);
    Task LogoutAsync(bool clearLocalVault, IVaultService vaultService, CancellationToken ct = default);

    Task<EnvelopedHttpResult> SendAuthenticatedRequestAsync(
        HttpMethod method,
        string relativePath,
        object? payload = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<CloudDeviceInfo>> GetDevicesAsync(CancellationToken ct = default);
    Task<bool> RevokeDeviceAsync(string deviceId, bool remoteWipe = false, CancellationToken ct = default);
    Task<CloudHeartbeatOutcome> SendHeartbeatAsync(AppSettings settings, CancellationToken ct = default);
    Task<(int UnreadCount, IReadOnlyList<CloudNotificationItem> Items)> GetNotificationsAsync(bool unreadOnly = false, int limit = 50, CancellationToken ct = default);
    Task<int> MarkNotificationsReadAsync(bool all, IReadOnlyList<long>? ids = null, CancellationToken ct = default);
}

public interface ICloudSyncService
{
    event Action? SyncStatusChanged;
    event Action<CloudSyncResult>? AccountsUpdated;
    event Action<string>? RemoteWipeExecuted;
    event Action<string>? SessionRevokedDetected;

    bool IsSyncing { get; }
    bool IsOnline { get; }
    string? LastError { get; }
    DateTimeOffset? LastSyncAtUtc { get; }
    int UnreadNotificationsCount { get; }

    void UpdateSettingsSnapshot(AppSettings settings);
    void TrackDeletion(AccountProfile account);
    void ClearPendingTombstoneForAccount(AccountProfile account);
    void QueueSyncEvent(string type, string title, string body, string channel = "in_app");
    void ScheduleDebouncedSync();
    Task<CloudSyncResult> SyncNowAsync(AppSettings settings, CancellationToken ct = default);
    Task<CloudSyncResult> PerformInitialSyncAsync(AppSettings settings, CloudMergeStrategy strategy, CancellationToken ct = default);
    Task<CloudHeartbeatOutcome> HandleHeartbeatAsync(AppSettings settings, CancellationToken ct = default);
    Task ClearTombstonesAsync(CancellationToken ct = default);
}
