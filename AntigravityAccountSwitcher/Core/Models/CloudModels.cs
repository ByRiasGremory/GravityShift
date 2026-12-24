using System.Text.Json;
using System.Text.Json.Serialization;

namespace AntigravityAccountSwitcher.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CloudSyncMode
{
    LocalOnly = 0,
    OfficialCloud = 1,
    SelfHosted = 2
}

public enum CloudMergeStrategy
{
    Merge = 0,
    DownloadCloudOnly = 1,
    UploadLocalOnly = 2
}

/// <summary>
/// Portable cloud account DTO. Device-local credentials (CapturedCredentialBlobBase64,
/// CredentialScopeId, LastInjectedAtUtc), local Active status, and local paths are NEVER included.
/// </summary>
public sealed class CloudAccountPayload
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; }

    [JsonPropertyName("base_version")]
    public long BaseVersion { get; set; }

    [JsonPropertyName("force")]
    public bool Force { get; set; }

    [JsonPropertyName("version")]
    public long Version { get; set; }

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("group_name")]
    public string GroupName { get; set; } = string.Empty;

    [JsonPropertyName("tier_id")]
    public string TierId { get; set; } = string.Empty;

    [JsonPropertyName("tier_name")]
    public string TierName { get; set; } = "Standard";

    [JsonPropertyName("plan_kind")]
    public string PlanKind { get; set; } = "Free";

    [JsonPropertyName("is_paid_tier")]
    public bool IsPaidTierFlag { get; set; }

    [JsonPropertyName("project_id")]
    public string ProjectId { get; set; } = string.Empty;

    /// <summary>
    /// Portable status only: Standby, CoolingDown, Expired, or AuthError (never Active).
    /// </summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "Standby";

    [JsonPropertyName("priority_tier")]
    public int PriorityTier { get; set; } = 1;

    [JsonPropertyName("use_consumer_scopes")]
    public bool UseConsumerScopes { get; set; }

    [JsonPropertyName("requires_validation")]
    public bool RequiresValidation { get; set; }

    [JsonPropertyName("validation_url")]
    public string? ValidationUrl { get; set; }

    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    [JsonPropertyName("native_access_token")]
    public string? NativeDesktopAccessToken { get; set; }

    [JsonPropertyName("native_refresh_token")]
    public string? NativeDesktopRefreshToken { get; set; }

    [JsonPropertyName("token_expires_at")]
    public DateTimeOffset? TokenExpiresAtUtc { get; set; }

    [JsonPropertyName("native_token_expires_at")]
    public DateTimeOffset? NativeDesktopTokenExpiresAtUtc { get; set; }

    [JsonPropertyName("last_token_refresh_at")]
    public DateTimeOffset? LastTokenRefreshAtUtc { get; set; }

    [JsonPropertyName("last_sync_at")]
    public DateTimeOffset? LastSyncAtUtc { get; set; }

    [JsonPropertyName("updated_at")]
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAtUtc { get; set; }

    [JsonPropertyName("quotas")]
    public AccountQuotaSnapshot? Quotas { get; set; }
}

