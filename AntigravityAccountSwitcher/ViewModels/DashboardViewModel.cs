using System.Collections.ObjectModel;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AntigravityAccountSwitcher.ViewModels;

public enum AccountGroupMode
{
    None,
    Plan,
    CustomGroup
}

public enum AccountSortMode
{
    Smart,
    QuotaDesc,
    QuotaAsc,
    Gemini5hDesc,
    Gemini5hAsc,
    Claude5hDesc,
    WeeklyDesc,
    WeeklyAsc,
    GeminiWeeklyDesc,
    ClaudeWeeklyDesc,
    NameAsc
}

public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly IVaultService _vaultService;
    private readonly IOAuthService _oauthService;
    private readonly IQuotaService _quotaService;
    private readonly IInjectionService _injectionService;
    private readonly ITrayIconService _trayService;
    private readonly IActivityLogService _logger;
    private readonly IUsageAnalyticsService _analytics;
    private readonly ILocalizationService _loc;
    private readonly ICloudSyncService _cloudSync;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly List<AccountProfile> _allAccounts = [];
    private readonly HashSet<Guid> _notifiedDeadAccountIds = [];
    private readonly SemaphoreSlim _sessionRecoveryLock = new(1, 1);

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyPropertyChangedFor(nameof(CanActivateSelected))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    public bool CanActivateSelected => !IsBusy && (SelectedAccount?.IsStandbyActionVisible == true);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanActivateSelected))]
    private AccountCardViewModel? _selectedAccount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupNoneBg))]
    [NotifyPropertyChangedFor(nameof(GroupPlanBg))]
    [NotifyPropertyChangedFor(nameof(GroupCustomBg))]
    private AccountGroupMode _groupMode = AccountGroupMode.Plan;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentSortModeText))]
    [NotifyPropertyChangedFor(nameof(SortSmartBg))]
    [NotifyPropertyChangedFor(nameof(SortQuotaDescBg))]
    [NotifyPropertyChangedFor(nameof(SortQuotaAscBg))]
    [NotifyPropertyChangedFor(nameof(SortGemini5hDescBg))]
    [NotifyPropertyChangedFor(nameof(SortGemini5hAscBg))]
    [NotifyPropertyChangedFor(nameof(SortClaude5hDescBg))]
    [NotifyPropertyChangedFor(nameof(SortWeeklyDescBg))]
    [NotifyPropertyChangedFor(nameof(SortWeeklyAscBg))]
    [NotifyPropertyChangedFor(nameof(SortGeminiWeeklyDescBg))]
    [NotifyPropertyChangedFor(nameof(SortClaudeWeeklyDescBg))]
    [NotifyPropertyChangedFor(nameof(SortNameAscBg))]
    private AccountSortMode _sortMode = AccountSortMode.Smart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterAllBg))]
    [NotifyPropertyChangedFor(nameof(FilterPaidBg))]
    [NotifyPropertyChangedFor(nameof(FilterTrialBg))]
    [NotifyPropertyChangedFor(nameof(FilterFreeBg))]
    [NotifyPropertyChangedFor(nameof(FilterVerifyBg))]
    [NotifyPropertyChangedFor(nameof(FilterDepletedBg))]
    private string _overviewPlanFilter = "ALL";

    public SolidColorBrush GroupNoneBg => GetPillBrush(GroupMode == AccountGroupMode.None);
    public SolidColorBrush GroupPlanBg => GetPillBrush(GroupMode == AccountGroupMode.Plan);
    public SolidColorBrush GroupCustomBg => GetPillBrush(GroupMode == AccountGroupMode.CustomGroup);

    public SolidColorBrush SortSmartBg => GetPillBrush(SortMode == AccountSortMode.Smart);
    public SolidColorBrush SortQuotaDescBg => GetPillBrush(SortMode == AccountSortMode.QuotaDesc);
    public SolidColorBrush SortQuotaAscBg => GetPillBrush(SortMode == AccountSortMode.QuotaAsc);
    public SolidColorBrush SortGemini5hDescBg => GetPillBrush(SortMode == AccountSortMode.Gemini5hDesc);
    public SolidColorBrush SortGemini5hAscBg => GetPillBrush(SortMode == AccountSortMode.Gemini5hAsc);
    public SolidColorBrush SortClaude5hDescBg => GetPillBrush(SortMode == AccountSortMode.Claude5hDesc);
    public SolidColorBrush SortWeeklyDescBg => GetPillBrush(SortMode == AccountSortMode.WeeklyDesc);
    public SolidColorBrush SortWeeklyAscBg => GetPillBrush(SortMode == AccountSortMode.WeeklyAsc);
    public SolidColorBrush SortGeminiWeeklyDescBg => GetPillBrush(SortMode == AccountSortMode.GeminiWeeklyDesc);
    public SolidColorBrush SortClaudeWeeklyDescBg => GetPillBrush(SortMode == AccountSortMode.ClaudeWeeklyDesc);
    public SolidColorBrush SortNameAscBg => GetPillBrush(SortMode == AccountSortMode.NameAsc);

    public string CurrentSortModeText => SortMode switch
    {
        AccountSortMode.QuotaDesc => _loc.Get("SortQuotaDesc"),
        AccountSortMode.QuotaAsc => _loc.Get("SortQuotaAsc"),
        AccountSortMode.Gemini5hDesc => _loc.Get("SortGemini5hDesc"),
        AccountSortMode.Gemini5hAsc => _loc.Get("SortGemini5hAsc"),
        AccountSortMode.Claude5hDesc => _loc.Get("SortClaude5hDesc"),
        AccountSortMode.WeeklyDesc => _loc.Get("SortWeeklyDesc"),
        AccountSortMode.WeeklyAsc => _loc.Get("SortWeeklyAsc"),
        AccountSortMode.GeminiWeeklyDesc => _loc.Get("SortGeminiWeeklyDesc"),
        AccountSortMode.ClaudeWeeklyDesc => _loc.Get("SortClaudeWeeklyDesc"),
        AccountSortMode.NameAsc => _loc.Get("SortNameAsc"),
        _ => _loc.Get("SortSmart")
    };

    public SolidColorBrush FilterAllBg => GetPillBrush(OverviewPlanFilter == "ALL");
    public SolidColorBrush FilterPaidBg => GetPillBrush(OverviewPlanFilter == "PAID");
    public SolidColorBrush FilterTrialBg => GetPillBrush(OverviewPlanFilter == "TRIAL");
    public SolidColorBrush FilterFreeBg => GetPillBrush(OverviewPlanFilter == "FREE");
    public SolidColorBrush FilterVerifyBg => GetPillBrush(OverviewPlanFilter == "VERIFY");
    public SolidColorBrush FilterDepletedBg => GetPillBrush(OverviewPlanFilter == "DEPLETED");

    [ObservableProperty]
    private bool _hasSelectedAccount;

    [ObservableProperty]
    private AccountCardViewModel? _activeAccount;

    [ObservableProperty]
    private bool _hasActiveAccount;

    [ObservableProperty]
    private bool _hasNoAccounts = true;

    [ObservableProperty]
    private bool _hasAccounts;

    [ObservableProperty]
    private int _totalAccountsCount;

    [ObservableProperty]
    private int _healthyAccountsCount;

    [ObservableProperty]
    private int _deadAccountsCount;

    [ObservableProperty]
    private bool _hasDeadAccounts;

    [ObservableProperty]
    private string _deadAccountsSummaryText = string.Empty;

    [ObservableProperty]
    private string _activeBannerAccountName = string.Empty;

    [ObservableProperty]
    private string _activeBannerAccountEmail = string.Empty;

    [ObservableProperty]
    private string _fleetAccountsSummaryText = string.Empty;

    [ObservableProperty]
    private string _totalGemini5hSumText = "0% / 0%";

    [ObservableProperty]
    private double _avgGemini5hPct;

    [ObservableProperty]
    private string _avgGemini5hPctText = "%0";

    [ObservableProperty]
    private string _avgGeminiWeeklyText = string.Empty;

    [ObservableProperty]
    private SolidColorBrush _totalGeminiBarBrush = new(Color.FromArgb(255, 16, 185, 129));

    [ObservableProperty]
    private string _totalClaude5hSumText = "0% / 0%";

    [ObservableProperty]
    private double _avgClaude5hPct;

    [ObservableProperty]
    private string _avgClaude5hPctText = "%0";

    [ObservableProperty]
    private string _avgClaudeWeeklyText = string.Empty;

    [ObservableProperty]
    private SolidColorBrush _totalClaudeBarBrush = new(Color.FromArgb(255, 16, 185, 129));

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SwitchModeHint))]
    private bool _isDryRunMode = true;

    [ObservableProperty]
    private DesktopSessionStatus _liveDesktopSession = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastInjectionResult))]
    private InjectionResult? _lastInjectionResult;

    public bool HasLastInjectionResult => LastInjectionResult is not null;

    public string SwitchModeHint => IsDryRunMode
        ? _loc.Get("SwitchModeHintDryRun")
        : _loc.Get("SwitchModeHintLive");

    public string LiveDesktopEmailDisplay => string.IsNullOrWhiteSpace(LiveDesktopSession.ActiveEmail)
        ? _loc.Get("SidebarNoSession")
        : LiveDesktopSession.ActiveEmail;

    public string LiveDesktopRunningText => LiveDesktopSession.IsAntigravityRunning
        ? $"{_loc.Get("SidebarRunning")} ({LiveDesktopSession.RunningProcessCount})"
        : _loc.Get("SidebarStopped");

    public SolidColorBrush LiveDesktopDotBrush => LiveDesktopSession.IsAntigravityRunning
        ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
        : new SolidColorBrush(Color.FromArgb(255, 100, 116, 139));

    public string DesktopAppStatusText => !LiveDesktopSession.IsDesktopAppInstalled && !LiveDesktopSession.IsDesktopAppRunning
        ? _loc.Get("SidebarNotInstalled")
        : LiveDesktopSession.IsDesktopAppRunning
            ? $"{_loc.Get("SidebarRunning")} ({LiveDesktopSession.DesktopAppProcessCount})"
            : _loc.Get("SidebarStopped");

    public SolidColorBrush DesktopAppDotBrush => LiveDesktopSession.IsDesktopAppRunning
        ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
        : new SolidColorBrush(Color.FromArgb(255, 100, 116, 139));

    public string DesktopAppEmailDisplay => string.IsNullOrWhiteSpace(LiveDesktopSession.DesktopActiveEmail)
        ? string.Empty
        : LiveDesktopSession.DesktopActiveEmail;

    public Microsoft.UI.Xaml.Visibility DesktopAppEmailVisibility =>
        string.IsNullOrWhiteSpace(DesktopAppEmailDisplay)
            ? Microsoft.UI.Xaml.Visibility.Collapsed
            : Microsoft.UI.Xaml.Visibility.Visible;

    public string IdeStatusText => !LiveDesktopSession.IsIdeInstalled && !LiveDesktopSession.IsIdeRunning
        ? _loc.Get("SidebarNotInstalled")
        : LiveDesktopSession.IsIdeRunning
            ? $"{_loc.Get("SidebarRunning")} ({LiveDesktopSession.IdeProcessCount})"
            : _loc.Get("SidebarStopped");

    public SolidColorBrush IdeDotBrush => LiveDesktopSession.IsIdeRunning
        ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
        : new SolidColorBrush(Color.FromArgb(255, 100, 116, 139));

    public string IdeEmailDisplay => string.IsNullOrWhiteSpace(LiveDesktopSession.IdeActiveEmail)
        ? string.Empty
        : LiveDesktopSession.IdeActiveEmail;

    public Microsoft.UI.Xaml.Visibility IdeEmailVisibility =>
        string.IsNullOrWhiteSpace(IdeEmailDisplay)
            ? Microsoft.UI.Xaml.Visibility.Collapsed
            : Microsoft.UI.Xaml.Visibility.Visible;

    public bool IsSessionDesynced => LiveDesktopSession.IsDesynced;

    public Microsoft.UI.Xaml.Visibility DesyncWarningVisibility =>
        IsSessionDesynced
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;

    [ObservableProperty]
    private string _logCategoryFilter = "ALL";

    [ObservableProperty]
    private string _logSearchQuery = string.Empty;

    [ObservableProperty]
    private bool _hasNoLogs = true;

    [ObservableProperty]
    private string _latestLogSummary = string.Empty;

    public ObservableCollection<AccountCardViewModel> FilteredAccounts { get; } = [];
    public ObservableCollection<AccountGroupSection> GroupedAccounts { get; } = [];
    public ObservableCollection<FleetModelQuotaCard> FleetModelCards { get; } = [];
    public ObservableCollection<ActivityLogEntry> FilteredLogs { get; } = [];

    public IReadOnlyList<string> ExistingGroupNames => _allAccounts
        .Select(a => a.GroupName?.Trim() ?? string.Empty)
        .Where(g => !string.IsNullOrWhiteSpace(g))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(g => g, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private AppSettings _settings = new();

    public DashboardViewModel(
        IVaultService vaultService,
        IOAuthService oauthService,
        IQuotaService quotaService,
        IInjectionService injectionService,
        ITrayIconService trayService,
        IActivityLogService logger,
        IUsageAnalyticsService analytics,
        ILocalizationService loc,
        ICloudSyncService cloudSync)
    {
        _vaultService = vaultService;
        _oauthService = oauthService;
        _quotaService = quotaService;
        _injectionService = injectionService;
        _trayService = trayService;
        _logger = logger;
        _analytics = analytics;
        _loc = loc;
        _cloudSync = cloudSync;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        _cloudSync.AccountsUpdated += _ =>
        {
            _dispatcherQueue.TryEnqueue(async () =>
            {
                // Wait briefly if a quota refresh is in progress so web panel deletions/edits are NEVER dropped
                for (var attempt = 0; attempt < 20 && IsBusy; attempt++)
                    await Task.Delay(300);

                await ReloadFromVaultAsync(_settings);
            });
        };

        _logger.EntryAdded += entry =>
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                LatestLogSummary = $"[{entry.FormattedTime}] [{entry.Category}] {entry.AccountDisplay}: {entry.Message} {entry.Details}".Trim();
                ApplyLogFilter();
            });
        };

        _logger.LogsCleared += () =>
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                LatestLogSummary = string.Empty;
                ApplyLogFilter();
            });
        };
    }

    public async Task InitializeAsync(AppSettings settings, Func<Task>? onLocalDataReady = null)
    {
        _settings = settings;
        IsDryRunMode = settings.IsDryRunMode;

        await _logger.LoadAsync();
        await _analytics.LoadAsync();
        var loaded = await _vaultService.LoadAccountsAsync();
        _allAccounts.Clear();
        _allAccounts.AddRange(loaded);

        if (await _injectionService.CaptureNativeDesktopCredentialIfMatchingAsync(_allAccounts))
            await _vaultService.SaveAccountsAsync(_allAccounts);

        // Record baseline snapshot for accounts that already have synced quotas but no telemetry yet
        foreach (var acc in _allAccounts)
        {
            if (acc.Quotas.SyncedAtUtc.HasValue && _analytics.GetSamples(accountId: acc.Id).Count == 0)
                _analytics.RecordQuotaSnapshot(acc);

            QueueAccountAlertEventsIfNeeded(acc);
        }

        RefreshDesktopSession();
        RebuildCollections();
        ApplyLogFilter();

        _logger.Log(
            "SYSTEM",
            "GravityShift başlatıldı.",
            null,
            $"Kayıtlı hesap: {_allAccounts.Count} | Mod: {(settings.IsDryRunMode ? "Güvenli Test (Dry-Run)" : "Canlı")}");

        if (onLocalDataReady is not null)
            await onLocalDataReady();

        if (_allAccounts.Count > 0)
        {
            // Priority 1: Immediately refresh & restore the active Antigravity desktop session before syncing the whole fleet
            await EnsureActiveDesktopSessionAliveAsync("startup");
            await RunKeepAliveAndSyncAsync(forceTokenRefresh: false, showBannerMessage: false);
        }
    }

    /// <summary>
    /// Fast-path guard executed immediately on app startup and Windows wake-from-sleep (PowerModes.Resume).
    /// Refreshes the active Antigravity account's token first and restores/updates Windows Credential Manager
    /// so Antigravity never drops to the Sign-In screen after a long PC shutdown or sleep.
    /// </summary>
    public async Task EnsureActiveDesktopSessionAliveAsync(string reason = "wake")
    {
        if (_settings.IsDryRunMode || _allAccounts.Count == 0 || IsBusy)
            return;

        if (!await _sessionRecoveryLock.WaitAsync(0))
            return;

        try
        {
            if (IsBusy)
                return;

            if (await _injectionService.CaptureNativeDesktopCredentialIfMatchingAsync(_allAccounts))
                await _vaultService.SaveAccountsAsync(_allAccounts);

            var liveSession = _injectionService.DetectLiveDesktopSession(_settings);
            var activeAcc = _allAccounts.FirstOrDefault(a => a.Status == AccountStatus.Active)
                            ?? (!string.IsNullOrWhiteSpace(liveSession.DesktopActiveEmail)
                                ? _allAccounts.FirstOrDefault(a => string.Equals(a.Email, liveSession.DesktopActiveEmail, StringComparison.OrdinalIgnoreCase))
                                : null);

            if (activeAcc is null || string.IsNullOrWhiteSpace(activeAcc.RefreshToken) || activeAcc.IsDeadOrRevoked)
                return;

            // Skip native-only imported accounts (no GravityShift refresh token to exchange)
            if (!string.IsNullOrWhiteSpace(activeAcc.NativeDesktopRefreshToken) &&
                string.Equals(activeAcc.RefreshToken, activeAcc.NativeDesktopRefreshToken, StringComparison.Ordinal))
            {
                return;
            }

            var needsForce = !liveSession.HasUnifiedCredential ||
                             activeAcc.TokenExpiresAtUtc <= DateTimeOffset.UtcNow.AddMinutes(25);

            // On wake from sleep, laptop Wi-Fi/DHCP often needs 4-10s to reconnect — retry transient network errors with backoff
            var retryDelaysSec = string.Equals(reason, "wake", StringComparison.OrdinalIgnoreCase)
                ? new[] { 2, 4, 8 }
                : Array.Empty<int>();

            var tokenRefreshed = false;
            for (var attempt = 0; attempt <= retryDelaysSec.Length; attempt++)
            {
                try
                {
                    if (needsForce)
                        await _oauthService.ForceRefreshTokenAsync(activeAcc);
                    else
                        await _oauthService.EnsureValidAccessTokenAsync(activeAcc);
                    tokenRefreshed = true;
                    break;
                }
                catch (Exception ex) when ((ex is HttpRequestException || ex is TaskCanceledException) && attempt < retryDelaysSec.Length)
                {
                    await Task.Delay(TimeSpan.FromSeconds(retryDelaysSec[attempt]));
                }
            }

            if (IsBusy || !_allAccounts.Any(a => a.Id == activeAcc.Id))
                return;

            var synced = tokenRefreshed && _injectionService.SyncRefreshedTokenToLiveDesktopIfManaged(
                activeAcc,
                _settings,
                allowRestoreIfMissing: true);

            // Always persist rotated tokens or health state changes back to vault
            if (_allAccounts.Any(a => a.Id == activeAcc.Id))
                await _vaultService.UpsertAccountAsync(activeAcc);

            RefreshDesktopSession();
            if (activeAcc.IsDeadOrRevoked)
                RebuildCollections(preferAccountId: SelectedAccount?.Id);

            if (synced)
                _logger.Log("TOKEN", $"Aktif Antigravity oturumu güvenceye alındı ({reason}).", activeAcc.Email);
        }
        catch (Exception ex)
        {
            _logger.Log("ERROR", $"Aktif oturum başlangıç/uyku onarımı başarısız ({reason}).", null, ex.Message);
        }
        finally
        {
            _sessionRecoveryLock.Release();
        }
    }

    public void RefreshDesktopSession()
    {
        LiveDesktopSession = _injectionService.DetectLiveDesktopSession(_settings);
        OnPropertyChanged(nameof(LiveDesktopEmailDisplay));
        OnPropertyChanged(nameof(LiveDesktopRunningText));
        OnPropertyChanged(nameof(LiveDesktopDotBrush));
        OnPropertyChanged(nameof(DesktopAppStatusText));
        OnPropertyChanged(nameof(DesktopAppDotBrush));
        OnPropertyChanged(nameof(DesktopAppEmailDisplay));
        OnPropertyChanged(nameof(DesktopAppEmailVisibility));
        OnPropertyChanged(nameof(IdeStatusText));
        OnPropertyChanged(nameof(IdeDotBrush));
        OnPropertyChanged(nameof(IdeEmailDisplay));
        OnPropertyChanged(nameof(IdeEmailVisibility));
        OnPropertyChanged(nameof(IsSessionDesynced));
        OnPropertyChanged(nameof(DesyncWarningVisibility));
    }

    public void UpdateSettingsSnapshot(AppSettings settings)
    {
        _settings = settings;
        IsDryRunMode = settings.IsDryRunMode;
        RefreshDesktopSession();
        _trayService.UpdateAccounts(_allAccounts, _settings.IsDryRunMode);
    }

    public async Task ReloadFromVaultAsync(AppSettings settings, CancellationToken ct = default)
    {
        _settings = settings;
        IsDryRunMode = settings.IsDryRunMode;

        var loaded = await _vaultService.LoadAccountsAsync(ct);
        _allAccounts.Clear();
        _allAccounts.AddRange(loaded);

        if (await _injectionService.CaptureNativeDesktopCredentialIfMatchingAsync(_allAccounts))
            await _vaultService.SaveAccountsAsync(_allAccounts);

        RefreshDesktopSession();
        RebuildCollections();
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(SwitchModeHint));
        OnPropertyChanged(nameof(LiveDesktopEmailDisplay));
        OnPropertyChanged(nameof(LiveDesktopRunningText));
        OnPropertyChanged(nameof(DesktopAppStatusText));
        OnPropertyChanged(nameof(DesktopAppEmailDisplay));
        OnPropertyChanged(nameof(DesktopAppEmailVisibility));
        OnPropertyChanged(nameof(IdeStatusText));
        OnPropertyChanged(nameof(IdeEmailDisplay));
        OnPropertyChanged(nameof(IdeEmailVisibility));
        OnPropertyChanged(nameof(IsSessionDesynced));
        OnPropertyChanged(nameof(DesyncWarningVisibility));
        OnPropertyChanged(nameof(CurrentSortModeText));

        UpdateFleetSummary();

        foreach (var card in FilteredAccounts)
            card.Refresh();

        RebuildGroupedAccounts();
        SelectedAccount?.Refresh();
        ActiveAccount?.Refresh();
    }

    partial void OnIsBusyChanged(bool value)
    {
        foreach (var card in FilteredAccounts)
            card.IsParentBusy = value;

        if (ActiveAccount is not null)
            ActiveAccount.IsParentBusy = value;
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();
    partial void OnGroupModeChanged(AccountGroupMode value) => ApplyFilter();
    partial void OnSortModeChanged(AccountSortMode value) => ApplyFilter();
    partial void OnOverviewPlanFilterChanged(string value) => ApplyFilter();
    partial void OnLogSearchQueryChanged(string value) => ApplyLogFilter();
    partial void OnLogCategoryFilterChanged(string value) => ApplyLogFilter();

    [RelayCommand]
    private void SetGroupMode(string mode)
    {
        if (Enum.TryParse<AccountGroupMode>(mode, ignoreCase: true, out var parsed))
            GroupMode = parsed;
    }

    [RelayCommand]
    private void SetSortMode(string mode)
    {
        if (Enum.TryParse<AccountSortMode>(mode, ignoreCase: true, out var parsed))
            SortMode = parsed;
    }

    [RelayCommand]
    private void SetOverviewPlanFilter(string filter)
    {
        OverviewPlanFilter = string.IsNullOrWhiteSpace(filter) ? "ALL" : filter.Trim().ToUpperInvariant();
    }

    [RelayCommand]
    private void SelectActiveAccount()
    {
        var desktopEmail = LiveDesktopSession.ActiveEmail;
        var target = FilteredAccounts.FirstOrDefault(a => a.IsActive)
                     ?? (!string.IsNullOrWhiteSpace(desktopEmail)
                         ? FilteredAccounts.FirstOrDefault(a => string.Equals(a.Email, desktopEmail, StringComparison.OrdinalIgnoreCase))
                         : null)
                     ?? FilteredAccounts.FirstOrDefault();

        if (target is not null)
            SelectAccount(target);
    }

    [RelayCommand]
    private void SelectFirstDeadAccount()
    {
        var dead = FilteredAccounts.FirstOrDefault(a => a.IsDeadOrRevoked);
        if (dead is null)
        {
            OverviewPlanFilter = "ALL";
            SearchQuery = string.Empty;
            dead = FilteredAccounts.FirstOrDefault(a => a.IsDeadOrRevoked);
        }

        if (dead is not null)
            SelectAccount(dead);
    }

    public void SelectAccount(AccountCardViewModel? card)
    {
        if (card is null)
            return;

        foreach (var item in FilteredAccounts)
            item.IsSelected = item.Id == card.Id;

        SelectedAccount = card;
        HasSelectedAccount = true;
    }

    public async Task AddOrUpdateAccountAsync(AccountProfile profile, bool rejectDuplicate = true)
    {
        var existing = _allAccounts.FirstOrDefault(a =>
            a.Id == profile.Id ||
            (!string.IsNullOrWhiteSpace(profile.Email) &&
             string.Equals(a.Email, profile.Email, StringComparison.OrdinalIgnoreCase)));

        if (existing is not null && rejectDuplicate)
        {
            var existingLabel = string.IsNullOrWhiteSpace(existing.Label) ? existing.Email : existing.Label;
            StatusMessage = _loc.Format("ErrAccountAlreadyExists", profile.Email, existingLabel);
            _logger.Log("ERROR", "Mükerrer hesap ekleme engellendi.", profile.Email, $"Mevcut etiket: {existingLabel}");
            RebuildCollections(preferAccountId: existing.Id);
            return;
        }

        profile.IsDirtyForSync = true;
        profile.LastModifiedAtUtc = DateTimeOffset.UtcNow;

        _cloudSync.ClearPendingTombstoneForAccount(profile);
        await _vaultService.UpsertAccountAsync(profile);
        var idx = _allAccounts.FindIndex(a =>
            a.Id == profile.Id ||
            string.Equals(a.Email, profile.Email, StringComparison.OrdinalIgnoreCase));

        if (idx >= 0)
            _allAccounts[idx] = profile;
        else
            _allAccounts.Add(profile);

        RefreshDesktopSession();
        RebuildCollections(preferAccountId: profile.Id);
        StatusMessage = _loc.Format(rejectDuplicate ? "MsgAccountAdded" : "MsgReauthSuccess", profile.Email);
        _cloudSync.ScheduleDebouncedSync();
    }

    [RelayCommand]
    private async Task ImportActiveDesktopSessionAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        try
        {
            var captured = await _injectionService.CaptureActiveDesktopAccountAsync(_settings.AntigravityAppDataPath);
            if (captured is null)
            {
                StatusMessage = _loc.Get("MsgNoActiveSessionFound");
                _logger.Log("ERROR", "Masaüstü Antigravity oturumu bulunamadı.");
                return;
            }

            var existing = _allAccounts.FirstOrDefault(a =>
                !string.IsNullOrWhiteSpace(captured.Email) &&
                string.Equals(a.Email, captured.Email, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                var existingLabel = string.IsNullOrWhiteSpace(existing.Label) ? existing.Email : existing.Label;
                StatusMessage = _loc.Format("ErrAccountAlreadyExists", captured.Email, existingLabel);
                _logger.Log("ERROR", "Aktif masaüstü oturumu zaten kasada kayıtlı.", captured.Email, $"Mevcut etiket: {existingLabel}");
                RebuildCollections(preferAccountId: existing.Id);
                return;
            }

            try
            {
                await _oauthService.EnsureValidAccessTokenAsync(captured);
            }
            catch { /* continue with existing token if offline/transient */ }

            try
            {
                await _quotaService.DiscoverProjectAndPlanAsync(captured, captured.AccessToken);
            }
            catch (Exception ex)
            {
                captured.LastError = ex.Message;
            }

            try
            {
                await _quotaService.SyncAccountQuotasAsync(captured);
                _analytics.RecordQuotaSnapshot(captured);
            }
            catch (Exception ex)
            {
                captured.LastError ??= ex.Message;
            }

            await AddOrUpdateAccountAsync(captured);
            StatusMessage = _loc.Format("MsgImportedActiveSession", captured.Email);
            _logger.Log("TOKEN", "Antigravity aktif masaüstü oturumu içe aktarıldı.", captured.Email);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public Task RefreshAllQuotasAsync() =>
        RunKeepAliveAndSyncAsync(forceTokenRefresh: true, showBannerMessage: true);

    public Task RunBackgroundKeepAliveAsync() =>
        RunKeepAliveAndSyncAsync(forceTokenRefresh: false, showBannerMessage: false);

    private async Task RunKeepAliveAndSyncAsync(bool forceTokenRefresh, bool showBannerMessage)
    {
        if (IsBusy || _allAccounts.Count == 0)
            return;

        IsBusy = true;
        var syncedCount = 0;

        try
        {
            await _injectionService.CaptureNativeDesktopCredentialIfMatchingAsync(_allAccounts);

            var snapshot = _allAccounts.ToList();
            using var gate = new SemaphoreSlim(4, 4);
            var tasks = snapshot.Select(async acc =>
            {
                await gate.WaitAsync();
                try
                {
                    if (forceTokenRefresh)
                        await _oauthService.ForceRefreshTokenAsync(acc);
                    else
                        await _oauthService.EnsureValidAccessTokenAsync(acc);

                    _injectionService.SyncRefreshedTokenToLiveDesktopIfManaged(
                        acc,
                        _settings,
                        allowRestoreIfMissing: acc.Status == AccountStatus.Active);

                    await _quotaService.SyncAccountQuotasAsync(acc);
                    _analytics.RecordQuotaSnapshot(acc);
                    acc.IsDirtyForSync = true;
                    QueueAccountAlertEventsIfNeeded(acc);
                    Interlocked.Increment(ref syncedCount);
                }
                catch (Exception ex)
                {
                    acc.LastError = ex.Message;
                    acc.IsDirtyForSync = true;
                    QueueAccountAlertEventsIfNeeded(acc);
                    _logger.Log("ERROR", "Hesap kontrolü/yenilemesi başarısız.", acc.Email, ex.Message);
                }
                finally
                {
                    gate.Release();
                }
            });

            await Task.WhenAll(tasks);

            await _vaultService.SaveAccountsAsync(_allAccounts);
            RefreshDesktopSession();
            RebuildCollections(preferAccountId: SelectedAccount?.Id);

            if (syncedCount > 0)
                _cloudSync.ScheduleDebouncedSync();

            if (showBannerMessage)
                StatusMessage = _loc.Format("MsgSyncSuccess", syncedCount);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SyncSingleAccountAsync(AccountCardViewModel? card)
    {
        var target = card ?? SelectedAccount;
        if (target is null || IsBusy)
            return;

        IsBusy = true;
        try
        {
            await _oauthService.ForceRefreshTokenAsync(target.Model);
            _injectionService.SyncRefreshedTokenToLiveDesktopIfManaged(target.Model, _settings);
            await _quotaService.SyncAccountQuotasAsync(target.Model);
            _analytics.RecordQuotaSnapshot(target.Model);
            target.Model.IsDirtyForSync = true;
            QueueAccountAlertEventsIfNeeded(target.Model);
            await _vaultService.UpsertAccountAsync(target.Model);
            RefreshDesktopSession();
            RebuildCollections(preferAccountId: target.Id);
            _cloudSync.ScheduleDebouncedSync();
            StatusMessage = _loc.Format("MsgSyncSuccess", 1);
        }
        catch (Exception ex)
        {
            target.Model.LastError = ex.Message;
            target.Model.IsDirtyForSync = true;
            QueueAccountAlertEventsIfNeeded(target.Model);
            await _vaultService.UpsertAccountAsync(target.Model);
            RebuildCollections(preferAccountId: target.Id);
            _cloudSync.ScheduleDebouncedSync();
            StatusMessage = ex.Message;
            _logger.Log("ERROR", "Tekil hesap kontrolü başarısız.", target.Email, ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ActivateAccountByIdAsync(Guid accountId)
    {
        var target = _allAccounts.FirstOrDefault(a => a.Id == accountId);
        if (target is null)
            return;

        await ActivateAccountAsync(new AccountCardViewModel(target));
    }

    /// <summary>
    /// Selects the highest-priority eligible failover account according to the user's Plan Scope and Strategy.
    /// Always excludes the currently active account, dead/revoked accounts, validation-required accounts,
    /// and weekly-exhausted accounts.
    /// </summary>
    public AccountProfile? SelectBestFailoverCandidate(AppSettings settings)
    {
        var activeEmail = LiveDesktopSession.ActiveEmail;
        var currentActiveId = _allAccounts.FirstOrDefault(a => a.Status == AccountStatus.Active)?.Id;

        var candidates = _allAccounts.Where(a =>
        {
            if (currentActiveId.HasValue && a.Id == currentActiveId.Value)
                return false;
            if (!string.IsNullOrWhiteSpace(activeEmail) &&
                string.Equals(a.Email, activeEmail, StringComparison.OrdinalIgnoreCase))
                return false;

            if (string.IsNullOrWhiteSpace(a.RefreshToken) || a.IsDeadOrRevoked || a.RequiresValidation)
                return false;
            if (a.LastError?.Contains("VALIDATION_REQUIRED", StringComparison.OrdinalIgnoreCase) == true)
                return false;
            if (a.Quotas.IsWeeklyExhausted)
                return false;

            // Plan scope filter
            var planOk = settings.FailoverPlanScope switch
            {
                FailoverPlanScope.PaidOnly => a.IsPaidSubscription,
                FailoverPlanScope.TrialOnly => a.PlanKind == SubscriptionPlanKind.Trial,
                FailoverPlanScope.FreeOnly => a.PlanKind == SubscriptionPlanKind.Free,
                FailoverPlanScope.PaidAndTrial => a.IsPaidSubscription || a.PlanKind == SubscriptionPlanKind.Trial,
                _ => true
            };
            if (!planOk)
                return false;

            // Minimum usable quota guard
            if (settings.FailoverStrategy == FailoverStrategy.HighestClaude5h)
                return a.Quotas.HasClaudeAccess && a.Quotas.EffectiveClaudePct > 5.0;

            if (settings.FailoverStrategy == FailoverStrategy.LowestWeeklyUsable)
                return a.Quotas.EffectiveWeeklyPct > 5.0 && a.Quotas.OverallHealthPct > 10.0;

            return a.Quotas.EffectiveGeminiPct > 5.0 || a.Quotas.OverallHealthPct > 5.0;
        }).ToList();

        if (candidates.Count == 0)
            return null;

        return settings.FailoverStrategy switch
        {
            FailoverStrategy.Highest5hLowestWeekly => candidates
                .OrderByDescending(a => a.Quotas.OverallHealthPct)
                .ThenBy(a => a.Quotas.EffectiveWeeklyPct)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .FirstOrDefault(),

            FailoverStrategy.LowestWeeklyUsable => candidates
                .OrderBy(a => a.Quotas.EffectiveWeeklyPct)
                .ThenByDescending(a => a.Quotas.OverallHealthPct)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .FirstOrDefault(),

            FailoverStrategy.HighestWeeklyQuota => candidates
                .OrderByDescending(a => a.Quotas.EffectiveWeeklyPct)
                .ThenByDescending(a => a.Quotas.OverallHealthPct)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .FirstOrDefault(),

            FailoverStrategy.HighestGemini5h => candidates
                .OrderByDescending(a => a.Quotas.EffectiveGeminiPct)
                .ThenByDescending(a => a.Quotas.PrimaryGeminiWeeklyPct)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .FirstOrDefault(),

            FailoverStrategy.HighestClaude5h => candidates
                .OrderByDescending(a => a.Quotas.EffectiveClaudePct)
                .ThenByDescending(a => a.Quotas.PrimaryClaudeWeeklyPct)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .FirstOrDefault(),

            _ => candidates
                .OrderByDescending(a => a.Quotas.OverallHealthPct)
                .ThenByDescending(a => a.Quotas.EffectiveWeeklyPct)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .FirstOrDefault()
        };
    }

    /// <summary>
    /// Refreshes the currently active account's quota immediately after Antigravity reports quota exhaustion.
    /// </summary>
    public async Task<AccountProfile?> RefreshActiveAccountAfterQuotaExhaustionAsync()
    {
        RefreshDesktopSession();
        var activeEmail = LiveDesktopSession.ActiveEmail;
        var activeAcc = _allAccounts.FirstOrDefault(a => a.Status == AccountStatus.Active)
                        ?? (!string.IsNullOrWhiteSpace(activeEmail)
                            ? _allAccounts.FirstOrDefault(a => string.Equals(a.Email, activeEmail, StringComparison.OrdinalIgnoreCase))
                            : null);

        if (activeAcc is null || IsBusy)
            return activeAcc;

        try
        {
            await _oauthService.EnsureValidAccessTokenAsync(activeAcc);
            await _quotaService.SyncAccountQuotasAsync(activeAcc);
            _analytics.RecordQuotaSnapshot(activeAcc);
            activeAcc.IsDirtyForSync = true;
            await _vaultService.UpsertAccountAsync(activeAcc);
            RebuildCollections(preferAccountId: SelectedAccount?.Id);
            _cloudSync.ScheduleDebouncedSync();
        }
        catch { /* best-effort immediate refresh */ }

        return activeAcc;
    }

    [RelayCommand]
    public async Task ActivateAccountAsync(AccountCardViewModel? card)
    {
        var target = card ?? SelectedAccount;
        if (target is null || IsBusy)
            return;

        IsBusy = true;
        try
        {
            // Always ensure a fresh access token before switching unless we already hold a fresh native access token (>5m).
            // Never inject an empty/expired access_token (which forces Antigravity to show the Sign-In screen).
            try
            {
                if (!target.Model.HasFreshNativeDesktopCredential)
                    await _oauthService.ForceRefreshTokenAsync(target.Model);
                else
                    await _oauthService.EnsureValidAccessTokenAsync(target.Model);
            }
            catch (Exception ex)
            {
                _logger.Log("ERROR", "Geçiş öncesi token yenilenemedi.", target.Email, ex.Message);
            }

            var hasUsableToken = target.Model.HasFreshNativeDesktopCredential ||
                                 (!string.IsNullOrWhiteSpace(target.Model.AccessToken) &&
                                  !string.IsNullOrWhiteSpace(target.Model.RefreshToken) &&
                                  target.Model.TokenExpiresAtUtc > DateTimeOffset.UtcNow.AddMinutes(1));

            if (!hasUsableToken || target.Model.IsDeadOrRevoked)
            {
                target.Model.IsDirtyForSync = true;
                QueueAccountAlertEventsIfNeeded(target.Model);
                await _vaultService.SaveAccountsAsync(_allAccounts);
                RebuildCollections(preferAccountId: target.Id);
                _cloudSync.ScheduleDebouncedSync();
                StatusMessage = _loc.Format("MsgSwitchBlockedDeadAccount", target.Email);
                _logger.Log("ERROR", "Ölü/geçersiz oturumlu hesaba geçiş engellendi (Sign-In ekranına düşmemek için).", target.Email, target.Model.LastError ?? "No valid access token");
                return;
            }

            var result = await _injectionService.ActivateAccountAsync(target.Model, _allAccounts, _settings);
            if (result.Success)
            {
                target.Model.IsDirtyForSync = true;
                _cloudSync.ScheduleDebouncedSync();
            }
            await _vaultService.SaveAccountsAsync(_allAccounts);

            LastInjectionResult = result;
            RefreshDesktopSession();
            RebuildCollections(preferAccountId: target.Id);

            if (result.Success)
            {
                _analytics.RecordAccountSwitch(target.Model);
                var key = result.IsDryRun ? "MsgDryRunInjected" : "MsgLiveInjected";
                StatusMessage = _loc.Format(key, target.Email);
            }
            else
            {
                StatusMessage = result.ErrorMessage ?? "Injection failed.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<string?> EnsureFreshValidationUrlAsync(AccountCardViewModel card)
    {
        var isStale = !card.Model.ValidationUrlFetchedAtUtc.HasValue ||
                      DateTimeOffset.UtcNow - card.Model.ValidationUrlFetchedAtUtc.Value > TimeSpan.FromMinutes(3);

        if (!string.IsNullOrWhiteSpace(card.Model.ValidationUrl) && !isStale)
            return card.Model.ValidationUrl;

        if (IsBusy)
            return card.Model.ValidationUrl;

        IsBusy = true;
        try
        {
            await _oauthService.EnsureValidAccessTokenAsync(card.Model);
            await _quotaService.SyncAccountQuotasAsync(card.Model);
            _analytics.RecordQuotaSnapshot(card.Model);
            card.Model.IsDirtyForSync = true;
            QueueAccountAlertEventsIfNeeded(card.Model);
            await _vaultService.UpsertAccountAsync(card.Model);
            RefreshDesktopSession();
            RebuildCollections(preferAccountId: card.Id);
            _cloudSync.ScheduleDebouncedSync();
            return card.Model.ValidationUrl;
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
            _logger.Log("ERROR", "Doğrulama bağlantısı yenilenemedi.", card.Email, ex.Message);
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RecheckValidationAsync(AccountCardViewModel card)
    {
        if (IsBusy)
            return;

        IsBusy = true;
        try
        {
            await _oauthService.ForceRefreshTokenAsync(card.Model);
            await _quotaService.SyncAccountQuotasAsync(card.Model);
            _analytics.RecordQuotaSnapshot(card.Model);
            card.Model.IsDirtyForSync = true;
            QueueAccountAlertEventsIfNeeded(card.Model);
            await _vaultService.UpsertAccountAsync(card.Model);
            RefreshDesktopSession();
            RebuildCollections(preferAccountId: card.Id);
            _cloudSync.ScheduleDebouncedSync();

            StatusMessage = card.Model.RequiresValidation
                ? _loc.Format("MsgVerifyStillRequired", card.Email)
                : _loc.Format("MsgVerifyCleared", card.Email);
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
            _logger.Log("ERROR", "Doğrulama kontrolü başarısız.", card.Email, ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task UpdateAccountMetadataAsync(AccountCardViewModel card, string newLabel, string newGroupName)
    {
        if (IsBusy)
            return;

        var trimmedLabel = newLabel.Trim();
        if (string.IsNullOrWhiteSpace(trimmedLabel))
            trimmedLabel = card.Email.Contains('@') ? card.Email.Split('@')[0] : card.Email;

        var trimmedGroup = newGroupName.Trim();

        var existing = _allAccounts.FirstOrDefault(a => a.Id == card.Id);
        if (existing is null)
            return;

        var oldLabel = existing.Label;
        var oldGroup = existing.GroupName;
        existing.Label = trimmedLabel;
        existing.GroupName = trimmedGroup;
        existing.LastModifiedAtUtc = DateTimeOffset.UtcNow;
        existing.IsDirtyForSync = true;

        IsBusy = true;
        try
        {
            await _vaultService.UpsertAccountAsync(existing);
            RebuildCollections(preferAccountId: existing.Id);
            StatusMessage = _loc.Format("MsgAccountRenamed", trimmedLabel);
            _logger.Log("SYSTEM", "Hesap etiketi/grubu güncellendi.", existing.Email, $"{oldLabel} ({oldGroup}) → {trimmedLabel} ({trimmedGroup})");
            _cloudSync.ScheduleDebouncedSync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public Task RenameAccountAsync(AccountCardViewModel card, string newLabel) =>
        UpdateAccountMetadataAsync(card, newLabel, card.GroupName);

    [RelayCommand]
    private async Task DeleteAccountAsync(AccountCardViewModel? card)
    {
        var target = card ?? SelectedAccount;
        if (target is null || IsBusy)
            return;

        IsBusy = true;
        try
        {
            var removedAccount = _allAccounts.FirstOrDefault(a => a.Id == target.Id);
            if (removedAccount is not null)
                _cloudSync.TrackDeletion(removedAccount);

            _allAccounts.RemoveAll(a => a.Id == target.Id);
            await _vaultService.DeleteAccountAsync(target.Id);
            RebuildCollections();
            StatusMessage = _loc.Format("MsgAccountRemoved", target.Email);
            _logger.Log("SYSTEM", "Hesap kasadan silindi.", target.Email);
            _cloudSync.ScheduleDebouncedSync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SetLogFilter(string category)
    {
        LogCategoryFilter = string.IsNullOrWhiteSpace(category) ? "ALL" : category.Trim().ToUpperInvariant();
    }

    [RelayCommand]
    private async Task ClearLogsAsync()
    {
        await _logger.ClearAsync();
        ApplyLogFilter();
    }

    public void ApplyLogFilter()
    {
        var all = _logger.GetAllEntries();
        var cat = LogCategoryFilter.Trim().ToUpperInvariant();
        var q = LogSearchQuery.Trim();

        var filtered = all.Where(e =>
        {
            if (cat != "ALL" && !string.Equals(e.Category, cat, StringComparison.OrdinalIgnoreCase))
                return false;

            if (!string.IsNullOrWhiteSpace(q))
            {
                return e.AccountEmail.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                       e.Message.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                       e.Details.Contains(q, StringComparison.OrdinalIgnoreCase);
            }

            return true;
        }).ToList();

        FilteredLogs.Clear();
        foreach (var item in filtered)
            FilteredLogs.Add(item);

        HasNoLogs = FilteredLogs.Count == 0;
        if (string.IsNullOrWhiteSpace(LatestLogSummary) && all.Count > 0)
        {
            var latest = all[0];
            LatestLogSummary = $"[{latest.FormattedTime}] [{latest.Category}] {latest.AccountDisplay}: {latest.Message} {latest.Details}".Trim();
        }
    }

    private void RebuildCollections(Guid? preferAccountId = null)
    {
        ApplyFilter(preferAccountId);

        var active = _allAccounts.FirstOrDefault(a => a.Status == AccountStatus.Active);
        ActiveAccount = active is not null ? new AccountCardViewModel(active) : null;
        HasActiveAccount = ActiveAccount is not null;
        HasNoAccounts = _allAccounts.Count == 0;
        HasAccounts = _allAccounts.Count > 0;
        TotalAccountsCount = _allAccounts.Count;

        UpdateFleetSummary();
        _trayService.UpdateAccounts(_allAccounts, _settings.IsDryRunMode);
    }

    private void UpdateFleetSummary()
    {
        var total = _allAccounts.Count;
        var healthy = _allAccounts.Count(a =>
            a.Status is AccountStatus.Active or AccountStatus.Standby &&
            !string.IsNullOrWhiteSpace(a.RefreshToken) &&
            !a.RequiresValidation &&
            !a.Quotas.IsWeeklyExhausted &&
            !(a.LastError?.Contains("VALIDATION_REQUIRED", StringComparison.OrdinalIgnoreCase) == true));

        HealthyAccountsCount = healthy;
        FleetAccountsSummaryText = _loc.Format("FleetAccountsSummary", total, healthy);

        var deadAccounts = _allAccounts.Where(a => a.IsDeadOrRevoked).ToList();
        DeadAccountsCount = deadAccounts.Count;
        HasDeadAccounts = deadAccounts.Count > 0;
        DeadAccountsSummaryText = deadAccounts.Count > 0
            ? _loc.Format("DeadAccountsBannerDesc", deadAccounts.Count, string.Join(", ", deadAccounts.Take(3).Select(a => a.Email)))
            : string.Empty;

        var desktopEmail = LiveDesktopSession.ActiveEmail;
        var active = _allAccounts.FirstOrDefault(a => a.Status == AccountStatus.Active)
                     ?? (!string.IsNullOrWhiteSpace(desktopEmail)
                         ? _allAccounts.FirstOrDefault(a => string.Equals(a.Email, desktopEmail, StringComparison.OrdinalIgnoreCase))
                         : null);

        if (active is not null)
        {
            ActiveBannerAccountName = string.IsNullOrWhiteSpace(active.Label) ? active.Email : active.Label;
            ActiveBannerAccountEmail = active.Email;
        }
        else if (!string.IsNullOrWhiteSpace(desktopEmail))
        {
            ActiveBannerAccountName = desktopEmail;
            ActiveBannerAccountEmail = _loc.Get("BadgeDesktopActive");
        }
        else
        {
            ActiveBannerAccountName = _loc.Get("FleetNoActiveAccount");
            ActiveBannerAccountEmail = _loc.Get("SidebarNoSession");
        }

        if (total == 0)
        {
            TotalGemini5hSumText = "0% / 0%";
            AvgGemini5hPct = 0;
            AvgGemini5hPctText = "%0";
            AvgGeminiWeeklyText = _loc.Format("FleetWeeklyAvg", 0);
            TotalGeminiBarBrush = GetQuotaColorBrush(0);

            TotalClaude5hSumText = "0% / 0%";
            AvgClaude5hPct = 0;
            AvgClaude5hPctText = "%0";
            AvgClaudeWeeklyText = _loc.Format("FleetWeeklyAvg", 0);
            TotalClaudeBarBrush = GetQuotaColorBrush(0);
            return;
        }

        var maxCapacity = total * 100.0;
        var gem5hSum = _allAccounts.Sum(a => Math.Clamp(a.Quotas.EffectiveGeminiPct, 0, 100));
        var gem5hAvg = gem5hSum / total;
        var gemWeeklyAvg = _allAccounts.Average(a => Math.Clamp(a.Quotas.PrimaryGeminiWeeklyPct, 0, 100));

        TotalGemini5hSumText = $"{gem5hSum:F0}% / {maxCapacity:F0}%";
        AvgGemini5hPct = gem5hAvg;
        AvgGemini5hPctText = $"%{gem5hAvg:F0}";
        AvgGeminiWeeklyText = _loc.Format("FleetWeeklyAvg", (int)Math.Round(gemWeeklyAvg));
        TotalGeminiBarBrush = GetQuotaColorBrush(gem5hAvg);

        var claudeAccounts = _allAccounts.Where(a => a.Quotas.HasClaudeAccess).ToList();
        if (claudeAccounts.Count == 0)
        {
            TotalClaude5hSumText = "0% / 0%";
            AvgClaude5hPct = 0;
            AvgClaude5hPctText = "—";
            AvgClaudeWeeklyText = "—";
            TotalClaudeBarBrush = new SolidColorBrush(Color.FromArgb(255, 100, 116, 139));
        }
        else
        {
            var claudeMaxCap = claudeAccounts.Count * 100.0;
            var claude5hSum = claudeAccounts.Sum(a => Math.Clamp(a.Quotas.EffectiveClaudePct, 0, 100));
            var claude5hAvg = claude5hSum / claudeAccounts.Count;
            var claudeWeeklyAvg = claudeAccounts.Average(a => Math.Clamp(a.Quotas.PrimaryClaudeWeeklyPct, 0, 100));

            TotalClaude5hSumText = $"{claude5hSum:F0}% / {claudeMaxCap:F0}%";
            AvgClaude5hPct = claude5hAvg;
            AvgClaude5hPctText = $"%{claude5hAvg:F0}";
            AvgClaudeWeeklyText = _loc.Format("FleetWeeklyAvg", (int)Math.Round(claudeWeeklyAvg));
            TotalClaudeBarBrush = GetQuotaColorBrush(claude5hAvg);
        }

        BuildFleetModelCards();
    }

    private void BuildFleetModelCards()
    {
        var specs = new (string Key, string Title, Color Accent)[]
        {
            ("neon", "Gemini Neon", Color.FromArgb(255, 34, 211, 238)),
            ("carbon", "Gemini Carbon", Color.FromArgb(255, 56, 189, 248)),
            ("helium", "Gemini Helium", Color.FromArgb(255, 45, 212, 191)),
            ("hydrogen", "Gemini Hydrogen", Color.FromArgb(255, 16, 185, 129)),
            ("claude", "Claude 5.5", Color.FromArgb(255, 129, 140, 248)),
            ("image", Services.LocalizationService.Instance.IsTurkish ? "Görsel / Nano" : "Image / Nano", Color.FromArgb(255, 245, 158, 11)),
            ("flash", "Gemini Flash", Color.FromArgb(255, 96, 165, 250))
        };

        FleetModelCards.Clear();
        foreach (var (key, title, accent) in specs)
        {
            var values = new List<double>();
            foreach (var acc in _allAccounts)
            {
                var matches = acc.Quotas.Models
                    .Where(m => !Services.QuotaService.IsInternalUtilityModel(m.ModelId) &&
                                string.Equals(m.Family, key, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (matches.Count == 0)
                    continue;

                var isClaude = string.Equals(key, "claude", StringComparison.OrdinalIgnoreCase);
                var blocked = isClaude
                    ? acc.Quotas.IsClaudeWeeklyDepleted
                    : acc.Quotas.IsGeminiWeeklyDepleted;

                if (blocked)
                {
                    values.Add(0.0);
                    continue;
                }

                var fiveHourFamilyPct = matches.Min(m => m.RemainingPercent);
                double? poolWeeklyPct = isClaude
                    ? (acc.Quotas.PrimaryClaudeGroup?.Weekly?.RemainingPercent
                       ?? (acc.Quotas.SyncedAtUtc.HasValue && acc.Quotas.HasClaudeAccess ? acc.Quotas.ClaudeWeeklyPct : null))
                    : (acc.Quotas.PrimaryGeminiGroup?.Weekly?.RemainingPercent
                       ?? (acc.Quotas.SyncedAtUtc.HasValue ? acc.Quotas.GeminiWeeklyPct : null));

                values.Add(AccountQuotaSnapshot.ComputeEffectiveFiveHourPct(fiveHourFamilyPct, poolWeeklyPct, blocked));
            }

            if (values.Count == 0)
                continue;

            var avg = Math.Round(values.Average(), 1);
            var usableCount = values.Count(v => v > 1.0);
            FleetModelCards.Add(new FleetModelQuotaCard
            {
                FamilyKey = key,
                Title = title,
                AvgPct = avg,
                AvgPctText = $"%{avg:F0}",
                CoverageText = _loc.Format("OverviewModelCoverage", usableCount, values.Count),
                AccentBrush = new SolidColorBrush(accent),
                BarBrush = GetQuotaColorBrush(avg)
            });
        }
    }

    private static SolidColorBrush GetPillBrush(bool active) => active
        ? new SolidColorBrush(Color.FromArgb(52, 6, 182, 212))
        : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));

    private static SolidColorBrush GetQuotaColorBrush(double pct)
    {
        if (pct >= 50.0)
            return new SolidColorBrush(Color.FromArgb(255, 16, 185, 129));
        if (pct >= 20.0)
            return new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
        return new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
    }

    private void ApplyFilter(Guid? preferAccountId = null)
    {
        var targetId = preferAccountId ?? SelectedAccount?.Id;
        var q = SearchQuery.Trim();
        var filterKey = OverviewPlanFilter.Trim().ToUpperInvariant();
        var matches = _allAccounts.Where(a =>
        {
            if (filterKey == "PAID" && !a.IsPaidSubscription) return false;
            if (filterKey == "TRIAL" && a.PlanKind != SubscriptionPlanKind.Trial) return false;
            if (filterKey == "FREE" && a.PlanKind != SubscriptionPlanKind.Free) return false;
            if (filterKey == "VERIFY" && !(a.RequiresValidation || (a.LastError?.Contains("VALIDATION_REQUIRED", StringComparison.OrdinalIgnoreCase) == true))) return false;
            if (filterKey == "DEPLETED" && !a.Quotas.IsWeeklyExhausted && a.Status != AccountStatus.CoolingDown) return false;

            if (string.IsNullOrWhiteSpace(q))
                return true;

            return a.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   a.GroupName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   a.Email.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   a.TierName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   a.PlanKind.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   (q.Contains("ücretli", StringComparison.OrdinalIgnoreCase) && a.IsPaidSubscription) ||
                   (q.Contains("paralı", StringComparison.OrdinalIgnoreCase) && a.IsPaidSubscription) ||
                   (q.Contains("ücretsiz", StringComparison.OrdinalIgnoreCase) && a.PlanKind == SubscriptionPlanKind.Free) ||
                   (q.Contains("deneme", StringComparison.OrdinalIgnoreCase) && a.PlanKind == SubscriptionPlanKind.Trial);
        }).ToList();

        static int SortBucket(AccountProfile a)
        {
            if (a.Status == AccountStatus.Active && !a.Quotas.IsWeeklyExhausted) return 0;
            if (a.Quotas.IsWeeklyExhausted || a.Status is AccountStatus.CoolingDown or AccountStatus.Expired or AccountStatus.AuthError) return 3;
            if (a.RequiresValidation || (a.LastError?.Contains("VALIDATION_REQUIRED", StringComparison.OrdinalIgnoreCase) == true)) return 2;
            return 1;
        }

        var ordered = SortMode switch
        {
            AccountSortMode.QuotaDesc => matches
                .OrderByDescending(a => a.Quotas.OverallHealthPct)
                .ThenByDescending(a => a.Quotas.EffectiveWeeklyPct)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .ThenBy(a => a.CreatedAtUtc),

            AccountSortMode.QuotaAsc => matches
                .OrderBy(a => a.Quotas.OverallHealthPct)
                .ThenBy(a => a.Quotas.EffectiveWeeklyPct)
                .ThenBy(a => a.CreatedAtUtc),

            AccountSortMode.Gemini5hDesc => matches
                .OrderByDescending(a => a.Quotas.EffectiveGeminiPct)
                .ThenByDescending(a => a.Quotas.PrimaryGeminiWeeklyPct)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .ThenBy(a => a.CreatedAtUtc),

            AccountSortMode.Gemini5hAsc => matches
                .OrderBy(a => a.Quotas.EffectiveGeminiPct)
                .ThenBy(a => a.Quotas.PrimaryGeminiWeeklyPct)
                .ThenBy(a => a.CreatedAtUtc),

            AccountSortMode.Claude5hDesc => matches
                .OrderByDescending(a => a.Quotas.HasClaudeAccess ? 1 : 0)
                .ThenByDescending(a => a.Quotas.EffectiveClaudePct)
                .ThenByDescending(a => a.Quotas.PrimaryClaudeWeeklyPct)
                .ThenBy(a => a.CreatedAtUtc),

            AccountSortMode.WeeklyDesc => matches
                .OrderByDescending(a => a.Quotas.EffectiveWeeklyPct)
                .ThenByDescending(a => a.Quotas.OverallHealthPct)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .ThenBy(a => a.CreatedAtUtc),

            AccountSortMode.WeeklyAsc => matches
                .OrderBy(a => a.Quotas.EffectiveWeeklyPct)
                .ThenBy(a => a.Quotas.OverallHealthPct)
                .ThenBy(a => a.CreatedAtUtc),

            AccountSortMode.GeminiWeeklyDesc => matches
                .OrderByDescending(a => a.Quotas.IsGeminiWeeklyDepleted ? -1.0 : a.Quotas.PrimaryGeminiWeeklyPct)
                .ThenByDescending(a => a.Quotas.EffectiveGeminiPct)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .ThenBy(a => a.CreatedAtUtc),

            AccountSortMode.ClaudeWeeklyDesc => matches
                .OrderByDescending(a => a.Quotas.HasClaudeAccess ? 1 : 0)
                .ThenByDescending(a => a.Quotas.IsClaudeWeeklyDepleted ? -1.0 : a.Quotas.PrimaryClaudeWeeklyPct)
                .ThenByDescending(a => a.Quotas.EffectiveClaudePct)
                .ThenBy(a => a.CreatedAtUtc),

            AccountSortMode.NameAsc => matches
                .OrderBy(a => string.IsNullOrWhiteSpace(a.Label) ? a.Email : a.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.Email, StringComparer.OrdinalIgnoreCase),

            _ => matches
                .OrderBy(SortBucket)
                .ThenByDescending(a => a.IsPaidSubscription ? 1 : 0)
                .ThenByDescending(a => a.Quotas.OverallHealthPct)
                .ThenBy(a => a.CreatedAtUtc)
        };

        var desktopEmail = LiveDesktopSession.DesktopActiveEmail;
        var ideEmail = LiveDesktopSession.IdeActiveEmail;
        FilteredAccounts.Clear();
        foreach (var acc in ordered)
        {
            var isDesktopMatch = !string.IsNullOrWhiteSpace(desktopEmail) &&
                                 string.Equals(acc.Email, desktopEmail, StringComparison.OrdinalIgnoreCase);
            var isIdeMatch = !string.IsNullOrWhiteSpace(ideEmail) &&
                             string.Equals(acc.Email, ideEmail, StringComparison.OrdinalIgnoreCase);

            var vm = new AccountCardViewModel(acc)
            {
                IsDesktopAppActive = isDesktopMatch,
                IsIdeActive = isIdeMatch,
                IsLiveDesktopActive = isDesktopMatch || isIdeMatch,
                IsParentBusy = IsBusy
            };
            FilteredAccounts.Add(vm);
        }

        RebuildGroupedAccounts();

        var nextSelected = FilteredAccounts.FirstOrDefault(a => targetId.HasValue && a.Id == targetId.Value)
                           ?? FilteredAccounts.FirstOrDefault(a => a.IsActive)
                           ?? FilteredAccounts.FirstOrDefault();

        if (nextSelected is not null)
        {
            SelectAccount(nextSelected);
        }
        else
        {
            SelectedAccount = null;
            HasSelectedAccount = false;
        }
    }

    private void RebuildGroupedAccounts()
    {
        GroupedAccounts.Clear();
        if (FilteredAccounts.Count == 0)
            return;

        if (GroupMode == AccountGroupMode.None)
        {
            var avg = FilteredAccounts.Average(a => a.OverallHealthPct);
            GroupedAccounts.Add(new AccountGroupSection
            {
                Title = _loc.Get("GroupAllAccounts"),
                Subtitle = _loc.Format("GroupAvgQuota", (int)Math.Round(avg)),
                Count = FilteredAccounts.Count,
                AccentBrush = new SolidColorBrush(Color.FromArgb(255, 34, 211, 238)),
                Accounts = FilteredAccounts.ToList()
            });
            return;
        }

        if (GroupMode == AccountGroupMode.Plan)
        {
            var order = new (SubscriptionPlanKind Kind, string Key, Color Accent)[]
            {
                (SubscriptionPlanKind.PaidUltra, "PlanBadgeUltra", Color.FromArgb(255, 192, 132, 252)),
                (SubscriptionPlanKind.PaidPro, "PlanBadgePro", Color.FromArgb(255, 16, 185, 129)),
                (SubscriptionPlanKind.Trial, "PlanBadgeTrial", Color.FromArgb(255, 129, 140, 248)),
                (SubscriptionPlanKind.Free, "PlanBadgeFree", Color.FromArgb(255, 148, 163, 184))
            };

            foreach (var (kind, key, accent) in order)
            {
                var items = FilteredAccounts.Where(a => a.PlanKind == kind).ToList();
                if (items.Count == 0)
                    continue;

                var avg = items.Average(a => a.OverallHealthPct);
                GroupedAccounts.Add(new AccountGroupSection
                {
                    Title = _loc.Get(key),
                    Subtitle = _loc.Format("GroupAvgQuota", (int)Math.Round(avg)),
                    Count = items.Count,
                    AccentBrush = new SolidColorBrush(accent),
                    Accounts = items
                });
            }
            return;
        }

        var ungroupedTitle = _loc.Get("GroupUngrouped");
        var customGroups = FilteredAccounts
            .GroupBy(a => string.IsNullOrWhiteSpace(a.GroupName) ? ungroupedTitle : a.GroupName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => string.Equals(g.Key, ungroupedTitle, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var grp in customGroups)
        {
            var items = grp.ToList();
            var avg = items.Average(a => a.OverallHealthPct);
            GroupedAccounts.Add(new AccountGroupSection
            {
                Title = grp.Key,
                Subtitle = _loc.Format("GroupAvgQuota", (int)Math.Round(avg)),
                Count = items.Count,
                AccentBrush = string.Equals(grp.Key, ungroupedTitle, StringComparison.OrdinalIgnoreCase)
                    ? new SolidColorBrush(Color.FromArgb(255, 148, 163, 184))
                    : new SolidColorBrush(Color.FromArgb(255, 34, 211, 238)),
                Accounts = items
            });
        }
    }

    private void QueueAccountAlertEventsIfNeeded(AccountProfile acc)
    {
        if (acc.IsDeadOrRevoked)
        {
            if (_notifiedDeadAccountIds.Add(acc.Id))
            {
                var reason = acc.HealthCategory == AccountHealthCategory.TosViolation
                    ? _loc.Get("StatusTosViolation")
                    : (acc.LastError ?? _loc.Get("StatusAccountDead"));

                _trayService.ShowBalloon(
                    _loc.Get("TrayDeadAccountTitle"),
                    _loc.Format("TrayDeadAccountBody", acc.Email, reason));

                _cloudSync.QueueSyncEvent(
                    "ACCOUNT_DEAD",
                    _loc.Format("CloudNotifDeadTitle", acc.Email),
                    _loc.Format("CloudNotifDeadBody", acc.Email, reason),
                    "both");
            }
        }
        else
        {
            _notifiedDeadAccountIds.Remove(acc.Id);
        }

        if (acc.RequiresValidation || (acc.LastError?.Contains("VALIDATION_REQUIRED", StringComparison.OrdinalIgnoreCase) == true))
        {
            _cloudSync.QueueSyncEvent(
                "VALIDATION_REQUIRED",
                _loc.Format("CloudNotifValidationTitle", acc.Email),
                _loc.Format("CloudNotifValidationBody", acc.Email),
                "both");
        }

        if (acc.Quotas.IsWeeklyExhausted)
        {
            _cloudSync.QueueSyncEvent(
                "WEEKLY_EXHAUSTED",
                _loc.Format("CloudNotifWeeklyTitle", acc.Email),
                _loc.Format("CloudNotifWeeklyBody", acc.Email),
                "in_app");
        }
    }
}
