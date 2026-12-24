using System.Text.Json.Serialization;

namespace AntigravityAccountSwitcher.Core.Models;

/// <summary>
/// Dynamic dual-window (5h rolling &amp; weekly) quota telemetry sourced from Antigravity upstream groups and models.
/// </summary>
public sealed class AccountQuotaSnapshot
{
    public double Gemini5hPct { get; set; } = 100.0;
    public string? Gemini5hResetIso { get; set; }
    public double GeminiWeeklyPct { get; set; } = 100.0;
    public string? GeminiWeeklyResetIso { get; set; }

    public double Claude5hPct { get; set; } = 100.0;
    public string? Claude5hResetIso { get; set; }
    public double ClaudeWeeklyPct { get; set; } = 100.0;
    public string? ClaudeWeeklyResetIso { get; set; }

    public double Image5hPct { get; set; } = 100.0;
    public string? Image5hResetIso { get; set; }
    public double ImageWeeklyPct { get; set; } = 100.0;
    public string? ImageWeeklyResetIso { get; set; }

    public List<QuotaGroupItem> Groups { get; set; } = [];
    public List<ModelQuotaItem> Models { get; set; } = [];

    public DateTimeOffset? SyncedAtUtc { get; set; }

    [JsonIgnore]
    public QuotaGroupItem? PrimaryGeminiGroup =>
        Groups.FirstOrDefault(g =>
            (g.FiveHour?.BucketId ?? g.Weekly?.BucketId ?? g.GroupName)
                .Contains("gemini", StringComparison.OrdinalIgnoreCase) &&
            !(g.FiveHour?.BucketId ?? g.Weekly?.BucketId ?? g.GroupName)
                .Contains("argon", StringComparison.OrdinalIgnoreCase));

    [JsonIgnore]
    public QuotaGroupItem? PrimaryClaudeGroup =>
        Groups.FirstOrDefault(g =>
        {
            var id = g.FiveHour?.BucketId ?? g.Weekly?.BucketId ?? g.GroupName;
            return id.Contains("3p", StringComparison.OrdinalIgnoreCase) ||
                   id.Contains("claude", StringComparison.OrdinalIgnoreCase);
        });

    [JsonIgnore]
    public double PrimaryGemini5hPct =>
        PrimaryGeminiGroup?.FiveHour?.RemainingPercent ?? Gemini5hPct;

    [JsonIgnore]
    public double PrimaryGeminiWeeklyPct =>
        PrimaryGeminiGroup?.Weekly?.RemainingPercent ?? GeminiWeeklyPct;

    [JsonIgnore]
    public double PrimaryClaude5hPct =>
        PrimaryClaudeGroup?.FiveHour?.RemainingPercent ?? Claude5hPct;

    [JsonIgnore]
    public double PrimaryClaudeWeeklyPct =>
        PrimaryClaudeGroup?.Weekly?.RemainingPercent ?? ClaudeWeeklyPct;

    [JsonIgnore]
    public bool HasClaudeAccess =>
        PrimaryClaudeGroup is not null ||
        Models.Any(m => string.Equals(m.Family, "claude", StringComparison.OrdinalIgnoreCase));

    [JsonIgnore]
    public bool HasNeonOrCarbonAccess =>
        Models.Any(m => m.Family is "neon" or "carbon") ||
        (PrimaryGeminiGroup?.Description?.Contains("Neon", StringComparison.OrdinalIgnoreCase) ?? false) ||
        (PrimaryGeminiGroup?.Description?.Contains("Carbon", StringComparison.OrdinalIgnoreCase) ?? false);

    [JsonIgnore]
    public bool IsGeminiWeeklyDepleted =>
        (PrimaryGeminiGroup?.Weekly is not null && PrimaryGeminiGroup.Weekly.RemainingPercent <= 0.5) ||
        (SyncedAtUtc.HasValue && PrimaryGeminiGroup is null && GeminiWeeklyPct <= 0.5);

    [JsonIgnore]
    public bool IsClaudeWeeklyDepleted =>
        HasClaudeAccess &&
        ((PrimaryClaudeGroup?.Weekly is not null && PrimaryClaudeGroup.Weekly.RemainingPercent <= 0.5) ||
         (SyncedAtUtc.HasValue && PrimaryClaudeGroup is null && ClaudeWeeklyPct <= 0.5));

    [JsonIgnore]
    public bool HasGeminiWeeklyInfo =>
        PrimaryGeminiGroup?.Weekly is not null || SyncedAtUtc.HasValue;

    [JsonIgnore]
    public bool HasClaudeWeeklyInfo =>
        HasClaudeAccess && (PrimaryClaudeGroup?.Weekly is not null || SyncedAtUtc.HasValue);

    /// <summary>
    /// Weekly quota threshold (%) at or below which the weekly cap restricts the displayed 5-hour quota.
    /// When weekly quota is above 5% (e.g., 30% weekly with 100% 5h), the true 5-hour quota is displayed.
    /// </summary>
    public const double WeeklyCapThresholdPct = 5.0;

