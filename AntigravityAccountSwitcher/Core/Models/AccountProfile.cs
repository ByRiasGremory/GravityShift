using System.Text.Json.Serialization;

namespace AntigravityAccountSwitcher.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AccountStatus
{
    Active,
    Standby,
    CoolingDown,
    Expired,
    AuthError
}

public enum SubscriptionPlanKind
{
    Free,
    Trial,
    PaidPro,
    PaidUltra
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AccountHealthCategory
{
    Healthy,
    AuthRejected,
    TosViolation,
    ValidationRequired,
    NoEntitlement,
    QuotaExhausted,
    NetworkTransient
}

/// <summary>
/// Represents an authenticated Antigravity account stored in the DPAPI-encrypted vault.
/// </summary>
public sealed class AccountProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Label { get; set; } = string.Empty;

    public string GroupName { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string AccessToken { get; set; } = string.Empty;

    public string RefreshToken { get; set; } = string.Empty;

    public DateTimeOffset TokenExpiresAtUtc { get; set; } = DateTimeOffset.MinValue;

    public string ProjectId { get; set; } = string.Empty;

    public string TierId { get; set; } = string.Empty;

    public string TierName { get; set; } = "Standard";

    public bool IsPaidTierFlag { get; set; }

    [JsonIgnore]
    public SubscriptionPlanKind PlanKind
    {
        get
        {
            var id = (TierId ?? string.Empty).ToLowerInvariant();
            var name = (TierName ?? string.Empty).ToLowerInvariant();

            if (name.Contains("trial") || id.Contains("trial"))
                return SubscriptionPlanKind.Trial;

            if (name.Contains("ultra") || id.Contains("ultra"))
                return SubscriptionPlanKind.PaidUltra;

            var looksFree = id.Contains("free") || name.Contains("free") || name.Contains("starter");
            if (!looksFree && (IsPaidTierFlag || id.Contains("pro") || id.Contains("plus") || id.Contains("paid") || name.Contains("pro") || name.Contains("plus")))
                return SubscriptionPlanKind.PaidPro;

            return SubscriptionPlanKind.Free;
        }
    }

    [JsonIgnore]
    public bool IsPaidSubscription => PlanKind is SubscriptionPlanKind.PaidPro or SubscriptionPlanKind.PaidUltra;

    public AccountStatus Status { get; set; } = AccountStatus.Standby;

    public int PriorityTier { get; set; } = 1;

    public bool UseConsumerScopes { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? LastTokenRefreshAtUtc { get; set; }

    public DateTimeOffset? LastSyncAtUtc { get; set; }

    public DateTimeOffset? LastInjectedAtUtc { get; set; }

    public string? LastError { get; set; }

    public bool RequiresValidation { get; set; }

    public AccountHealthCategory HealthCategory { get; set; } = AccountHealthCategory.Healthy;

    public string? ValidationUrl { get; set; }

    public DateTimeOffset? ValidationUrlFetchedAtUtc { get; set; }

    /// <summary>
    /// Optional reference to a captured credential-user-scope identifier or local snapshot folder.
    /// </summary>
    public string? CredentialScopeId { get; set; }

    /// <summary>
    /// Optional DPAPI-protected native Windows Credential Manager blob captured from a live session.
    /// </summary>
    public string? CapturedCredentialBlobBase64 { get; set; }

    /// <summary>
    /// Preserved native Antigravity desktop OAuth credentials (client 884354919052),
    /// enabling Antigravity to self-refresh indefinitely without 1-hour re-login prompts.
    /// </summary>
    public string? NativeDesktopRefreshToken { get; set; }

    public string? NativeDesktopAccessToken { get; set; }

    public DateTimeOffset? NativeDesktopTokenExpiresAtUtc { get; set; }

    [JsonIgnore]
    public bool HasNativeDesktopCredential => !string.IsNullOrWhiteSpace(NativeDesktopRefreshToken);

    [JsonIgnore]
    public bool HasFreshNativeDesktopCredential =>
        !string.IsNullOrWhiteSpace(NativeDesktopRefreshToken) &&
        !string.IsNullOrWhiteSpace(NativeDesktopAccessToken) &&
        NativeDesktopTokenExpiresAtUtc.HasValue &&
        NativeDesktopTokenExpiresAtUtc.Value > DateTimeOffset.UtcNow.AddMinutes(5);

    [JsonIgnore]
    public bool IsDeadOrRevoked =>
        Status is AccountStatus.AuthError or AccountStatus.Expired ||
        HealthCategory is AccountHealthCategory.AuthRejected or AccountHealthCategory.TosViolation;

    public bool IsDemoPreview { get; set; }

    public long CloudVersion { get; set; } = 0;

    public DateTimeOffset LastModifiedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool IsDirtyForSync { get; set; } = false;

    public AccountQuotaSnapshot Quotas { get; set; } = new();
}
