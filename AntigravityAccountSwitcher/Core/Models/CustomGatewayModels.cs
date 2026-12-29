using System.Text.Json.Serialization;

namespace AntigravityAccountSwitcher.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CustomProviderKind
{
    OpenAI = 0,
    Anthropic = 1,
    DashScope = 2,
    OpenRouter = 3,
    OllamaLocal = 4,
    CustomOpenAI = 5
}

/// <summary>
/// User-defined third-party LLM model entry routed through GravityShift's local OpenAI-compatible gateway.
/// </summary>
public sealed class CustomModelEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>User-chosen display name shown in GravityShift and Antigravity's model picker.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Clean model ID exposed to Antigravity (e.g. "custom-qwen3-coder").</summary>
    public string AliasModelId { get; set; } = string.Empty;

    public CustomProviderKind ProviderKind { get; set; } = CustomProviderKind.OpenAI;

    /// <summary>Upstream API base URL (e.g. https://api.openai.com/v1, https://api.anthropic.com/v1, https://dashscope-intl.aliyuncs.com/compatible-mode/v1).</summary>
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";

    /// <summary>Upstream API key (stored DPAPI-encrypted on disk, never logged).</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Actual upstream model identifier (e.g. gpt-4.1, claude-sonnet-4-20250514, qwen3-coder-plus).</summary>
    public string UpstreamModelId { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public static string GetDefaultBaseUrl(CustomProviderKind kind) => kind switch
    {
        CustomProviderKind.OpenAI => "https://api.openai.com/v1",
        CustomProviderKind.Anthropic => "https://api.anthropic.com/v1",
        CustomProviderKind.DashScope => "https://dashscope-intl.aliyuncs.com/compatible-mode/v1",
        CustomProviderKind.OpenRouter => "https://openrouter.ai/api/v1",
        CustomProviderKind.OllamaLocal => "http://127.0.0.1:11434/v1",
        _ => "https://api.openai.com/v1"
    };

    public static string GetExampleModelId(CustomProviderKind kind) => kind switch
    {
        CustomProviderKind.OpenAI => "gpt-4.1",
        CustomProviderKind.Anthropic => "claude-sonnet-4-20250514",
        CustomProviderKind.DashScope => "qwen3-coder-plus",
        CustomProviderKind.OpenRouter => "anthropic/claude-sonnet-4",
        CustomProviderKind.OllamaLocal => "qwen2.5-coder:14b",
        _ => "gpt-4.1"
    };

    public static string BuildSlug(string displayName, string upstreamModelId)
    {
        var source = string.IsNullOrWhiteSpace(displayName) ? upstreamModelId : displayName;
        if (string.IsNullOrWhiteSpace(source))
            return $"custom-{Guid.NewGuid().ToString("N")[..6]}";

        var chars = source.Trim().ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')
            .ToArray();
        var slug = new string(chars);
        while (slug.Contains("--", StringComparison.Ordinal))
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        slug = slug.Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? $"custom-{Guid.NewGuid().ToString("N")[..6]}" : slug;
    }
}

public sealed class CustomGatewayConfig
{
    public bool IsGatewayEnabled { get; set; } = false;

    public int ListenPort { get; set; } = 24180;

    public string LocalAuthToken { get; set; } = string.Empty;

    public string? DefaultModelAlias { get; set; }

    public List<CustomModelEntry> Models { get; set; } = [];
}

public sealed class GatewayTestResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public long LatencyMs { get; init; }
}

public sealed class QuotaExhaustionEventArgs : EventArgs
{
    public string MatchedSignature { get; init; } = string.Empty;
    public string RawSnippet { get; init; } = string.Empty;
    public DateTimeOffset DetectedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