/// <summary>
/// DPAPI-protected cloud session persisted at %LOCALAPPDATA%\GravityShift\cloud_session.dat.
/// </summary>
public sealed class CloudSessionState
{
    public string ServerBaseUrl { get; set; } = "https://github.com/hby-software/GravityShift";
    public string UserId { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Role { get; set; } = "user";
    public string DeviceId { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public DateTimeOffset AccessTokenExpiresAtUtc { get; set; } = DateTimeOffset.MinValue;
    public string? LastSyncCursorUtc { get; set; }
    public string? VaultRevision { get; set; }
    public DateTimeOffset? LastSyncAtUtc { get; set; }
    public DateTimeOffset? LastNotificationAtUtc { get; set; }
    public int UnreadNotificationsCount { get; set; }
    public string? PreferredTheme { get; set; }
}

public sealed class DeviceTelemetryPayload
{
    [JsonPropertyName("device_name")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("os_version")]
    public string OsVersion { get; set; } = string.Empty;

    [JsonPropertyName("cpu_summary")]
    public string CpuSummary { get; set; } = string.Empty;

    [JsonPropertyName("ram_gb")]
    public int RamGb { get; set; }

    [JsonPropertyName("app_version")]
    public string AppVersion { get; set; } = "1.0.0";

    [JsonPropertyName("machine_fingerprint_hash")]
    public string MachineFingerprintHash { get; set; } = string.Empty;

    [JsonPropertyName("antigravity_running")]
    public bool AntigravityRunning { get; set; }

    [JsonPropertyName("antigravity_active_email")]
    public string? AntigravityActiveEmail { get; set; }
}

public sealed class CloudDeviceInfo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("is_current")]
    public bool IsCurrent { get; set; }

    [JsonPropertyName("device_name")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("os_version")]
    public string OsVersion { get; set; } = string.Empty;

    [JsonPropertyName("cpu_summary")]
    public string CpuSummary { get; set; } = string.Empty;

    [JsonPropertyName("ram_gb")]
    public int RamGb { get; set; }

    [JsonPropertyName("app_version")]
    public string AppVersion { get; set; } = string.Empty;

    [JsonPropertyName("antigravity_running")]
    public bool AntigravityRunning { get; set; }

    [JsonPropertyName("antigravity_active_email")]
    public string? AntigravityActiveEmail { get; set; }

    [JsonPropertyName("last_ip")]
    public string? LastIp { get; set; }

    [JsonPropertyName("country_code")]
    public string? CountryCode { get; set; }

    [JsonPropertyName("last_seen_at")]
    public DateTimeOffset? LastSeenAtUtc { get; set; }

    [JsonPropertyName("last_sync_at")]
    public DateTimeOffset? LastSyncAtUtc { get; set; }

    [JsonPropertyName("remote_wipe_requested")]
    public bool RemoteWipeRequested { get; set; }

    [JsonPropertyName("revoked_at")]
    public DateTimeOffset? RevokedAtUtc { get; set; }

    [JsonPropertyName("expires_at")]
    public DateTimeOffset? ExpiresAtUtc { get; set; }

    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAtUtc { get; set; }
}

public sealed class CloudNotificationItem
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("device_id")]
    public string? DeviceId { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("channel")]
    public string Channel { get; set; } = "in_app";

    [JsonPropertyName("email_sent_at")]
    public DateTimeOffset? EmailSentAtUtc { get; set; }

    [JsonPropertyName("read_at")]
    public DateTimeOffset? ReadAtUtc { get; set; }

    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAtUtc { get; set; }
}

public sealed class CloudTombstoneEntry
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public long BaseVersion { get; set; }
    public DateTimeOffset DeletedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CloudSyncResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public int UpsertedCount { get; init; }
    public int DownloadedCount { get; init; }
    public int DeletedCount { get; init; }
    public int ConflictCount { get; init; }
    public bool SessionRevoked { get; init; }
    public bool RemoteWipeTriggered { get; init; }
    public DateTimeOffset? SyncedAtUtc { get; init; }
    public List<string> DeletedEmails { get; init; } = [];
    public List<string> UpdatedEmails { get; init; } = [];
}

public sealed class CloudConnectionTestResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public string ServerVersion { get; init; } = string.Empty;
    public string Algorithm { get; init; } = string.Empty;
    public double LatencyMs { get; init; }
}