    public static bool ShouldCapFiveHourByWeekly(double fiveHourPct, double? weeklyPct) =>
        weeklyPct.HasValue && weeklyPct.Value <= WeeklyCapThresholdPct && weeklyPct.Value < fiveHourPct;

    public static double ComputeEffectiveFiveHourPct(double fiveHourPct, double? weeklyPct, bool isWeeklyDepleted = false)
    {
        if (isWeeklyDepleted || (weeklyPct.HasValue && weeklyPct.Value <= 0.5))
            return 0.0;

        return ShouldCapFiveHourByWeekly(fiveHourPct, weeklyPct)
            ? weeklyPct!.Value
            : fiveHourPct;
    }

    [JsonIgnore]
    public bool IsGeminiWeeklyCapped =>
        !IsGeminiWeeklyDepleted && HasGeminiWeeklyInfo && ShouldCapFiveHourByWeekly(PrimaryGemini5hPct, PrimaryGeminiWeeklyPct);

    [JsonIgnore]
    public bool IsClaudeWeeklyCapped =>
        HasClaudeAccess && !IsClaudeWeeklyDepleted && HasClaudeWeeklyInfo && ShouldCapFiveHourByWeekly(PrimaryClaude5hPct, PrimaryClaudeWeeklyPct);

    [JsonIgnore]
    public double EffectiveGeminiPct =>
        ComputeEffectiveFiveHourPct(
            PrimaryGemini5hPct,
            HasGeminiWeeklyInfo ? PrimaryGeminiWeeklyPct : null,
            IsGeminiWeeklyDepleted);

    [JsonIgnore]
    public double EffectiveClaudePct =>
        !HasClaudeAccess
            ? 0.0
            : ComputeEffectiveFiveHourPct(
                PrimaryClaude5hPct,
                HasClaudeWeeklyInfo ? PrimaryClaudeWeeklyPct : null,
                IsClaudeWeeklyDepleted);

    [JsonIgnore]
    public double EffectiveWeeklyPct
    {
        get
        {
            if (IsWeeklyExhausted)
                return 0.0;

            if (HasClaudeAccess)
                return Math.Round((PrimaryGeminiWeeklyPct + PrimaryClaudeWeeklyPct) / 2.0, 1);

            return Math.Round(PrimaryGeminiWeeklyPct, 1);
        }
    }

    [JsonIgnore]
    public bool IsWeeklyExhausted => IsGeminiWeeklyDepleted && (!HasClaudeAccess || IsClaudeWeeklyDepleted);

    [JsonIgnore]
    public bool IsAnyWeeklyExhausted => IsGeminiWeeklyDepleted || IsClaudeWeeklyDepleted;

    [JsonIgnore]
    public string? NextWeeklyResetIso =>
        PrimaryGeminiGroup?.Weekly?.ResetTimeIso ??
        GeminiWeeklyResetIso ??
        PrimaryClaudeGroup?.Weekly?.ResetTimeIso ??
        ClaudeWeeklyResetIso;

    [JsonIgnore]
    public double OverallHealthPct
    {
        get
        {
            if (IsWeeklyExhausted)
                return 0.0;

            if (Groups.Count > 0)
            {
                var usableValues = Groups.Select(g =>
                {
                    if (g.Weekly is not null && g.Weekly.RemainingPercent <= 0.5)
                        return 0.0;

                    var fiveH = g.FiveHour?.RemainingPercent ?? g.Weekly?.RemainingPercent ?? 0.0;
                    return ComputeEffectiveFiveHourPct(fiveH, g.Weekly?.RemainingPercent);
                }).ToList();

                return Math.Round(usableValues.Average(), 1);
            }

            if (HasClaudeAccess)
                return Math.Round((EffectiveGeminiPct + EffectiveClaudePct) / 2.0, 1);

            return Math.Round(EffectiveGeminiPct, 1);
        }
    }
}

public sealed class QuotaGroupItem
{
    public string GroupName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public QuotaBucketItem? FiveHour { get; set; }
    public QuotaBucketItem? Weekly { get; set; }
}

public sealed class QuotaBucketItem
{
    public string BucketId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Window { get; set; } = string.Empty;
    public double RemainingPercent { get; set; } = 100.0;
    public string? ResetTimeIso { get; set; }
    public string? Description { get; set; }
}

public sealed class ModelQuotaItem
{
    public string ModelId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Family { get; set; } = "other";
    public double RemainingPercent { get; set; } = 100.0;
    public string? ResetTimeIso { get; set; }
    public double? WeeklyRemainingPercent { get; set; }
    public string? WeeklyResetTimeIso { get; set; }
    public int? ContextLength { get; set; }
    public int? MaxOutputTokens { get; set; }
    public bool? SupportsThinking { get; set; }
}
