using System.Globalization;
using System.Text.RegularExpressions;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AntigravityAccountSwitcher.ViewModels;

/// <summary>
/// Dynamic dual-window (5h rolling + Weekly) quota card built directly from upstream QuotaGroupItem entries.
/// </summary>
public sealed class QuotaFamilyCardItem
{
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;

    public Visibility FiveHourVisibility { get; init; } = Visibility.Visible;
    public string FiveHourLabel { get; init; } = string.Empty;
    public double FiveHourPct { get; init; }
    public string FiveHourPctText { get; init; } = string.Empty;
    public string FiveHourResetText { get; init; } = string.Empty;
    public SolidColorBrush FiveHourBarBrush { get; init; } = new(Color.FromArgb(255, 16, 185, 129));

    public Visibility WeeklyVisibility { get; init; } = Visibility.Visible;
    public string WeeklyLabel { get; init; } = string.Empty;
    public double WeeklyPct { get; init; }
    public string WeeklyPctText { get; init; } = string.Empty;
    public string WeeklyResetText { get; init; } = string.Empty;
    public SolidColorBrush WeeklyBarBrush { get; init; } = new(Color.FromArgb(255, 16, 185, 129));

    public SolidColorBrush AccentBrush { get; init; } = new(Color.FromArgb(255, 6, 182, 212));
}

/// <summary>
/// Clean grouped model family card (e.g. Gemini Neon, Gemini Carbon, Gemini Helium, Gemini Hydrogen,
/// Claude Opus 5.5, Claude Sonnet 5.5, Nano Banana 3, Gemini Flash).
/// </summary>
public sealed class ModelFamilySummaryItem
{
    public string Name { get; init; } = string.Empty;
    public string TiersText { get; init; } = string.Empty;
    public string BadgeText { get; init; } = string.Empty;
    public double RemainingPct { get; init; }
    public string RemainingPctText { get; init; } = string.Empty;
    public string ResetText { get; init; } = string.Empty;
    public SolidColorBrush BarBrush { get; init; } = new(Color.FromArgb(255, 16, 185, 129));
    public SolidColorBrush BadgeBackground { get; init; } = new(Color.FromArgb(40, 6, 182, 212));
    public SolidColorBrush AccentBrush { get; init; } = new(Color.FromArgb(255, 34, 211, 238));
}

/// <summary>
/// Formatted per-model quota item displayed inside the expandable sub-model list.
/// </summary>
public sealed class ModelQuotaDisplayItem
{
    public string ModelId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string FamilyBadge { get; init; } = string.Empty;
    public double FiveHourPct { get; init; }
    public string FiveHourText { get; init; } = string.Empty;
    public string WeeklyText { get; init; } = string.Empty;
    public string ResetText { get; init; } = string.Empty;
    public SolidColorBrush BarBrush { get; init; } = new(Color.FromArgb(255, 16, 185, 129));
    public SolidColorBrush BadgeBrush { get; init; } = new(Color.FromArgb(40, 6, 182, 212));
}

