using System.Collections.ObjectModel;
using System.Diagnostics;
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

public sealed class CloudDeviceDisplayItem
{
    public string Id { get; init; } = string.Empty;
    public string DeviceName { get; init; } = string.Empty;
    public bool IsCurrent { get; init; }
    public bool IsRevoked { get; init; }
    public string HardwareLine { get; init; } = string.Empty;
    public string LastSeenLine { get; init; } = string.Empty;
    public string AntigravityStatusText { get; init; } = string.Empty;
    public Visibility CurrentBadgeVisibility => IsCurrent ? Visibility.Visible : Visibility.Collapsed;
    public Visibility RevokeButtonVisibility => !IsCurrent && !IsRevoked ? Visibility.Visible : Visibility.Collapsed;
    public Visibility RevokedBadgeVisibility => IsRevoked ? Visibility.Visible : Visibility.Collapsed;
    public string CurrentBadgeText => LocalizationService.Instance.Get("CloudDeviceCurrentBadge");
    public string RevokeButtonText => LocalizationService.Instance.Get("CloudDeviceRevokeBtn");
    public string RevokedBadgeText => LocalizationService.Instance.Get("CloudDeviceRevokedBadge");
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private static readonly string[] LanguageCodes =
    [
        "tr-TR",
        "en-US",
        "de-DE",
        "ru-RU",
        "zh-CN",
        "es-ES",
        "fr-FR",
        "ja-JP"
    ];

    private readonly IVaultService _vaultService;
    private readonly IStartupService _startupService;
    private readonly ICloudAuthService _cloudAuth;
    private readonly ICloudSyncService _cloudSync;
    private readonly DispatcherQueue _dispatcherQueue;
    private bool _suppressSave;

    [ObservableProperty]
    private bool _isDarkTheme = true;

    [ObservableProperty]
    private int _selectedLanguageIndex; // 0..7 matching LanguageCodes

    [ObservableProperty]
    private bool _isDryRunMode = true;

    [ObservableProperty]
    private bool _confirmBeforeLiveSwitch = true;

    [ObservableProperty]
    private bool _autoRelaunchAntigravity;

    [ObservableProperty]
    private bool _minimizeToTrayOnClose = true;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _startMinimizedToTray = true;

    [ObservableProperty]
    private bool _autoRefreshEnabled = true;

    [ObservableProperty]
    private int _autoRefreshIntervalMinutes = 5;