public sealed class CloudAuthOperationResult
{
    public bool Success { get; init; }
    public bool RequiresVerification { get; init; }
    public string Email { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string ErrorCode { get; init; } = string.Empty;
    public bool IsNewDevice { get; init; }
    public string? ApprovedDeviceName { get; init; }
    public CloudSessionState? Session { get; init; }
}

public sealed class CloudHeartbeatOutcome
{
    public bool Success { get; init; }
    public bool Revoked { get; init; }
    public bool RemoteWipe { get; init; }
    public int UnreadNotifications { get; init; }
    public string? VaultRevision { get; init; }
    public string? ErrorMessage { get; init; }
}

// ---------------------------------------------------------------------------
// Wire-format API Request / Response DTOs (100% matched with GravityShiftCloud)
// ---------------------------------------------------------------------------

public sealed class TransportEnvelopeRequest
{
    [JsonPropertyName("k")]
    public string EncryptedKey { get; set; } = string.Empty;

    [JsonPropertyName("n")]
    public string Nonce { get; set; } = string.Empty;

    [JsonPropertyName("t")]
    public string Tag { get; set; } = string.Empty;

    [JsonPropertyName("ts")]
    public long Timestamp { get; set; }

    [JsonPropertyName("id")]
    public string RequestId { get; set; } = string.Empty;

    [JsonPropertyName("d")]
    public string Ciphertext { get; set; } = string.Empty;
}

public sealed class TransportEnvelopeResponse
{
    [JsonPropertyName("n")]
    public string Nonce { get; set; } = string.Empty;

    [JsonPropertyName("t")]
    public string Tag { get; set; } = string.Empty;

    [JsonPropertyName("ts")]
    public long Timestamp { get; set; }

    [JsonPropertyName("id")]
    public string RequestId { get; set; } = string.Empty;

    [JsonPropertyName("d")]
    public string Ciphertext { get; set; } = string.Empty;
}

public sealed class CloudHandshakeResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("key_id")]
    public string KeyId { get; set; } = string.Empty;

    [JsonPropertyName("algorithm")]
    public string Algorithm { get; set; } = string.Empty;

    [JsonPropertyName("public_key_pem")]
    public string PublicKeyPem { get; set; } = string.Empty;

    [JsonPropertyName("server_time")]
    public string? ServerTime { get; set; }
}

public sealed class CloudHealthResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("service")]
    public string? Service { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("db")]
    public string? Db { get; set; }

    [JsonPropertyName("db_latency_ms")]
    public double? DbLatencyMs { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("server_time")]
    public string? ServerTime { get; set; }
}

public sealed class CloudApiErrorResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("requires_verification")]
    public bool? RequiresVerification { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("retry_after")]
    public int? RetryAfter { get; set; }

    [JsonPropertyName("remote_wipe")]
    public bool? RemoteWipe { get; set; }
}

public sealed class CloudRegisterRequest
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;

    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class CloudRegisterResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("requires_verification")]
    public bool RequiresVerification { get; set; }

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("email_sent")]
    public bool EmailSent { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

public sealed class CloudVerifyEmailRequest
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("device_name")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("os_version")]
    public string OsVersion { get; set; } = string.Empty;

    [JsonPropertyName("cpu_summary")]
    public string CpuSummary { get; set; } = string.Empty;

    [JsonPropertyName("ram_gb")]
    public int RamGb { get; set; }

    [JsonPropertyName("app_version")]
    public string AppVersion { get; set; } = string.Empty;

    [JsonPropertyName("machine_fingerprint_hash")]
    public string MachineFingerprintHash { get; set; } = string.Empty;
}

public sealed class CloudLoginRequest
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;

    [JsonPropertyName("device_name")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("os_version")]
    public string OsVersion { get; set; } = string.Empty;

    [JsonPropertyName("cpu_summary")]
    public string CpuSummary { get; set; } = string.Empty;

    [JsonPropertyName("ram_gb")]
    public int RamGb { get; set; }

    [JsonPropertyName("app_version")]
    public string AppVersion { get; set; } = string.Empty;

    [JsonPropertyName("machine_fingerprint_hash")]
    public string MachineFingerprintHash { get; set; } = string.Empty;
}

