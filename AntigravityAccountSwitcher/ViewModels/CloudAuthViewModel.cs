using System.Text.Json;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;

namespace AntigravityAccountSwitcher.ViewModels;

public sealed partial class CloudAuthViewModel : ObservableObject
{
    public const string OfficialCloudUrl = "https://github.com/hby-software/GravityShift";

    private readonly ICloudAuthService _cloudAuth;
    private readonly ICloudSyncService _cloudSync;
    private readonly ICloudEnvelopeCryptoService _crypto;
    private readonly IVaultService _vaultService;
    private readonly SettingsViewModel _settingsVm;

    private string? _pendingDeepLinkCode;
    private CancellationTokenSource? _oauthLoopbackCts;
    private CloudOAuthSessionStart? _activeOAuthSession;

    public LocalizationService Loc => LocalizationService.Instance;

    [ObservableProperty]
    private string _oAuthAuthorizationUrl = string.Empty;

    [ObservableProperty]
    private bool _isListeningOAuthLoopback;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    private string _infoMessage = string.Empty;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AuthFormsVisibility))]
    [NotifyPropertyChangedFor(nameof(MergePanelVisibility))]
    private bool _needsMergeSelection;

    public Visibility AuthFormsVisibility => NeedsMergeSelection ? Visibility.Collapsed : Visibility.Visible;
    public Visibility MergePanelVisibility => NeedsMergeSelection ? Visibility.Visible : Visibility.Collapsed;

    [ObservableProperty]
    private string _mergeSubtitleText = string.Empty;

    [ObservableProperty]
    private bool _isMergeOptionSelected = true;

    [ObservableProperty]
    private bool _isDownloadCloudOptionSelected;

    [ObservableProperty]
    private bool _isUploadLocalOptionSelected;

    public event Action<CloudSessionState>? AuthenticationCompleted;

    public CloudAuthViewModel(
        ICloudAuthService cloudAuth,
        ICloudSyncService cloudSync,
        ICloudEnvelopeCryptoService crypto,
        IVaultService vaultService,
        SettingsViewModel settingsVm)
    {
        _cloudAuth = cloudAuth;
        _cloudSync = cloudSync;
        _crypto = crypto;
        _vaultService = vaultService;
        _settingsVm = settingsVm;
    }

    public void Reset()
    {
        CancelOAuthLoopback();
        _activeOAuthSession = null;
        OAuthAuthorizationUrl = string.Empty;
        IsListeningOAuthLoopback = false;
        _pendingDeepLinkCode = null;
        InfoMessage = string.Empty;
        ErrorMessage = string.Empty;
        NeedsMergeSelection = false;
        IsMergeOptionSelected = true;
        IsDownloadCloudOptionSelected = false;
        IsUploadLocalOptionSelected = false;
        IsBusy = false;
    }

    public void PrepareFromDeepLink(string code, string? serverUrl)
    {
        Reset();

        if (!string.IsNullOrWhiteSpace(serverUrl))
        {
            try
            {
                var normalized = _crypto.ValidateAndNormalizeBaseUrl(serverUrl);
                if (!string.Equals(normalized, OfficialCloudUrl, StringComparison.OrdinalIgnoreCase))
                {
                    ErrorMessage = "Yalnızca GravityShift Cloud bağlantıları desteklenir.";
                    return;
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = ex.Message;
                return;
            }
        }

        _pendingDeepLinkCode = code.Trim();
    }

    public async Task TryAutoExecuteDeepLinkAsync()
    {
        if (string.IsNullOrWhiteSpace(_pendingDeepLinkCode) || IsBusy)
            return;

        var code = _pendingDeepLinkCode;
        _pendingDeepLinkCode = null;

        IsBusy = true;
        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;

        try
        {
            var settings = _settingsVm.ToSettings();
            var res = await _cloudAuth.ExchangeWebCodeAsync(OfficialCloudUrl, code, settings);
            if (!res.Success || res.Session is null)
            {
                ErrorMessage = res.Message;
                return;
            }

            await FinalizeSignInAsync(res.Session, res.ApprovedDeviceName);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public string PrepareOAuthBridgeAndListen(bool silentOnPortBusy = false)
    {
        try
        {
            if (_activeOAuthSession is null || string.IsNullOrWhiteSpace(OAuthAuthorizationUrl))
            {
                var settings = _settingsVm.ToSettings();
                _activeOAuthSession = _cloudAuth.StartOAuthPkceSession(OfficialCloudUrl, settings);
                OAuthAuthorizationUrl = _activeOAuthSession.AuthorizationUrl;
            }

            if (_oauthLoopbackCts is null)
                _ = ListenForCloudOAuthCallbackAsync(_activeOAuthSession, silentOnPortBusy);

            return OAuthAuthorizationUrl;
        }
        catch (Exception ex)
        {
            if (!silentOnPortBusy)
                ErrorMessage = ex.Message;
            return string.Empty;
        }
    }

    [RelayCommand]
    private void StartBrowserOAuth()
    {
        if (IsBusy)
            return;

        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;

        var url = PrepareOAuthBridgeAndListen(silentOnPortBusy: false);
        if (string.IsNullOrWhiteSpace(url))
            return;

        try
        {
            OAuthService.LaunchBrowser(url);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void RegenerateOAuthLink()
    {
        if (IsBusy)
            return;

        CancelOAuthLoopback();
        _activeOAuthSession = null;
        OAuthAuthorizationUrl = string.Empty;
        ErrorMessage = string.Empty;

        var url = PrepareOAuthBridgeAndListen(silentOnPortBusy: false);
        if (!string.IsNullOrWhiteSpace(url))
            InfoMessage = Loc.Get("CloudOAuthLinkRefreshed");
    }

    public void CancelOAuthLoopback()
    {
        var cts = _oauthLoopbackCts;
        _oauthLoopbackCts = null;
        IsListeningOAuthLoopback = false;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* ignored */ }
        }
    }

    private async Task ListenForCloudOAuthCallbackAsync(CloudOAuthSessionStart session, bool silentOnPortBusy)
    {
        var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        _oauthLoopbackCts = cts;
        IsListeningOAuthLoopback = true;

        try
        {
            var code = await _cloudAuth.WaitForCloudLoopbackCallbackAsync(session.State, cts.Token);
            IsListeningOAuthLoopback = false;
            IsBusy = true;
            InfoMessage = string.Empty;
            ErrorMessage = string.Empty;

            var settings = _settingsVm.ToSettings();
            var res = await _cloudAuth.CompleteOAuthPkceExchangeAsync(
                OfficialCloudUrl,
                code,
                session.CodeVerifier,
                settings);

            if (!res.Success || res.Session is null)
            {
                ErrorMessage = res.Message;
                _activeOAuthSession = null;
                OAuthAuthorizationUrl = string.Empty;
                return;
            }

            await FinalizeSignInAsync(res.Session, res.ApprovedDeviceName);
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly on dialog close or link refresh
        }
        catch (Exception ex)
        {
            if (!silentOnPortBusy)
                ErrorMessage = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_oauthLoopbackCts, cts))
            {
                _oauthLoopbackCts = null;
                IsListeningOAuthLoopback = false;
            }
            cts.Dispose();
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CompleteInitialSyncAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = string.Empty;

        try
        {
            var strategy = IsDownloadCloudOptionSelected
                ? CloudMergeStrategy.DownloadCloudOnly
                : IsUploadLocalOptionSelected
                    ? CloudMergeStrategy.UploadLocalOnly
                    : CloudMergeStrategy.Merge;

            var settings = _settingsVm.ToSettings();
            var result = await _cloudSync.PerformInitialSyncAsync(settings, strategy);
            if (!result.Success)
            {
                ErrorMessage = result.Message;
                return;
            }

            if (_cloudAuth.CurrentSession is not null)
                AuthenticationCompleted?.Invoke(_cloudAuth.CurrentSession);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task FinalizeSignInAsync(CloudSessionState session, string? approvedDeviceName = null)
    {
        CancelOAuthLoopback();

        _settingsVm.CloudBaseUrl = OfficialCloudUrl;
        _settingsVm.CloudDeviceId = session.DeviceId;
        _settingsVm.SyncMode = CloudSyncMode.OfficialCloud;

        if (!string.IsNullOrWhiteSpace(approvedDeviceName))
            _settingsVm.CloudCustomDeviceName = approvedDeviceName;

        if (_settingsVm.SyncAppearancePreferences && !string.IsNullOrWhiteSpace(session.PreferredTheme))
        {
            _settingsVm.IsDarkTheme = !string.Equals(session.PreferredTheme, "light", StringComparison.OrdinalIgnoreCase);
        }

        var settings = _settingsVm.ToSettings();
        await _vaultService.SaveSettingsAsync(settings);
        _cloudSync.UpdateSettingsSnapshot(settings);

        var localAccounts = await _vaultService.LoadAccountsAsync();
        var cloudCount = 0;

        try
        {
            var res = await _cloudAuth.SendAuthenticatedRequestAsync(HttpMethod.Get, "/api/v1/vault/accounts");
            if ((int)res.StatusCode < 400)
            {
                var dto = JsonSerializer.Deserialize<CloudVaultAccountsResponse>(
                    res.JsonBody,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                cloudCount = dto?.Accounts?.Count ?? 0;
            }
        }
        catch
        {
            cloudCount = 0;
        }

        if (localAccounts.Count > 0 && cloudCount > 0)
        {
            MergeSubtitleText = Loc.Format("CloudMergeSubtitle", localAccounts.Count, cloudCount);
            NeedsMergeSelection = true;
            InfoMessage = string.Empty;
            ErrorMessage = string.Empty;
            return;
        }

        await _cloudSync.PerformInitialSyncAsync(settings, CloudMergeStrategy.Merge);
        AuthenticationCompleted?.Invoke(session);
    }
}