    [ObservableProperty]
    private bool _autoCheckUpdates = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedTargetModeIndex))]
    private SwitchTargetMode _targetMode = SwitchTargetMode.Both;

    // -----------------------------------------------------------------------
    // Smart Quota Exhaustion Detection & Auto-Failover
    // -----------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedFailoverModeIndex))]
    private QuotaFailoverMode _quotaFailoverMode = QuotaFailoverMode.NotifyAndAsk;

    public int SelectedFailoverModeIndex
    {
        get => (int)QuotaFailoverMode;
        set
        {
            var next = (QuotaFailoverMode)Math.Clamp(value, 0, 2);
            if (QuotaFailoverMode != next) QuotaFailoverMode = next;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedFailoverPlanScopeIndex))]
    private FailoverPlanScope _failoverPlanScope = FailoverPlanScope.All;

    public int SelectedFailoverPlanScopeIndex
    {
        get => (int)FailoverPlanScope;
        set
        {
            var next = (FailoverPlanScope)Math.Clamp(value, 0, 4);
            if (FailoverPlanScope != next) FailoverPlanScope = next;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedFailoverStrategyIndex))]
    private FailoverStrategy _failoverStrategy = FailoverStrategy.Highest5hQuota;

    public int SelectedFailoverStrategyIndex
    {
        get => (int)FailoverStrategy;
        set
        {
            var next = (FailoverStrategy)Math.Clamp(value, 0, 5);
            if (FailoverStrategy != next) FailoverStrategy = next;
        }
    }

    [ObservableProperty]
    private int _failoverCooldownSeconds = 90;

    public int SelectedTargetModeIndex
    {
        get => TargetMode switch
        {
            SwitchTargetMode.DesktopAppOnly => 1,
            SwitchTargetMode.IdeOnly => 2,
            _ => 0
        };
        set
        {
            var next = value switch
            {
                1 => SwitchTargetMode.DesktopAppOnly,
                2 => SwitchTargetMode.IdeOnly,
                _ => SwitchTargetMode.Both
            };
            if (TargetMode != next)
                TargetMode = next;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExePathValid))]
    [NotifyPropertyChangedFor(nameof(ExePathStatusText))]
    [NotifyPropertyChangedFor(nameof(ExePathStatusBrush))]
    private string _antigravityExecutablePath = AppSettings.GetDefaultExePath();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAppDataPathValid))]
    [NotifyPropertyChangedFor(nameof(AppDataPathStatusText))]
    [NotifyPropertyChangedFor(nameof(AppDataPathStatusBrush))]
    private string _antigravityAppDataPath = AppSettings.GetDefaultAppDataPath();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdeExePathValid))]
    [NotifyPropertyChangedFor(nameof(IdeExePathStatusText))]
    [NotifyPropertyChangedFor(nameof(IdeExePathStatusBrush))]
    private string _antigravityIdeExecutablePath = AppSettings.GetDefaultIdeExePath();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdeStateDbPathValid))]
    [NotifyPropertyChangedFor(nameof(IdeStateDbPathStatusText))]
    [NotifyPropertyChangedFor(nameof(IdeStateDbPathStatusBrush))]
    private string _antigravityIdeStateDbPath = AppSettings.GetDefaultIdeStateDbPath();

    // -----------------------------------------------------------------------
    // GravityShift Cloud & Connected Devices
    // -----------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSyncModeIndex))]
    [NotifyPropertyChangedFor(nameof(IsCloudModeActive))]
    private CloudSyncMode _syncMode = CloudSyncMode.LocalOnly;

    public int SelectedSyncModeIndex
    {
        get => SyncMode == CloudSyncMode.LocalOnly ? 0 : 1;
        set
        {
            var next = value <= 0 ? CloudSyncMode.LocalOnly : CloudSyncMode.OfficialCloud;
            if (SyncMode != next)
            {
                SyncMode = next;
                CloudBaseUrl = CloudAuthViewModel.OfficialCloudUrl;
            }
        }
    }

    public bool IsCloudModeActive => SyncMode != CloudSyncMode.LocalOnly;

    [ObservableProperty]
    private string _cloudBaseUrl = CloudAuthViewModel.OfficialCloudUrl;

    [ObservableProperty]
    private bool _syncAppearancePreferences;

    [ObservableProperty]
    private string _cloudDeviceId = string.Empty;

    [ObservableProperty]
    private string _cloudCustomDeviceName = Environment.MachineName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotSignedInVisibility))]
    [NotifyPropertyChangedFor(nameof(SignedInVisibility))]
    private bool _isCloudSignedIn;

    public Visibility NotSignedInVisibility => IsCloudSignedIn ? Visibility.Collapsed : Visibility.Visible;
    public Visibility SignedInVisibility => IsCloudSignedIn ? Visibility.Visible : Visibility.Collapsed;

    [ObservableProperty]
    private string _cloudAccountEmail = string.Empty;

    [ObservableProperty]
    private string _cloudAccountDisplayName = string.Empty;

    [ObservableProperty]
    private string _cloudServerDisplay = string.Empty;

    [ObservableProperty]
    private string _cloudLastSyncDisplay = string.Empty;

    [ObservableProperty]
    private string _cloudUnreadDisplay = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotCloudBusy))]
    private bool _isCloudBusy;

    public bool IsNotCloudBusy => !IsCloudBusy;

    [ObservableProperty]
    private string _cloudStatusMessage = string.Empty;

    [ObservableProperty]
    private bool _cloudStatusIsError;

    [ObservableProperty]
    private bool _hasNoDevices = true;

    public ObservableCollection<CloudDeviceDisplayItem> CloudDevices { get; } = [];

    public bool IsExePathValid =>
        !string.IsNullOrWhiteSpace(AntigravityExecutablePath) && File.Exists(AntigravityExecutablePath);

    public bool IsAppDataPathValid =>
        !string.IsNullOrWhiteSpace(AntigravityAppDataPath) && Directory.Exists(AntigravityAppDataPath);

    public bool IsIdeExePathValid =>
        !string.IsNullOrWhiteSpace(AntigravityIdeExecutablePath) && File.Exists(AntigravityIdeExecutablePath);

    public bool IsIdeStateDbPathValid =>
        !string.IsNullOrWhiteSpace(AntigravityIdeStateDbPath) && File.Exists(AntigravityIdeStateDbPath);

    public string ExePathStatusText => LocalizationService.Instance.Get(
        IsExePathValid ? "SettingsPathFound" : "SettingsPathNotInstalled");

    public SolidColorBrush ExePathStatusBrush => IsExePathValid
        ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
        : new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));

    public string AppDataPathStatusText => LocalizationService.Instance.Get(
        IsAppDataPathValid ? "SettingsPathFound" : "SettingsPathNotInstalled");

    public SolidColorBrush AppDataPathStatusBrush => IsAppDataPathValid
        ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
        : new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));

    public string IdeExePathStatusText => LocalizationService.Instance.Get(
        IsIdeExePathValid ? "SettingsPathFound" : "SettingsPathNotInstalled");

    public SolidColorBrush IdeExePathStatusBrush => IsIdeExePathValid
        ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
        : new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));

    public string IdeStateDbPathStatusText => LocalizationService.Instance.Get(
        IsIdeStateDbPathValid ? "SettingsPathFound" : "SettingsPathNotInstalled");

    public SolidColorBrush IdeStateDbPathStatusBrush => IsIdeStateDbPathValid
        ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
        : new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));

    public event Action<AppSettings>? SettingsChanged;

    public SettingsViewModel(
        IVaultService vaultService,
        IStartupService startupService,
        ICloudAuthService cloudAuth,
        ICloudSyncService cloudSync)
    {
        _vaultService = vaultService;
        _startupService = startupService;
        _cloudAuth = cloudAuth;
        _cloudSync = cloudSync;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        _cloudAuth.SessionChanged += _ => _dispatcherQueue.TryEnqueue(RefreshCloudStateFromSession);
        _cloudSync.SyncStatusChanged += () => _dispatcherQueue.TryEnqueue(RefreshCloudStateFromSession);
    }

    public void LoadFrom(AppSettings settings)
    {
        _suppressSave = true;
        try
        {
            IsDarkTheme = !string.Equals(settings.Theme, "Light", StringComparison.OrdinalIgnoreCase);
            var normalized = LocalizationService.NormalizeLanguageCode(settings.Language);
            var idx = Array.FindIndex(LanguageCodes, c => string.Equals(c, normalized, StringComparison.OrdinalIgnoreCase));
            SelectedLanguageIndex = idx >= 0 ? idx : 0;
            IsDryRunMode = settings.IsDryRunMode;
            ConfirmBeforeLiveSwitch = settings.ConfirmBeforeLiveSwitch;
            AutoRelaunchAntigravity = settings.AutoRelaunchAntigravity;
            MinimizeToTrayOnClose = settings.MinimizeToTrayOnClose;
            StartWithWindows = _startupService.IsStartupEnabled() || settings.StartWithWindows;
            StartMinimizedToTray = settings.StartMinimizedToTray;
            AutoRefreshEnabled = settings.AutoRefreshEnabled;
            AutoRefreshIntervalMinutes = Math.Clamp(settings.AutoRefreshIntervalMinutes, 1, 60);
            AutoCheckUpdates = settings.AutoCheckUpdates;
            TargetMode = settings.TargetMode;
            AntigravityExecutablePath = settings.AntigravityExecutablePath;
            AntigravityAppDataPath = settings.AntigravityAppDataPath;
            AntigravityIdeExecutablePath = settings.AntigravityIdeExecutablePath;
            AntigravityIdeStateDbPath = settings.AntigravityIdeStateDbPath;

            SyncMode = settings.SyncMode == CloudSyncMode.LocalOnly
                ? CloudSyncMode.LocalOnly
                : CloudSyncMode.OfficialCloud;
            CloudBaseUrl = CloudAuthViewModel.OfficialCloudUrl;
            SyncAppearancePreferences = settings.SyncAppearancePreferences;
            CloudDeviceId = settings.CloudDeviceId;
            CloudCustomDeviceName = string.IsNullOrWhiteSpace(settings.CloudCustomDeviceName)
                ? Environment.MachineName
                : settings.CloudCustomDeviceName;
            QuotaFailoverMode = settings.QuotaFailoverMode;
            FailoverPlanScope = settings.FailoverPlanScope;
            FailoverStrategy = settings.FailoverStrategy;
            FailoverCooldownSeconds = Math.Clamp(settings.FailoverCooldownSeconds, 15, 600);
        }
        finally
        {
            _suppressSave = false;
        }

        RefreshCloudStateFromSession();
    }

    public void RefreshCloudStateFromSession()
    {
        var session = _cloudAuth.CurrentSession;
        IsCloudSignedIn = session is not null && !string.IsNullOrWhiteSpace(session.RefreshToken);

        if (session is not null)
        {
            CloudAccountEmail = session.UserEmail;
            CloudAccountDisplayName = string.IsNullOrWhiteSpace(session.DisplayName) ? session.UserEmail : session.DisplayName;
            CloudServerDisplay = session.ServerBaseUrl;

            var loc = LocalizationService.Instance;
            CloudLastSyncDisplay = session.LastSyncAtUtc.HasValue
                ? loc.Format("CloudSyncedAt", session.LastSyncAtUtc.Value.ToLocalTime().ToString("g"))
                : loc.Get("NeverSynced");

            CloudUnreadDisplay = session.UnreadNotificationsCount > 0
                ? loc.Format("CloudUnreadBadge", session.UnreadNotificationsCount)
                : string.Empty;
        }
        else
        {
            CloudAccountEmail = string.Empty;
            CloudAccountDisplayName = string.Empty;
            CloudServerDisplay = string.Empty;
            CloudLastSyncDisplay = string.Empty;
            CloudUnreadDisplay = string.Empty;
            CloudDevices.Clear();
            HasNoDevices = true;
        }
    }

    public void SetLanguageByCode(string code)
    {
        var normalized = LocalizationService.NormalizeLanguageCode(code);
        var idx = Array.FindIndex(LanguageCodes, c => string.Equals(c, normalized, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            SelectedLanguageIndex = idx;
    }

    public AppSettings ToSettings() => new()
    {
        Theme = IsDarkTheme ? "Dark" : "Light",
        Language = LanguageCodes[Math.Clamp(SelectedLanguageIndex, 0, LanguageCodes.Length - 1)],
        IsDryRunMode = IsDryRunMode,
        ConfirmBeforeLiveSwitch = ConfirmBeforeLiveSwitch,
        AutoRelaunchAntigravity = AutoRelaunchAntigravity,
        MinimizeToTrayOnClose = MinimizeToTrayOnClose,
        StartWithWindows = StartWithWindows,
        StartMinimizedToTray = StartMinimizedToTray,
        AutoRefreshEnabled = AutoRefreshEnabled,
        AutoRefreshIntervalMinutes = Math.Clamp(AutoRefreshIntervalMinutes, 1, 60),
        AutoCheckUpdates = AutoCheckUpdates,
        TargetMode = TargetMode,
        AntigravityExecutablePath = AntigravityExecutablePath.Trim(),
        AntigravityAppDataPath = AntigravityAppDataPath.Trim(),
        AntigravityIdeExecutablePath = AntigravityIdeExecutablePath.Trim(),
        AntigravityIdeStateDbPath = AntigravityIdeStateDbPath.Trim(),
        SyncMode = SyncMode == CloudSyncMode.LocalOnly
            ? CloudSyncMode.LocalOnly
            : CloudSyncMode.OfficialCloud,
        CloudBaseUrl = CloudAuthViewModel.OfficialCloudUrl,
        SyncAppearancePreferences = SyncAppearancePreferences,
        CloudDeviceId = CloudDeviceId.Trim(),
        CloudCustomDeviceName = CloudCustomDeviceName.Trim(),
        QuotaFailoverMode = QuotaFailoverMode,
        FailoverPlanScope = FailoverPlanScope,
        FailoverStrategy = FailoverStrategy,
        FailoverCooldownSeconds = Math.Clamp(FailoverCooldownSeconds, 15, 600)
    };

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(ExePathStatusText));
        OnPropertyChanged(nameof(AppDataPathStatusText));
        OnPropertyChanged(nameof(IdeExePathStatusText));
        OnPropertyChanged(nameof(IdeStateDbPathStatusText));
        RefreshCloudStateFromSession();
    }

    public string AutoDetectPaths()
    {
        var suite = AntigravityPathDetector.DetectSuite();
        if (suite.DesktopExeFound)
            AntigravityExecutablePath = suite.DesktopExePath;
        if (suite.DesktopAppDataFound)
            AntigravityAppDataPath = suite.DesktopAppDataPath;
        if (suite.IdeExeFound)
            AntigravityIdeExecutablePath = suite.IdeExePath;
        if (suite.IdeStateDbFound)
            AntigravityIdeStateDbPath = suite.IdeStateDbPath;

        OnPropertyChanged(nameof(IsExePathValid));
        OnPropertyChanged(nameof(ExePathStatusText));
        OnPropertyChanged(nameof(ExePathStatusBrush));
        OnPropertyChanged(nameof(IsAppDataPathValid));
        OnPropertyChanged(nameof(AppDataPathStatusText));
        OnPropertyChanged(nameof(AppDataPathStatusBrush));
        OnPropertyChanged(nameof(IsIdeExePathValid));
        OnPropertyChanged(nameof(IdeExePathStatusText));
        OnPropertyChanged(nameof(IdeExePathStatusBrush));
        OnPropertyChanged(nameof(IsIdeStateDbPathValid));
        OnPropertyChanged(nameof(IdeStateDbPathStatusText));
        OnPropertyChanged(nameof(IdeStateDbPathStatusBrush));

        var loc = LocalizationService.Instance;
        var found = loc.Get("SettingsPathFound");
        var notInstalled = loc.Get("SettingsPathNotInstalled");
        return loc.Format(
            "SettingsAutoDetectSuiteResult",
            suite.DesktopExeFound ? found : notInstalled,
            suite.DesktopAppDataFound ? found : notInstalled,
            suite.IdeExeFound ? found : notInstalled,
            suite.IdeStateDbFound ? found : notInstalled);
    }

    [RelayCommand]
    public void EnableBackgroundService()
    {
        StartMinimizedToTray = true;
        StartWithWindows = true;
    }

    [RelayCommand]
    private async Task SyncCloudNowAsync()
    {
        if (IsCloudBusy) return;
        IsCloudBusy = true;
        CloudStatusMessage = string.Empty;

        try
        {
            var res = await _cloudSync.SyncNowAsync(ToSettings());
            CloudStatusIsError = !res.Success;
            CloudStatusMessage = res.Message;
            RefreshCloudStateFromSession();
        }
        finally
        {
            IsCloudBusy = false;
        }
    }

    [RelayCommand]
    public async Task RefreshDevicesAsync()
    {
        if (IsCloudBusy || !IsCloudSignedIn) return;
        IsCloudBusy = true;
        CloudStatusMessage = string.Empty;

        try
        {
            await RefreshDevicesCoreAsync();
        }
        catch (Exception ex)
        {
            CloudStatusIsError = true;
            CloudStatusMessage = ex.Message;
        }
        finally
        {
            IsCloudBusy = false;
        }
    }

    [RelayCommand]
    private async Task RevokeDeviceAsync(string? deviceId)
    {
        if (IsCloudBusy || string.IsNullOrWhiteSpace(deviceId))
            return;

        IsCloudBusy = true;
        CloudStatusMessage = string.Empty;
        try
        {
            await _cloudAuth.RevokeDeviceAsync(deviceId, remoteWipe: false);
            await RefreshDevicesCoreAsync();
        }
        catch (Exception ex)
        {
            CloudStatusIsError = true;
            CloudStatusMessage = ex.Message;
        }
        finally
        {
            IsCloudBusy = false;
        }
    }

    [RelayCommand]
    private void OpenWebPortal()
    {
        try
        {
            var url = (_cloudAuth.CurrentSession?.ServerBaseUrl ?? CloudBaseUrl).TrimEnd('/') + "/app";
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            CloudStatusIsError = true;
            CloudStatusMessage = ex.Message;
        }
    }

    public async Task SignOutCloudAsync(bool clearLocalVault)
    {
        if (IsCloudBusy) return;
        IsCloudBusy = true;
        CloudStatusMessage = string.Empty;

        try
        {
            await _cloudAuth.LogoutAsync(clearLocalVault, _vaultService);
            SyncMode = CloudSyncMode.LocalOnly;
            CloudDeviceId = string.Empty;
            CloudDevices.Clear();
            HasNoDevices = true;
            RefreshCloudStateFromSession();
        }
        finally
        {
            IsCloudBusy = false;
        }
    }

    private async Task RefreshDevicesCoreAsync()
    {
        var devices = await _cloudAuth.GetDevicesAsync();
        CloudDevices.Clear();
        foreach (var d in devices)
        {
            if (d.RevokedAtUtc.HasValue)
                continue;

            var statusParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(d.OsVersion))
                statusParts.Add(d.OsVersion);
            if (!string.IsNullOrWhiteSpace(d.CpuSummary))
                statusParts.Add(d.CpuSummary);
            if (d.RamGb > 0)
                statusParts.Add($"{d.RamGb} GB RAM");

            var lastSeen = d.LastSeenAtUtc.HasValue
                ? d.LastSeenAtUtc.Value.ToLocalTime().ToString("g")
                : "—";

            var agyInfo = d.AntigravityRunning
                ? $"Antigravity: {d.AntigravityActiveEmail ?? "Running"}"
                : "Antigravity: Idle";

            CloudDevices.Add(new CloudDeviceDisplayItem
            {
                Id = d.Id,
                DeviceName = d.DeviceName,
                IsCurrent = d.IsCurrent,
                IsRevoked = d.RevokedAtUtc.HasValue,
                HardwareLine = string.Join(" • ", statusParts),
                LastSeenLine = $"{lastSeen} ({d.CountryCode ?? d.LastIp ?? "—"})",
                AntigravityStatusText = agyInfo
            });
        }
        HasNoDevices = CloudDevices.Count == 0;
    }

    partial void OnIsDarkThemeChanged(bool value) => PersistIfActive();
    partial void OnSelectedLanguageIndexChanged(int value) => PersistIfActive();
    partial void OnIsDryRunModeChanged(bool value) => PersistIfActive();
    partial void OnConfirmBeforeLiveSwitchChanged(bool value) => PersistIfActive();
    partial void OnAutoRelaunchAntigravityChanged(bool value) => PersistIfActive();
    partial void OnMinimizeToTrayOnCloseChanged(bool value) => PersistIfActive();
    partial void OnStartWithWindowsChanged(bool value)
    {
        if (!_suppressSave)
            _startupService.ApplyStartupPreference(value, StartMinimizedToTray);
        PersistIfActive();
    }
    partial void OnStartMinimizedToTrayChanged(bool value)
    {
        if (!_suppressSave && StartWithWindows)
            _startupService.ApplyStartupPreference(StartWithWindows, value);
        PersistIfActive();
    }
    partial void OnAutoRefreshEnabledChanged(bool value) => PersistIfActive();
    partial void OnAutoRefreshIntervalMinutesChanged(int value) => PersistIfActive();
    partial void OnAutoCheckUpdatesChanged(bool value) => PersistIfActive();
    partial void OnTargetModeChanged(SwitchTargetMode value) => PersistIfActive();
    partial void OnAntigravityExecutablePathChanged(string value) => PersistIfActive();
    partial void OnAntigravityAppDataPathChanged(string value) => PersistIfActive();
    partial void OnAntigravityIdeExecutablePathChanged(string value) => PersistIfActive();
    partial void OnAntigravityIdeStateDbPathChanged(string value) => PersistIfActive();
    partial void OnSyncModeChanged(CloudSyncMode value) => PersistIfActive();
    partial void OnCloudBaseUrlChanged(string value) => PersistIfActive();
    partial void OnSyncAppearancePreferencesChanged(bool value) => PersistIfActive();
    partial void OnCloudDeviceIdChanged(string value) => PersistIfActive();
    partial void OnCloudCustomDeviceNameChanged(string value) => PersistIfActive();
    partial void OnQuotaFailoverModeChanged(QuotaFailoverMode value) => PersistIfActive();
    partial void OnFailoverPlanScopeChanged(FailoverPlanScope value) => PersistIfActive();
    partial void OnFailoverStrategyChanged(FailoverStrategy value) => PersistIfActive();
    partial void OnFailoverCooldownSecondsChanged(int value) => PersistIfActive();

    private void PersistIfActive()
    {
        if (_suppressSave)
            return;

        var updated = ToSettings();
        _cloudSync.UpdateSettingsSnapshot(updated);
        _ = _vaultService.SaveSettingsAsync(updated);
        SettingsChanged?.Invoke(updated);
    }
}