public sealed class CloudExchangeWebCodeRequest
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("device_name")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("os_version")]
    public string OsVersion { get; set; } = string.Empty;

    [JsonPropertyName("cpu_summary")]
    public string CpuSummary { get; set; } = string.Empty;

    [JsonPropertyName("ram_gb")]
    public int RamGb { get; set; }

    [JsonPropertyName("app_version")]
    public string AppVersion { get; set; } = string.Empty;

    [JsonPropertyName("machine_fingerprint_hash")]
    public string MachineFingerprintHash { get; set; } = string.Empty;
}

public sealed class CloudResendVerificationRequest
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;
}

public sealed class CloudForgotPasswordRequest
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;
}

public sealed class CloudResetPasswordRequest
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("new_password")]
    public string NewPassword { get; set; } = string.Empty;
}

public sealed class CloudRefreshRequest
{
    [JsonPropertyName("refresh_token")]
    public string RefreshToken { get; set; } = string.Empty;
}

public sealed class CloudMessageResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

public sealed class CloudUserDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("role")]
    public string Role { get; set; } = "user";

    [JsonPropertyName("email_verified_at")]
    public DateTimeOffset? EmailVerifiedAt { get; set; }

    [JsonPropertyName("preferences")]
    public Dictionary<string, JsonElement>? Preferences { get; set; }
}

public sealed class CloudAuthSessionResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = string.Empty;

    [JsonPropertyName("token_type")]
    public string TokenType { get; set; } = "Bearer";

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; } = 900;

    [JsonPropertyName("refresh_token")]
    public string RefreshToken { get; set; } = string.Empty;

    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("is_new_device")]
    public bool IsNewDevice { get; set; }

    [JsonPropertyName("preferences")]
    public Dictionary<string, JsonElement>? Preferences { get; set; }

    [JsonPropertyName("device_name")]
    public string? DeviceName { get; set; }

    [JsonPropertyName("user")]
    public CloudUserDto? User { get; set; }
}

public sealed record CloudOAuthSessionStart(
    string State,
    string CodeVerifier,
    string CodeChallenge,
    string AuthorizationUrl,
    string RedirectUri,
    string BaseUrl);

public sealed class CloudOAuthExchangeRequest
{
    [JsonPropertyName("client_id")]
    public string ClientId { get; set; } = "gravityshift-desktop";

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("code_verifier")]
    public string CodeVerifier { get; set; } = string.Empty;

    [JsonPropertyName("redirect_uri")]
    public string RedirectUri { get; set; } = "http://127.0.0.1:51122/cloud-callback";

    [JsonPropertyName("device_name")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("os_version")]
    public string OsVersion { get; set; } = string.Empty;

    [JsonPropertyName("cpu_summary")]
    public string CpuSummary { get; set; } = string.Empty;

    [JsonPropertyName("ram_gb")]
    public int RamGb { get; set; }

    [JsonPropertyName("app_version")]
    public string AppVersion { get; set; } = string.Empty;

    [JsonPropertyName("machine_fingerprint_hash")]
    public string MachineFingerprintHash { get; set; } = string.Empty;
}

public sealed class CloudRefreshResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = string.Empty;

    [JsonPropertyName("token_type")]
    public string TokenType { get; set; } = "Bearer";

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; } = 900;

    [JsonPropertyName("refresh_token")]
    public string RefreshToken { get; set; } = string.Empty;

    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = string.Empty;
}

public sealed class CloudDevicesListResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("devices")]
    public List<CloudDeviceInfo> Devices { get; set; } = [];
}

public sealed class CloudHeartbeatResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("revoked")]
    public bool Revoked { get; set; }

    [JsonPropertyName("remote_wipe")]
    public bool RemoteWipe { get; set; }

    [JsonPropertyName("commands")]
    public List<string> Commands { get; set; } = [];

    [JsonPropertyName("unread_notifications")]
    public int UnreadNotifications { get; set; }

    [JsonPropertyName("vault_revision")]
    public string? VaultRevision { get; set; }

    [JsonPropertyName("server_time")]
    public DateTimeOffset? ServerTime { get; set; }
}