public sealed class FleetModelQuotaCard
{
    public string FamilyKey { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string AvgPctText { get; init; } = "—";
    public double AvgPct { get; init; }
    public string CoverageText { get; init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; init; } = new(Color.FromArgb(255, 34, 211, 238));
    public SolidColorBrush BarBrush { get; init; } = new(Color.FromArgb(255, 16, 185, 129));
}

public sealed class AccountGroupSection
{
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public int Count { get; init; }
    public string CountText => $"{Count}";
    public SolidColorBrush AccentBrush { get; init; } = new(Color.FromArgb(255, 34, 211, 238));
    public IReadOnlyList<AccountCardViewModel> Accounts { get; init; } = [];
}

/// <summary>
/// Presentation wrapper for an AccountProfile supporting Master-Detail selection,
/// live Antigravity desktop matching, dynamic upstream quota pool cards, and live model families.
/// </summary>
public sealed partial class AccountCardViewModel : ObservableObject
{
    private static readonly Regex TierSuffixRegex = new(@"\s*\((Low|Medium|High|XHigh|Thinking)\)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public AccountProfile Model { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListItemBackground))]
    [NotifyPropertyChangedFor(nameof(ListItemBorderBrush))]
    private bool _isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DesktopActiveBadgeText))]
    private bool _isLiveDesktopActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DesktopActiveBadgeText))]
    private bool _isDesktopAppActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DesktopActiveBadgeText))]
    private bool _isIdeActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActionEnabled))]
    [NotifyPropertyChangedFor(nameof(IsSwitchActionEnabled))]
    private bool _isParentBusy;

    public bool IsActionEnabled => !IsParentBusy;
    public bool IsSwitchActionEnabled => !IsParentBusy && !IsActive;

    public AccountCardViewModel(AccountProfile model)
    {
        Model = model;
        Refresh();
    }

    public Guid Id => Model.Id;
    public string Label => string.IsNullOrWhiteSpace(Model.Label) ? Model.Email : Model.Label;
    public string GroupName => Model.GroupName?.Trim() ?? string.Empty;
    public bool HasGroupName => !string.IsNullOrWhiteSpace(GroupName);
    public string Email => Model.Email;
    public string AvatarInitial => string.IsNullOrWhiteSpace(Label) ? "A" : Label.Trim()[..1].ToUpperInvariant();
    public string TierName => string.IsNullOrWhiteSpace(Model.TierName) ? "Standard" : Model.TierName;
    public SubscriptionPlanKind PlanKind => Model.PlanKind;
    public bool IsWeeklyExhausted => Model.Quotas.IsWeeklyExhausted;

    public string PlanBadgeShortText => Model.PlanKind switch
    {
        SubscriptionPlanKind.PaidUltra => LocalizationService.Instance.Get("PlanBadgeUltra"),
        SubscriptionPlanKind.PaidPro => LocalizationService.Instance.Get("PlanBadgePro"),
        SubscriptionPlanKind.Trial => LocalizationService.Instance.Get("PlanBadgeTrial"),
        _ => LocalizationService.Instance.Get("PlanBadgeFree")
    };

    public string PlanBadgeHeroText => $"{PlanBadgeShortText} • {TierName}";

    public SolidColorBrush PlanBadgeBackground => Model.PlanKind switch
    {
        SubscriptionPlanKind.PaidUltra => new SolidColorBrush(Color.FromArgb(48, 168, 85, 247)),
        SubscriptionPlanKind.PaidPro => new SolidColorBrush(Color.FromArgb(42, 16, 185, 129)),
        SubscriptionPlanKind.Trial => new SolidColorBrush(Color.FromArgb(44, 129, 140, 248)),
        _ => new SolidColorBrush(Color.FromArgb(40, 100, 116, 139))
    };

    public SolidColorBrush PlanBadgeForeground => Model.PlanKind switch
    {
        SubscriptionPlanKind.PaidUltra => new SolidColorBrush(Color.FromArgb(255, 192, 132, 252)),
        SubscriptionPlanKind.PaidPro => new SolidColorBrush(Color.FromArgb(255, 16, 185, 129)),
        SubscriptionPlanKind.Trial => new SolidColorBrush(Color.FromArgb(255, 129, 140, 248)),
        _ => new SolidColorBrush(Color.FromArgb(255, 148, 163, 184))
    };

    public string WeeklyExhaustedBannerText =>
        LocalizationService.Instance.Format("WeeklyExhaustedBannerDesc", FormatResetCountdown(Model.Quotas.NextWeeklyResetIso));

    public AccountStatus Status => Model.Status;
    public AccountHealthCategory HealthCategory => Model.HealthCategory;
    public bool IsDeadOrRevoked => Model.IsDeadOrRevoked;
    public bool IsActive => Model.Status == AccountStatus.Active;
    public bool IsStandbyActionVisible => !IsActive;
    public string? LastError => Model.LastError;
    public bool HasError => !string.IsNullOrWhiteSpace(Model.LastError);
    public bool RequiresValidation => Model.RequiresValidation ||
        (!string.IsNullOrWhiteSpace(Model.LastError) &&
         Model.LastError.Contains("VALIDATION_REQUIRED", StringComparison.OrdinalIgnoreCase));
    public bool HasNonValidationError => HasError && !RequiresValidation;
    public string? ValidationUrl => Model.ValidationUrl;

    public double OverallHealthPct => Model.Quotas.OverallHealthPct;
    public string OverallHealthText => $"%{OverallHealthPct:F0}";
    public string OverallScoreSubtitle => LocalizationService.Instance.IsTurkish ? "5s Ort." : "5h Avg";
    public SolidColorBrush OverallHealthBrush => GetQuotaBrush(OverallHealthPct);

    // Compact left-rail mini quota chips for the live pools (weekly limit caps/blocks 5h availability)
    public string Gemini5hShortText => Model.Quotas.IsGeminiWeeklyDepleted
        ? $"Gemini %0 ({LocalizationService.Instance.Get("WeeklyBlockedShortTag")})"
        : Model.Quotas.IsGeminiWeeklyCapped
            ? $"Gemini %{Model.Quotas.EffectiveGeminiPct:F0} ({LocalizationService.Instance.Get("WeeklyBlockedShortTag")})"
            : $"Gemini %{Model.Quotas.EffectiveGeminiPct:F0}";

    public string Claude5hShortText => !Model.Quotas.HasClaudeAccess
        ? "Claude —"
        : Model.Quotas.IsClaudeWeeklyDepleted
            ? $"Claude %0 ({LocalizationService.Instance.Get("WeeklyBlockedShortTag")})"
            : Model.Quotas.IsClaudeWeeklyCapped
                ? $"Claude %{Model.Quotas.EffectiveClaudePct:F0} ({LocalizationService.Instance.Get("WeeklyBlockedShortTag")})"
                : $"Claude %{Model.Quotas.EffectiveClaudePct:F0}";

    public SolidColorBrush GeminiShortBrush => Model.Quotas.IsGeminiWeeklyDepleted
        ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
        : GetQuotaBrush(Model.Quotas.EffectiveGeminiPct);

    public SolidColorBrush ClaudeShortBrush => !Model.Quotas.HasClaudeAccess
        ? new SolidColorBrush(Color.FromArgb(255, 100, 116, 139))
        : Model.Quotas.IsClaudeWeeklyDepleted
            ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
            : GetQuotaBrush(Model.Quotas.EffectiveClaudePct);

    public IReadOnlyList<QuotaFamilyCardItem> QuotaPoolCards { get; private set; } = [];
    public IReadOnlyList<ModelFamilySummaryItem> ModelFamiliesSummary { get; private set; } = [];
    public IReadOnlyList<ModelQuotaDisplayItem> SubModels { get; private set; } = [];
    public bool HasModelFamilies => ModelFamiliesSummary.Count > 0;
    public string SubModelsHeader => $"{LocalizationService.Instance.Get("SubModelsExpanderTitle")} ({SubModels.Count})";

    public string DesktopActiveBadgeText
    {
        get
        {
            var loc = LocalizationService.Instance;
            if (IsDesktopAppActive && IsIdeActive)
                return loc.Get("BadgeBothActive");
            if (IsIdeActive && !IsDesktopAppActive)
                return loc.Get("BadgeIdeActive");
            if (IsDesktopAppActive)
                return loc.Get("BadgeAppActive");
            return loc.Get("BadgeDesktopActive");
        }
    }

    public SolidColorBrush ListItemBackground => IsSelected
        ? new SolidColorBrush(Color.FromArgb(46, 6, 182, 212))
        : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));

    public SolidColorBrush ListItemBorderBrush => IsSelected
        ? new SolidColorBrush(Color.FromArgb(200, 34, 211, 238))
        : new SolidColorBrush(Color.FromArgb(45, 100, 116, 139));

    public string TokenStatusText
    {
        get
        {
            var loc = LocalizationService.Instance;
            if (Model.Status is AccountStatus.AuthError or AccountStatus.Expired || string.IsNullOrWhiteSpace(Model.RefreshToken))
                return loc.Get("TokenError");

            if (Model.TokenExpiresAtUtc <= DateTimeOffset.UtcNow)
                return loc.Get("TokenNeedsRefresh");

            if (Model.HasNativeDesktopCredential)
                return loc.Get("TokenHealthyNative");

            return loc.Get("TokenHealthy");
        }
    }

    public SolidColorBrush TokenStatusBrush => Model.Status is AccountStatus.AuthError or AccountStatus.Expired || string.IsNullOrWhiteSpace(Model.RefreshToken)
        ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
        : new SolidColorBrush(Color.FromArgb(255, 16, 185, 129));

    public string StatusText => Model.Status switch
    {
        _ when Model.HealthCategory == AccountHealthCategory.TosViolation => LocalizationService.Instance.Get("StatusTosViolation"),
        _ when Model.IsDeadOrRevoked => LocalizationService.Instance.Get("StatusAccountDead"),
        _ when IsWeeklyExhausted => LocalizationService.Instance.Get("StatusWeeklyDepleted"),
        AccountStatus.Active => LocalizationService.Instance.Get("StatusActive"),
        _ when RequiresValidation => LocalizationService.Instance.Get("StatusVerify"),
        AccountStatus.Standby => LocalizationService.Instance.Get("StatusStandby"),
        AccountStatus.CoolingDown => LocalizationService.Instance.Get("StatusCoolingDown"),
        AccountStatus.Expired => LocalizationService.Instance.Get("StatusExpired"),
        AccountStatus.AuthError => LocalizationService.Instance.Get("StatusAuthError"),
        _ => Model.Status.ToString().ToUpperInvariant()
    };

    public string LastSyncDisplay => Model.LastSyncAtUtc.HasValue
        ? Model.LastSyncAtUtc.Value.ToLocalTime().ToString("HH:mm:ss")
        : LocalizationService.Instance.Get("NeverSynced");

    public SolidColorBrush StatusBadgeBrush => Model.Status switch
    {
        _ when IsWeeklyExhausted => new SolidColorBrush(Color.FromArgb(48, 239, 68, 68)),
        AccountStatus.Active => new SolidColorBrush(Color.FromArgb(42, 16, 185, 129)),
        _ when RequiresValidation => new SolidColorBrush(Color.FromArgb(46, 245, 158, 11)),
        AccountStatus.Standby => new SolidColorBrush(Color.FromArgb(35, 6, 182, 212)),
        AccountStatus.CoolingDown => new SolidColorBrush(Color.FromArgb(42, 245, 158, 11)),
        _ => new SolidColorBrush(Color.FromArgb(42, 239, 68, 68))
    };

    public SolidColorBrush StatusBadgeTextBrush => Model.Status switch
    {
        _ when IsWeeklyExhausted => new SolidColorBrush(Color.FromArgb(255, 239, 68, 68)),
        AccountStatus.Active => new SolidColorBrush(Color.FromArgb(255, 16, 185, 129)),
        _ when RequiresValidation => new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
        AccountStatus.Standby => new SolidColorBrush(Color.FromArgb(255, 34, 211, 238)),
        AccountStatus.CoolingDown => new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
        _ => new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
    };

    public string ActionButtonText => IsActive
        ? LocalizationService.Instance.Get("BtnActiveNow")
        : LocalizationService.Instance.Get("BtnSwitchAccount");

    public string LastSyncLabel => LocalizationService.Instance.Get("LastSyncLabel");
    public string SyncToolTip => LocalizationService.Instance.Get("BtnSyncAccount");
    public string RemoveToolTip => LocalizationService.Instance.Get("BtnDeleteAccount");
    public string RenameMenuText => LocalizationService.Instance.Get("ContextRenameAccount");
    public string SwitchMenuText => LocalizationService.Instance.Get("BtnSwitchAccount");
    public string CopyEmailMenuText => LocalizationService.Instance.Get("ContextCopyEmail");
    public string ReauthMenuText => LocalizationService.Instance.Get("BtnReauth");

    // Per-model-family live quota matrix cells for the Fleet Overview Dashboard
    public double? GetFamilyEffectivePct(string family)
    {
        var matches = Model.Quotas.Models
            .Where(m => !QuotaService.IsInternalUtilityModel(m.ModelId) &&
                        string.Equals(m.Family, family, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matches.Count == 0)
            return null;

        var isBlocked = string.Equals(family, "claude", StringComparison.OrdinalIgnoreCase)
            ? Model.Quotas.IsClaudeWeeklyDepleted
            : Model.Quotas.IsGeminiWeeklyDepleted;

        if (isBlocked)
            return 0.0;

        var fiveHourFamilyPct = matches.Min(m => m.RemainingPercent);
        var poolWeeklyPct = GetPoolWeeklyPct(family);
        var effective = poolWeeklyPct.HasValue
            ? Math.Min(fiveHourFamilyPct, poolWeeklyPct.Value)
            : fiveHourFamilyPct;

        return Math.Round(effective, 1);
    }

    private double? GetPoolWeeklyPct(string family)
    {
        if (string.Equals(family, "claude", StringComparison.OrdinalIgnoreCase))
        {
            return Model.Quotas.PrimaryClaudeGroup?.Weekly?.RemainingPercent
                   ?? (Model.Quotas.SyncedAtUtc.HasValue && Model.Quotas.HasClaudeAccess
                       ? Model.Quotas.ClaudeWeeklyPct
                       : null);
        }

        return Model.Quotas.PrimaryGeminiGroup?.Weekly?.RemainingPercent
               ?? (Model.Quotas.SyncedAtUtc.HasValue
                   ? Model.Quotas.GeminiWeeklyPct
                   : null);
    }

    public string NeonPctText => FormatFamilyPct("neon");
    public SolidColorBrush NeonBrush => GetFamilyCellBrush("neon");
    public string CarbonPctText => FormatFamilyPct("carbon");
    public SolidColorBrush CarbonBrush => GetFamilyCellBrush("carbon");
    public string HeliumPctText => FormatFamilyPct("helium");
    public SolidColorBrush HeliumBrush => GetFamilyCellBrush("helium");
    public string HydrogenPctText => FormatFamilyPct("hydrogen");
    public SolidColorBrush HydrogenBrush => GetFamilyCellBrush("hydrogen");
    public string ClaudeCellPctText => FormatFamilyPct("claude");
    public SolidColorBrush ClaudeCellBrush => GetFamilyCellBrush("claude");
    public string ImageCellPctText => FormatFamilyPct("image");
    public SolidColorBrush ImageCellBrush => GetFamilyCellBrush("image");
    public string FlashCellPctText => FormatFamilyPct("flash");
    public SolidColorBrush FlashCellBrush => GetFamilyCellBrush("flash");

    public string GeminiWeeklyText => Model.Quotas.PrimaryGeminiGroup?.Weekly is not null || Model.Quotas.SyncedAtUtc.HasValue
        ? $"G: %{Model.Quotas.PrimaryGeminiWeeklyPct:F0}"
        : "G: —";
    public SolidColorBrush GeminiWeeklyBrush => Model.Quotas.PrimaryGeminiGroup?.Weekly is not null || Model.Quotas.SyncedAtUtc.HasValue
        ? GetQuotaBrush(Model.Quotas.PrimaryGeminiWeeklyPct)
        : new SolidColorBrush(Color.FromArgb(255, 100, 116, 139));

    public string ClaudeWeeklyText => Model.Quotas.HasClaudeAccess
        ? $"C: %{Model.Quotas.PrimaryClaudeWeeklyPct:F0}"
        : "C: —";
    public SolidColorBrush ClaudeWeeklyBrush => Model.Quotas.HasClaudeAccess
        ? GetQuotaBrush(Model.Quotas.PrimaryClaudeWeeklyPct)
        : new SolidColorBrush(Color.FromArgb(255, 100, 116, 139));

    private string FormatFamilyPct(string family)
    {
        var val = GetFamilyEffectivePct(family);
        return val.HasValue ? $"%{val.Value:F0}" : "—";
    }

    private SolidColorBrush GetFamilyCellBrush(string family)
    {
        var val = GetFamilyEffectivePct(family);
        return val.HasValue
            ? GetQuotaBrush(val.Value)
            : new SolidColorBrush(Color.FromArgb(255, 100, 116, 139));
    }

    public void Refresh()
    {
        BuildDynamicQuotaPoolCards();
        BuildModelFamiliesSummary();
        BuildSubModels();
        OnPropertyChanged(string.Empty);
    }

    private void BuildDynamicQuotaPoolCards()
    {
        var q = Model.Quotas;
        var loc = LocalizationService.Instance;
        var fiveHLabel = loc.Get("Window5hLong");
        var weeklyLabel = loc.Get("WindowWeeklyLong");
        var isTr = loc.IsTurkish;

        var cards = new List<QuotaFamilyCardItem>();

        if (q.Groups.Count > 0)
        {
            foreach (var grp in q.Groups)
            {
                var rawId = (grp.FiveHour?.BucketId ?? grp.Weekly?.BucketId ?? grp.GroupName).ToLowerInvariant();
                var title = grp.GroupName;
                Color accent;

                if (rawId.Contains("3p") || rawId.Contains("claude"))
                {
                    title = loc.Get("PoolClaudeTitle");
                    accent = Color.FromArgb(255, 129, 140, 248); // Indigo-Violet
                }
                else if (rawId.Contains("gemini"))
                {
                    title = loc.Get("PoolGeminiTitle");
                    accent = Color.FromArgb(255, 34, 211, 238); // Cyan
                }
                else
                {
                    accent = Color.FromArgb(255, 16, 185, 129); // Emerald
                }

                var subtitle = CleanGroupDescription(grp.Description);
                var fiveH = grp.FiveHour?.RemainingPercent ?? 100.0;
                var weekly = grp.Weekly?.RemainingPercent ?? 100.0;
                var isWeeklyBlocked = grp.Weekly is not null && grp.Weekly.RemainingPercent <= 0.5;
                var isWeeklyCapped = !isWeeklyBlocked && grp.Weekly is not null && weekly < fiveH;
                var displayedFiveH = isWeeklyBlocked ? 0.0 : (isWeeklyCapped ? weekly : fiveH);
                var fiveHText = isWeeklyBlocked
                    ? $"%{fiveH:F0} • {loc.Get("WeeklyBlockedPoolTag")}"
                    : isWeeklyCapped
                        ? $"%{displayedFiveH:F0} • {loc.Get("WeeklyCapPoolTag")}"
                        : $"%{fiveH:F1}";

                cards.Add(new QuotaFamilyCardItem
                {
                    Title = title,
                    Subtitle = subtitle,
                    FiveHourVisibility = grp.FiveHour is not null ? Visibility.Visible : Visibility.Collapsed,
                    FiveHourLabel = fiveHLabel,
                    FiveHourPct = displayedFiveH,
                    FiveHourPctText = fiveHText,
                    FiveHourResetText = FormatResetCountdown(grp.FiveHour?.ResetTimeIso),
                    FiveHourBarBrush = isWeeklyBlocked
                        ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
                        : GetQuotaBrush(displayedFiveH),
                    WeeklyVisibility = grp.Weekly is not null ? Visibility.Visible : Visibility.Collapsed,
                    WeeklyLabel = weeklyLabel,
                    WeeklyPct = weekly,
                    WeeklyPctText = $"%{weekly:F1}",
                    WeeklyResetText = FormatResetCountdown(grp.Weekly?.ResetTimeIso),
                    WeeklyBarBrush = GetQuotaBrush(weekly),
                    AccentBrush = isWeeklyBlocked
                        ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
                        : new SolidColorBrush(accent)
                });
            }
        }
        else
        {
            // Fallback when quota summary returned no groups (e.g. before first sync or VALIDATION_REQUIRED)
            var liveGeminiFamilies = Model.Quotas.Models
                .Where(m => m.Family is not ("claude" or "image"))
                .Select(m => StripTierSuffix(m.DisplayName))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4)
                .ToList();

            var geminiSubtitle = liveGeminiFamilies.Count > 0
                ? string.Join(", ", liveGeminiFamilies)
                : (isTr ? "Gemini modelleri (senkronizasyon bekleniyor)" : "Gemini models (pending sync)");

            var gemBlocked = q.IsGeminiWeeklyDepleted;
            var gemCapped = !gemBlocked && q.SyncedAtUtc.HasValue && q.GeminiWeeklyPct < q.Gemini5hPct;
            var gemDisplayedFiveH = gemBlocked ? 0.0 : (gemCapped ? q.GeminiWeeklyPct : q.Gemini5hPct);
            var gemFiveHText = gemBlocked
                ? $"%{q.Gemini5hPct:F0} • {loc.Get("WeeklyBlockedPoolTag")}"
                : gemCapped
                    ? $"%{gemDisplayedFiveH:F0} • {loc.Get("WeeklyCapPoolTag")}"
                    : $"%{q.Gemini5hPct:F1}";

            cards.Add(new QuotaFamilyCardItem
            {
                Title = loc.Get("PoolGeminiTitle"),
                Subtitle = geminiSubtitle,
                FiveHourLabel = fiveHLabel,
                FiveHourPct = gemDisplayedFiveH,
                FiveHourPctText = gemFiveHText,
                FiveHourResetText = FormatResetCountdown(q.Gemini5hResetIso),
                FiveHourBarBrush = gemBlocked
                    ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
                    : GetQuotaBrush(gemDisplayedFiveH),
                WeeklyLabel = weeklyLabel,
                WeeklyPct = q.GeminiWeeklyPct,
                WeeklyPctText = $"%{q.GeminiWeeklyPct:F1}",
                WeeklyResetText = FormatResetCountdown(q.GeminiWeeklyResetIso),
                WeeklyBarBrush = GetQuotaBrush(q.GeminiWeeklyPct),
                AccentBrush = gemBlocked
                    ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
                    : new SolidColorBrush(Color.FromArgb(255, 34, 211, 238))
            });

            if (q.HasClaudeAccess)
            {
                var claudeBlocked = q.IsClaudeWeeklyDepleted;
                var claudeCapped = !claudeBlocked && q.SyncedAtUtc.HasValue && q.ClaudeWeeklyPct < q.Claude5hPct;
                var claudeDisplayedFiveH = claudeBlocked ? 0.0 : (claudeCapped ? q.ClaudeWeeklyPct : q.Claude5hPct);
                var claudeFiveHText = claudeBlocked
                    ? $"%{q.Claude5hPct:F0} • {loc.Get("WeeklyBlockedPoolTag")}"
                    : claudeCapped
                        ? $"%{claudeDisplayedFiveH:F0} • {loc.Get("WeeklyCapPoolTag")}"
                        : $"%{q.Claude5hPct:F1}";

                cards.Add(new QuotaFamilyCardItem
                {
                    Title = loc.Get("PoolClaudeTitle"),
                    Subtitle = "Claude Opus 5.5, Claude Sonnet 5.5",
                    FiveHourLabel = fiveHLabel,
                    FiveHourPct = claudeDisplayedFiveH,
                    FiveHourPctText = claudeFiveHText,
                    FiveHourResetText = FormatResetCountdown(q.Claude5hResetIso),
                    FiveHourBarBrush = claudeBlocked
                        ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
                        : GetQuotaBrush(claudeDisplayedFiveH),
                    WeeklyLabel = weeklyLabel,
                    WeeklyPct = q.ClaudeWeeklyPct,
                    WeeklyPctText = $"%{q.ClaudeWeeklyPct:F1}",
                    WeeklyResetText = FormatResetCountdown(q.ClaudeWeeklyResetIso),
                    WeeklyBarBrush = GetQuotaBrush(q.ClaudeWeeklyPct),
                    AccentBrush = claudeBlocked
                        ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
                        : new SolidColorBrush(Color.FromArgb(255, 129, 140, 248))
                });
            }
        }

        QuotaPoolCards = cards;
    }

    private void BuildModelFamiliesSummary()
    {
        var liveModels = Model.Quotas.Models
            .Where(m => !QuotaService.IsInternalUtilityModel(m.ModelId))
            .ToList();

        if (liveModels.Count == 0)
        {
            ModelFamiliesSummary = [];
            return;
        }

        static int TierSortOrder(string tier) => tier.ToLowerInvariant() switch
        {
            "low" => 0,
            "medium" => 1,
            "high" => 2,
            "xhigh" => 3,
            "thinking" => 4,
            _ => 5
        };

        var grouped = liveModels
            .GroupBy(m => StripTierSuffix(m.DisplayName), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                var tiers = g
                    .Select(m => ExtractTierSuffix(m.DisplayName))
                    .Where(t => !string.IsNullOrWhiteSpace(t))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(TierSortOrder)
                    .ToList();

                var minPct = g.Min(m => m.RemainingPercent);
                var family = first.Family;
                var isDepleted = string.Equals(family, "claude", StringComparison.OrdinalIgnoreCase)
                    ? Model.Quotas.IsClaudeWeeklyDepleted
                    : Model.Quotas.IsGeminiWeeklyDepleted;
                var poolWeeklyPct = GetPoolWeeklyPct(family);
                var effectivePct = isDepleted
                    ? 0.0
                    : poolWeeklyPct.HasValue
                        ? Math.Min(minPct, poolWeeklyPct.Value)
                        : minPct;

                var reset = g.Select(m => m.ResetTimeIso).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));
                var accent = GetFamilyAccentColor(family);

                return new
                {
                    Order = GetFamilySortOrder(family),
                    Item = new ModelFamilySummaryItem
                    {
                        Name = g.Key,
                        TiersText = tiers.Count > 0 ? string.Join(" • ", tiers) : first.ModelId,
                        BadgeText = GetFamilyBadge(family),
                        RemainingPct = effectivePct,
                        RemainingPctText = $"%{effectivePct:F0}",
                        ResetText = FormatResetCountdown(reset),
                        BarBrush = GetQuotaBrush(effectivePct),
                        BadgeBackground = new SolidColorBrush(Color.FromArgb(38, accent.R, accent.G, accent.B)),
                        AccentBrush = new SolidColorBrush(accent)
                    }
                };
            })
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Item)
            .ToList();

        ModelFamiliesSummary = grouped;
    }

    private void BuildSubModels()
    {
        var isTr = LocalizationService.Instance.IsTurkish;
        var fiveHPrefix = isTr ? "5s:" : "5h:";
        var wkPrefix = isTr ? "Hafta:" : "Wk:";

        SubModels = Model.Quotas.Models
            .Where(m => !QuotaService.IsInternalUtilityModel(m.ModelId))
            .OrderBy(m => GetFamilySortOrder(m.Family))
            .ThenBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(m =>
            {
                var accent = GetFamilyAccentColor(m.Family);
                return new ModelQuotaDisplayItem
                {
                    ModelId = m.ModelId,
                    DisplayName = m.DisplayName,
                    FamilyBadge = GetFamilyBadge(m.Family),
                    FiveHourPct = m.RemainingPercent,
                    FiveHourText = $"{fiveHPrefix} %{m.RemainingPercent:F1}",
                    WeeklyText = m.WeeklyRemainingPercent.HasValue ? $"{wkPrefix} %{m.WeeklyRemainingPercent.Value:F1}" : string.Empty,
                    ResetText = FormatResetCountdown(m.ResetTimeIso),
                    BarBrush = GetQuotaBrush(m.RemainingPercent),
                    BadgeBrush = new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B))
                };
            })
            .ToList();
    }

    private static string CleanGroupDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return string.Empty;

        const string prefix = "Models within this group:";
        var trimmed = description.Trim();
        return trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? trimmed[prefix.Length..].Trim()
            : trimmed;
    }

    private static string StripTierSuffix(string displayName) =>
        TierSuffixRegex.Replace(displayName ?? string.Empty, string.Empty).Trim();

    private static string ExtractTierSuffix(string displayName)
    {
        var match = TierSuffixRegex.Match(displayName ?? string.Empty);
        return match.Success ? match.Groups[1].Value : string.Empty;
    }

    private static int GetFamilySortOrder(string family) => family switch
    {
        "neon" => 0,
        "carbon" => 1,
        "helium" => 2,
        "hydrogen" => 3,
        "claude" => 4,
        "image" => 5,
        "pro" => 6,
        "flash" => 7,
        _ => 8
    };

    private static string GetFamilyBadge(string family) => family switch
    {
        "neon" => "NEON",
        "carbon" => "CARBON",
        "helium" => "HELIUM",
        "hydrogen" => "HYDROGEN",
        "claude" => "CLAUDE",
        "image" => LocalizationService.Instance.IsTurkish ? "GÖRSEL" : "IMAGE",
        "pro" => "PRO",
        "flash" => "FLASH",
        _ => "MODEL"
    };

    private static Color GetFamilyAccentColor(string family) => family switch
    {
        "neon" => Color.FromArgb(255, 34, 211, 238),     // Cyan
        "carbon" => Color.FromArgb(255, 56, 189, 248),   // Sky
        "helium" => Color.FromArgb(255, 45, 212, 191),   // Teal
        "hydrogen" => Color.FromArgb(255, 16, 185, 129), // Emerald
        "claude" => Color.FromArgb(255, 129, 140, 248),  // Indigo-Violet
        "image" => Color.FromArgb(255, 245, 158, 11),    // Amber
        "pro" => Color.FromArgb(255, 52, 211, 153),      // Mint
        "flash" => Color.FromArgb(255, 96, 165, 250),    // Blue
        _ => Color.FromArgb(255, 148, 163, 184)          // Slate
    };

    private static SolidColorBrush GetQuotaBrush(double pct)
    {
        if (pct >= 50.0)
            return new SolidColorBrush(Color.FromArgb(255, 16, 185, 129));
        if (pct >= 20.0)
            return new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
        return new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
    }

    private static string FormatResetCountdown(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso) ||
            !DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var resetAt))
        {
            return "—";
        }

        var loc = LocalizationService.Instance;
        var remaining = resetAt - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
            return loc.Get("ReadyLabel");

        var d = loc.Get("UnitDay");
        var h = loc.Get("UnitHour");
        var m = loc.Get("UnitMinute");

        if (remaining.TotalDays >= 1)
            return $"{(int)remaining.TotalDays}{d} {remaining.Hours}{h}";

        if (remaining.TotalHours >= 1)
            return $"{(int)remaining.TotalHours}{h} {remaining.Minutes}{m}";

        return $"{Math.Max(1, remaining.Minutes)}{m}";
    }
}
