namespace AntigravityAccountSwitcher.Core.Constants;

/// <summary>
/// Upstream OAuth 2.0, Cloud Code Assist endpoints, and client headers.
/// In the public open-source repository, provide your own OAuth Client ID and Secret via
/// GRAVITYSHIFT_OAUTH_CLIENT_ID and GRAVITYSHIFT_OAUTH_CLIENT_SECRET environment variables
/// (or download the pre-built official installer from https://gravity-shift.que.ink/download).
/// </summary>
public static class AntigravityConstants
{
    public static string ClientId =>
        Environment.GetEnvironmentVariable("GRAVITYSHIFT_OAUTH_CLIENT_ID")
        ?? "YOUR_GOOGLE_OAUTH_CLIENT_ID.apps.googleusercontent.com";

    public static string ClientSecret =>
        Environment.GetEnvironmentVariable("GRAVITYSHIFT_OAUTH_CLIENT_SECRET")
        ?? "YOUR_GOOGLE_OAUTH_CLIENT_SECRET";

    public const string AuthorizeUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string TokenUrl = "https://oauth2.googleapis.com/token";
    public const string UserInfoUrl = "https://www.googleapis.com/oauth2/v2/userinfo";
    public const string RedirectUri = "http://127.0.0.1:51121/callback";
    public const string LoopbackPrefix = "http://127.0.0.1:51121/";

    public static readonly string[] StandardScopes =
    [
        "https://www.googleapis.com/auth/cloud-platform",
        "https://www.googleapis.com/auth/userinfo.email",
        "https://www.googleapis.com/auth/userinfo.profile",
        "https://www.googleapis.com/auth/cclog",
        "https://www.googleapis.com/auth/experimentsandconfigs",
        "https://www.googleapis.com/auth/aicode"
    ];

    public static readonly string[] ConsumerScopes =
    [
        "https://www.googleapis.com/auth/userinfo.email",
        "https://www.googleapis.com/auth/userinfo.profile",
        "https://www.googleapis.com/auth/cclog",
        "https://www.googleapis.com/auth/experimentsandconfigs",
        "https://www.googleapis.com/auth/aicode"
    ];

    public const string DailyBaseUrl = "https://daily-cloudcode-pa.googleapis.com";
    public const string ProdBaseUrl = "https://cloudcode-pa.googleapis.com";
    public const string CompanionBaseUrl = "https://cloudaicompanion.googleapis.com";

    public const string UserAgent = "antigravity/cli/2.24.0";
    public const string ApiClientHeader = "gl-node/22.14.0 antigravity/cli/2.24.0";

    public const string CredentialTargetName = "gemini:antigravity-unified";
    public const string CredentialUserName = "antigravity-unified";
    public const string ConsumerFallbackProjectId = "aicode-consumers";

    public static string GetScopeString(bool useConsumerScopes) =>
        string.Join(' ', useConsumerScopes ? ConsumerScopes : StandardScopes);
}