public sealed class CloudRevokeDeviceRequest
{
    [JsonPropertyName("remote_wipe")]
    public bool RemoteWipe { get; set; }
}

public sealed class CloudRevokeDeviceResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("revoked_at")]
    public DateTimeOffset? RevokedAtUtc { get; set; }

    [JsonPropertyName("remote_wipe")]
    public bool RemoteWipe { get; set; }
}

public sealed class CloudVaultAccountsResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("server_cursor")]
    public string? ServerCursor { get; set; }

    [JsonPropertyName("vault_revision")]
    public string? VaultRevision { get; set; }

    [JsonPropertyName("accounts")]
    public List<CloudAccountPayload> Accounts { get; set; } = [];
}

public sealed class CloudVaultSyncDeletion
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; }

    [JsonPropertyName("base_version")]
    public long? BaseVersion { get; set; }
}

public sealed class CloudVaultSyncEvent
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("channel")]
    public string Channel { get; set; } = "in_app";
}

public sealed class CloudVaultSyncRequest
{
    [JsonPropertyName("since_cursor")]
    public string? SinceCursor { get; set; }

    [JsonPropertyName("upserts")]
    public List<CloudAccountPayload> Upserts { get; set; } = [];

    [JsonPropertyName("deletions")]
    public List<CloudVaultSyncDeletion> Deletions { get; set; } = [];

    [JsonPropertyName("events")]
    public List<CloudVaultSyncEvent> Events { get; set; } = [];
}

public sealed class CloudAppliedUpsertDto
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; }

    [JsonPropertyName("client_id")]
    public Guid? ClientId { get; set; }

    [JsonPropertyName("restored")]
    public bool Restored { get; set; }

    [JsonPropertyName("version")]
    public long Version { get; set; }

    [JsonPropertyName("updated_at")]
    public DateTimeOffset? UpdatedAtUtc { get; set; }
}

public sealed class CloudRemoteDeletionDto
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("version")]
    public long Version { get; set; }

    [JsonPropertyName("deleted_at")]
    public DateTimeOffset? DeletedAtUtc { get; set; }
}

public sealed class CloudSyncConflictDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("server_version")]
    public long? ServerVersion { get; set; }

    [JsonPropertyName("server_record")]
    public CloudAccountPayload? ServerRecord { get; set; }
}

public sealed class CloudVaultSyncResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("server_cursor")]
    public string? ServerCursor { get; set; }

    [JsonPropertyName("vault_revision")]
    public string? VaultRevision { get; set; }

    [JsonPropertyName("applied_upserts")]
    public List<CloudAppliedUpsertDto> AppliedUpserts { get; set; } = [];

    [JsonPropertyName("remote_changes")]
    public List<CloudAccountPayload> RemoteChanges { get; set; } = [];

    [JsonPropertyName("remote_deletions")]
    public List<CloudRemoteDeletionDto> RemoteDeletions { get; set; } = [];

    [JsonPropertyName("conflicts")]
    public List<CloudSyncConflictDto> Conflicts { get; set; } = [];
}

public sealed class CloudNotificationsRequest
{
    [JsonPropertyName("unread_only")]
    public bool UnreadOnly { get; set; }

    [JsonPropertyName("limit")]
    public int Limit { get; set; } = 50;
}

public sealed class CloudNotificationsResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("unread_count")]
    public int UnreadCount { get; set; }

    [JsonPropertyName("notifications")]
    public List<CloudNotificationItem> Notifications { get; set; } = [];
}

public sealed class CloudMarkReadRequest
{
    [JsonPropertyName("all")]
    public bool All { get; set; }

    [JsonPropertyName("ids")]
    public List<long>? Ids { get; set; }
}

public sealed class CloudMarkReadResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("marked_count")]
    public int MarkedCount { get; set; }

    [JsonPropertyName("unread_count")]
    public int UnreadCount { get; set; }
}
