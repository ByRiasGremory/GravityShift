using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AntigravityAccountSwitcher.ViewModels;

public enum NavSection
{
    Overview,
    Accounts,
    Analytics,
    Gateway,
    Logs,
    Settings,
    About
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IVaultService _vaultService;
    private readonly IThemeService _themeService;
    private readonly ICloudAuthService _cloudAuth;
    private readonly ICloudSyncService _cloudSync;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly HashSet<NavSection> _loadedSections = [];
    private int _pageTransitionToken;
    private FrameworkElement? _rootElement;

    public LocalizationService Loc => LocalizationService.Instance;
    public DashboardViewModel Dashboard { get; }
    public AnalyticsViewModel Analytics { get; }
    public GatewayViewModel Gateway { get; }
    public AddAccountViewModel AddAccount { get; }
    public SettingsViewModel Settings { get; }
    public CloudAuthViewModel CloudAuth { get; }
    public IInjectionService InjectionService { get; }
    public IActivityLogService ActivityLogService { get; }

    [ObservableProperty]
    private NavSection _currentSection = NavSection.Accounts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverviewVisibility))]
    private bool _isOverviewVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountsVisibility))]
    private bool _isAccountsVisible = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AnalyticsVisibility))]
    private bool _isAnalyticsVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GatewayVisibility))]
    private bool _isGatewayVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LogsVisibility))]
    private bool _isLogsVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SettingsVisibility))]
    private bool _isSettingsVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AboutVisibility))]
    private bool _isAboutVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(ModeBadgeForeground))]
    private bool _isDryRunMode = true;

    [ObservableProperty]
    private string _themeToggleGlyph = "\uE706";

    [ObservableProperty]
    private string _modeBadgeText = string.Empty;

    [ObservableProperty]
    private bool _isAppBooting = true;

    [ObservableProperty]
    private string _appBootTitle = "GravityShift";

    [ObservableProperty]
    private string _appBootSubtitle = string.Empty;

    [ObservableProperty]
    private bool _isPageLoading;

    [ObservableProperty]
    private string _pageLoadingTitle = string.Empty;

    [ObservableProperty]
    private string _pageLoadingSubtitle = string.Empty;

    // -----------------------------------------------------------------------
    // Sidebar Cloud Status Card Properties
    // -----------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CloudDisconnectedVisibility))]
    [NotifyPropertyChangedFor(nameof(CloudConnectedVisibility))]
    private bool _isCloudConnected;

    public Visibility CloudDisconnectedVisibility => IsCloudConnected ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CloudConnectedVisibility => IsCloudConnected ? Visibility.Visible : Visibility.Collapsed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotCloudSyncing))]
    private bool _isCloudSyncing;

    public bool IsNotCloudSyncing => !IsCloudSyncing;

    [ObservableProperty]
    private string _cloudSidebarEmail = string.Empty;

    [ObservableProperty]
    private string _cloudSidebarSubtext = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CloudUnreadBadgeVisibility))]
    private string _cloudUnreadBadgeText = string.Empty;

    public Visibility CloudUnreadBadgeVisibility => string.IsNullOrWhiteSpace(CloudUnreadBadgeText)
        ? Visibility.Collapsed
        : Visibility.Visible;

    [ObservableProperty]
    private SolidColorBrush _cloudStatusDotBrush = new(Color.FromArgb(255, 100, 116, 139));

    public event Action? CloudAuthRequested;
    public event Action? CloudSignOutRequested;
    public event Action<string>? CloudAlertRaised;

    public Visibility OverviewVisibility => IsOverviewVisible ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AccountsVisibility => IsAccountsVisible ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AnalyticsVisibility => IsAnalyticsVisible ? Visibility.Visible : Visibility.Collapsed;
    public Visibility GatewayVisibility => IsGatewayVisible ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LogsVisibility => IsLogsVisible ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SettingsVisibility => IsSettingsVisible ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AboutVisibility => IsAboutVisible ? Visibility.Visible : Visibility.Collapsed;

    public SolidColorBrush OverviewNavBg => GetNavBg(CurrentSection == NavSection.Overview);
    public SolidColorBrush AccountsNavBg => GetNavBg(CurrentSection == NavSection.Accounts);
    public SolidColorBrush AnalyticsNavBg => GetNavBg(CurrentSection == NavSection.Analytics);
    public SolidColorBrush GatewayNavBg => GetNavBg(CurrentSection == NavSection.Gateway);
    public SolidColorBrush LogsNavBg => GetNavBg(CurrentSection == NavSection.Logs);
    public SolidColorBrush SettingsNavBg => GetNavBg(CurrentSection == NavSection.Settings);
    public SolidColorBrush AboutNavBg => GetNavBg(CurrentSection == NavSection.About);

    public Visibility OverviewIndicatorVis => CurrentSection == NavSection.Overview ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AccountsIndicatorVis => CurrentSection == NavSection.Accounts ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AnalyticsIndicatorVis => CurrentSection == NavSection.Analytics ? Visibility.Visible : Visibility.Collapsed;
    public Visibility GatewayIndicatorVis => CurrentSection == NavSection.Gateway ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LogsIndicatorVis => CurrentSection == NavSection.Logs ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SettingsIndicatorVis => CurrentSection == NavSection.Settings ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AboutIndicatorVis => CurrentSection == NavSection.About ? Visibility.Visible : Visibility.Collapsed;

    public SolidColorBrush ModeBadgeBackground => IsDryRunMode
        ? new SolidColorBrush(Color.FromArgb(35, 16, 185, 129))
        : new SolidColorBrush(Color.FromArgb(40, 245, 158, 11));

    public SolidColorBrush ModeBadgeForeground => IsDryRunMode
        ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
        : new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));

    public event Action<AppSettings>? SettingsUpdated;

    public MainViewModel(
        IVaultService vaultService,
        IThemeService themeService,
        IInjectionService injectionService,
        IActivityLogService activityLogService,
        ICloudAuthService cloudAuth,
        ICloudSyncService cloudSync,
        DashboardViewModel dashboard,
        AnalyticsViewModel analytics,
        GatewayViewModel gateway,
        AddAccountViewModel addAccount,
        SettingsViewModel settings,
        CloudAuthViewModel cloudAuthVm)
    {
        _vaultService = vaultService;
        _themeService = themeService;
        _cloudAuth = cloudAuth;
        _cloudSync = cloudSync;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        InjectionService = injectionService;
        ActivityLogService = activityLogService;
        Dashboard = dashboard;
        Analytics = analytics;
        Gateway = gateway;
        AddAccount = addAccount;
        Settings = settings;
        CloudAuth = cloudAuthVm;

        AddAccount.AccountAuthenticated += async profile =>
        {
            var isReauth = AddAccount.IsReauthMode;
            await Dashboard.AddOrUpdateAccountAsync(profile, rejectDuplicate: !isReauth);
        };

        Settings.SettingsChanged += OnSettingsChanged;
        _cloudAuth.SessionChanged += _ => _dispatcherQueue.TryEnqueue(RefreshCloudSidebarCard);
        _cloudSync.SyncStatusChanged += () => _dispatcherQueue.TryEnqueue(RefreshCloudSidebarCard);
        _cloudSync.RemoteWipeExecuted += msg => _dispatcherQueue.TryEnqueue(async () =>
        {
            Settings.SyncMode = CloudSyncMode.LocalOnly;
            Settings.CloudDeviceId = string.Empty;
            await Dashboard.ReloadFromVaultAsync(Settings.ToSettings());
            RefreshCloudSidebarCard();
            CloudAlertRaised?.Invoke(msg);
        });
        _cloudSync.SessionRevokedDetected += msg => _dispatcherQueue.TryEnqueue(() =>
        {
            Settings.SyncMode = CloudSyncMode.LocalOnly;
            Settings.CloudDeviceId = string.Empty;
            RefreshCloudSidebarCard();
            CloudAlertRaised?.Invoke(msg);
        });
    }

    public async Task InitializeAsync(FrameworkElement rootElement)
    {
        _rootElement = rootElement;
        IsAppBooting = true;
        AppBootTitle = Loc.Get("PreloaderStartupTitle");
        AppBootSubtitle = Loc.Get("PreloaderLoadingVault");

        try
        {
            var loadedSettings = await _vaultService.LoadSettingsAsync();
            var session = await _cloudAuth.LoadSessionAsync();
            if (loadedSettings.SyncAppearancePreferences && !string.IsNullOrWhiteSpace(session?.PreferredTheme))
            {
                loadedSettings.Theme = string.Equals(session.PreferredTheme, "light", StringComparison.OrdinalIgnoreCase)
                    ? "Light"
                    : "Dark";
            }

            Loc.SetLanguage(loadedSettings.Language);
            _themeService.Initialize(rootElement, loadedSettings.Theme);
            Settings.LoadFrom(loadedSettings);
            _cloudSync.UpdateSettingsSnapshot(loadedSettings);

            ApplySettingsVisuals(loadedSettings);
            RefreshCloudSidebarCard();
            AppBootTitle = Loc.Get("PreloaderStartupTitle");
            AppBootSubtitle = Loc.Get("PreloaderLoadingAccounts");

            await Dashboard.InitializeAsync(loadedSettings, onLocalDataReady: async () =>
            {
                AppBootSubtitle = Loc.Get("PreloaderLoadingAnalytics");
                await Analytics.RefreshAsync();
                await Gateway.InitializeAsync();
                _loadedSections.Add(CurrentSection);
                await Task.Delay(320);
                IsAppBooting = false;
            });

            if (loadedSettings.SyncMode != CloudSyncMode.LocalOnly && _cloudAuth.HasActiveSession)
            {
                _ = RunCloudPeriodicSyncAsync();
            }
        }
        finally
        {
            IsAppBooting = false;
        }
    }

    partial void OnCurrentSectionChanged(NavSection value)
    {
        IsOverviewVisible = value == NavSection.Overview;
        IsAccountsVisible = value == NavSection.Accounts;
        IsAnalyticsVisible = value == NavSection.Analytics;
        IsGatewayVisible = value == NavSection.Gateway;
        IsLogsVisible = value == NavSection.Logs;
        IsSettingsVisible = value == NavSection.Settings;
        IsAboutVisible = value == NavSection.About;

        OnPropertyChanged(nameof(OverviewNavBg));
        OnPropertyChanged(nameof(AccountsNavBg));
        OnPropertyChanged(nameof(AnalyticsNavBg));
        OnPropertyChanged(nameof(GatewayNavBg));
        OnPropertyChanged(nameof(LogsNavBg));
        OnPropertyChanged(nameof(SettingsNavBg));
        OnPropertyChanged(nameof(AboutNavBg));
        OnPropertyChanged(nameof(OverviewIndicatorVis));
        OnPropertyChanged(nameof(AccountsIndicatorVis));
        OnPropertyChanged(nameof(AnalyticsIndicatorVis));
        OnPropertyChanged(nameof(GatewayIndicatorVis));
        OnPropertyChanged(nameof(LogsIndicatorVis));
        OnPropertyChanged(nameof(SettingsIndicatorVis));
        OnPropertyChanged(nameof(AboutIndicatorVis));

        if (!IsAppBooting)
            _ = RunPageTransitionAsync(value);
    }

    private async Task RunPageTransitionAsync(NavSection section)
    {
        var token = ++_pageTransitionToken;
        var isFirstVisit = !_loadedSections.Contains(section);

        PageLoadingTitle = section switch
        {
            NavSection.Overview => Loc.Get("NavOverview"),
            NavSection.Accounts => Loc.Get("NavAccounts"),
            NavSection.Analytics => Loc.Get("NavAnalytics"),
            NavSection.Gateway => "3. Parti Modeller & Gateway",
            NavSection.Logs => Loc.Get("NavLogs"),
            NavSection.Settings => Loc.Get("NavSettings"),
            NavSection.About => Loc.Get("NavAbout"),
            _ => Loc.Get("AppTitle")
        };

        PageLoadingSubtitle = section switch
        {
            NavSection.Overview => Loc.Get("PreloaderLoadingOverview"),
            NavSection.Accounts => Loc.Get("PreloaderLoadingAccounts"),
            NavSection.Analytics => Loc.Get("PreloaderLoadingAnalytics"),
            NavSection.Logs => Loc.Get("PreloaderLoadingLogs"),
            NavSection.Settings => Loc.Get("PreloaderLoadingSettings"),
            NavSection.About => Loc.Get("PreloaderLoadingAbout"),
            _ => Loc.Get("PreloaderPreparingView")
        };

        if (!isFirstVisit)
        {
            IsPageLoading = false;
            if (section == NavSection.Analytics)
                await Analytics.RefreshAsync();
            else if (section == NavSection.Logs)
                Dashboard.ApplyLogFilter();
            else if (section is NavSection.Accounts or NavSection.Overview)
                Dashboard.RefreshDesktopSession();
            else if (section == NavSection.Settings && Settings.IsCloudSignedIn && Settings.CloudDevices.Count == 0)
                _ = Settings.RefreshDevicesCommand.ExecuteAsync(null);
            return;
        }

        IsPageLoading = true;
        try
        {
            await Task.Yield();

            if (section == NavSection.Analytics)
            {
                await Analytics.RefreshAsync();
            }
            else if (section == NavSection.Logs)
            {
                Dashboard.ApplyLogFilter();
            }
            else if (section is NavSection.Accounts or NavSection.Overview)
            {
                Dashboard.RefreshDesktopSession();
            }
            else if (section == NavSection.Settings && Settings.IsCloudSignedIn && Settings.CloudDevices.Count == 0)
            {
                _ = Settings.RefreshDevicesCommand.ExecuteAsync(null);
            }

            // Let WinUI layout/render the newly visible page behind the preloader before fading out
            await Task.Delay(140);
            _loadedSections.Add(section);
        }
        finally
        {
            if (token == _pageTransitionToken)
                IsPageLoading = false;
        }
    }

    [RelayCommand]
    private void NavigateTo(string sectionName)
    {
        if (Enum.TryParse<NavSection>(sectionName, out var section))
            CurrentSection = section;
    }

    [RelayCommand]
    private void ToggleTheme() => Settings.IsDarkTheme = !Settings.IsDarkTheme;

    [RelayCommand]
    private void SelectLanguage(string languageCode) => Settings.SetLanguageByCode(languageCode);

    [RelayCommand]
    private void RequestCloudConnect() => CloudAuthRequested?.Invoke();

    [RelayCommand]
    private void RequestCloudSignOut() => CloudSignOutRequested?.Invoke();

    [RelayCommand]
    private async Task SyncCloudNowAsync()
    {
        if (IsCloudSyncing) return;
        await RunCloudPeriodicSyncAsync();
    }

    public async Task RunCloudHeartbeatPollAsync()
    {
        var current = Settings.ToSettings();
        if (current.SyncMode == CloudSyncMode.LocalOnly || !_cloudAuth.HasActiveSession || _cloudSync.IsSyncing)
            return;

        var localRevision = _cloudAuth.CurrentSession?.VaultRevision;
        var outcome = await _cloudSync.HandleHeartbeatAsync(current);
        if (!outcome.Success || !_cloudAuth.HasActiveSession || current.SyncMode == CloudSyncMode.LocalOnly)
            return;

        if (!string.IsNullOrWhiteSpace(outcome.VaultRevision) &&
            !string.Equals(outcome.VaultRevision, localRevision, StringComparison.Ordinal))
        {
            var syncRes = await _cloudSync.SyncNowAsync(current);
            NotifyRemoteVaultChanges(syncRes);
        }
    }

    public async Task RunCloudPeriodicSyncAsync()
    {
        var current = Settings.ToSettings();
        if (current.SyncMode == CloudSyncMode.LocalOnly || !_cloudAuth.HasActiveSession)
            return;

        await _cloudSync.HandleHeartbeatAsync(current);
        if (_cloudAuth.HasActiveSession && current.SyncMode != CloudSyncMode.LocalOnly)
        {
            var syncRes = await _cloudSync.SyncNowAsync(current);
            NotifyRemoteVaultChanges(syncRes);
        }
    }

    private void NotifyRemoteVaultChanges(CloudSyncResult syncRes)
    {
        if (!syncRes.Success)
            return;

        if (syncRes.DeletedCount > 0 && syncRes.DownloadedCount > 0)
        {
            CloudAlertRaised?.Invoke(
                $"Bulut senkronizasyonu: {syncRes.DeletedCount} hesap kaldırıldı, {syncRes.DownloadedCount} hesap güncellendi.");
        }
        else if (syncRes.DeletedCount > 0)
        {
            var detail = syncRes.DeletedEmails.Count > 0
                ? $" ({string.Join(", ", syncRes.DeletedEmails.Take(3))})"
                : string.Empty;
            CloudAlertRaised?.Invoke(
                $"Web panelinden {syncRes.DeletedCount} hesap kaldırıldı ve yerel kasadan silindi{detail}.");
        }
        else if (syncRes.DownloadedCount > 0)
        {
            CloudAlertRaised?.Invoke(
                $"Buluttan {syncRes.DownloadedCount} hesap güncellendi.");
        }
    }

    private void RefreshCloudSidebarCard()
    {
        var settings = Settings.ToSettings();
        var session = _cloudAuth.CurrentSession;
        var connected = settings.SyncMode != CloudSyncMode.LocalOnly &&
                        session is not null &&
                        !string.IsNullOrWhiteSpace(session.RefreshToken);

        IsCloudConnected = connected;
        IsCloudSyncing = _cloudSync.IsSyncing;

        if (!connected || session is null)
        {
            CloudSidebarEmail = Loc.Get("CloudLocalVaultLabel");
            CloudSidebarSubtext = string.Empty;
            CloudUnreadBadgeText = string.Empty;
            CloudStatusDotBrush = new SolidColorBrush(Color.FromArgb(255, 100, 116, 139));
            return;
        }

        CloudSidebarEmail = session.UserEmail;
        CloudUnreadBadgeText = _cloudSync.UnreadNotificationsCount > 0
            ? _cloudSync.UnreadNotificationsCount.ToString()
            : string.Empty;

        if (_cloudSync.IsSyncing)
        {
            CloudSidebarSubtext = Loc.Get("CloudSyncingText");
            CloudStatusDotBrush = new SolidColorBrush(Color.FromArgb(255, 6, 182, 212)); // Cyan
        }
        else if (!string.IsNullOrWhiteSpace(_cloudSync.LastError))
        {
            CloudSidebarSubtext = Loc.Get("CloudOfflineStatus");
            CloudStatusDotBrush = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)); // Amber
        }
        else
        {
            CloudSidebarSubtext = session.LastSyncAtUtc.HasValue
                ? Loc.Format("CloudSyncedAt", session.LastSyncAtUtc.Value.ToLocalTime().ToString("HH:mm"))
                : Loc.Get("NeverSynced");
            CloudStatusDotBrush = new SolidColorBrush(Color.FromArgb(255, 16, 185, 129)); // Emerald
        }
    }

    private void OnSettingsChanged(AppSettings updated)
    {
        Loc.SetLanguage(updated.Language);
        if (_rootElement is not null)
            _themeService.SetTheme(_rootElement, updated.Theme);

        ApplySettingsVisuals(updated);
        Dashboard.UpdateSettingsSnapshot(updated);
        Dashboard.RefreshLocalization();
        Analytics.RefreshLocalization();
        Settings.RefreshLocalization();
        RefreshCloudSidebarCard();
        SettingsUpdated?.Invoke(updated);
    }

    public async Task<BackupRestoreResult> RestoreFromEncryptedBackupAsync(
        BackupPayload payload,
        BackupRestoreMode mode,
        bool restoreSettings,
        CancellationToken ct = default)
    {
        var current = (await _vaultService.LoadAccountsAsync(ct)).ToList();
        var added = 0;
        var updated = 0;
        List<AccountProfile> resultList;

        if (mode == BackupRestoreMode.ReplaceAll)
        {
            resultList = payload.Accounts.ToList();
            added = resultList.Count;
        }
        else
        {
            resultList = current;
            foreach (var incoming in payload.Accounts)
            {
                var idx = resultList.FindIndex(a =>
                    a.Id == incoming.Id ||
                    (!string.IsNullOrWhiteSpace(incoming.Email) &&
                     string.Equals(a.Email, incoming.Email, StringComparison.OrdinalIgnoreCase)));

                if (idx >= 0)
                {
                    incoming.Id = resultList[idx].Id;
                    resultList[idx] = incoming;
                    updated++;
                }
                else
                {
                    resultList.Add(incoming);
                    added++;
                }
            }
        }

        await _vaultService.SaveAccountsAsync(resultList, ct);

        var settingsRestored = false;
        if (restoreSettings && payload.Settings is not null)
        {
            await _vaultService.SaveSettingsAsync(payload.Settings, ct);
            Settings.LoadFrom(payload.Settings);
            Loc.SetLanguage(payload.Settings.Language);
            if (_rootElement is not null)
                _themeService.SetTheme(_rootElement, payload.Settings.Theme);
            ApplySettingsVisuals(payload.Settings);
            SettingsUpdated?.Invoke(payload.Settings);
            settingsRestored = true;
        }

        await Dashboard.ReloadFromVaultAsync(Settings.ToSettings(), ct);
        Dashboard.RefreshLocalization();

        ActivityLogService.Log(
            "BACKUP",
            "Şifreli yedek kasaya geri yüklendi.",
            null,
            $"Mod: {mode} | Toplam: {resultList.Count} | Eklenen: {added} | Güncellenen: {updated} | Ayarlar: {(settingsRestored ? "Geri yüklendi" : "Korundu")}");

        return new BackupRestoreResult(
            TotalAccountsAfter: resultList.Count,
            AddedCount: added,
            UpdatedCount: updated,
            SettingsRestored: settingsRestored,
            BackupCreatedAtUtc: payload.ExportedAtUtc);
    }

    private void ApplySettingsVisuals(AppSettings settings)
    {
        var isDark = !string.Equals(settings.Theme, "Light", StringComparison.OrdinalIgnoreCase);
        ThemeToggleGlyph = isDark ? "\uE706" : "\uE708";
        IsDryRunMode = settings.IsDryRunMode;
        ModeBadgeText = IsDryRunMode ? Loc.Get("BadgeDryRun") : Loc.Get("BadgeLiveMode");
    }

    private static SolidColorBrush GetNavBg(bool selected) => selected
        ? new SolidColorBrush(Color.FromArgb(40, 6, 182, 212))
        : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
}
