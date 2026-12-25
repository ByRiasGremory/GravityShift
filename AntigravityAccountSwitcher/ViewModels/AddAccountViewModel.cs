using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AntigravityAccountSwitcher.ViewModels;

public sealed partial class AddAccountViewModel : ObservableObject
{
    private readonly IOAuthService _oauthService;
    private readonly IVaultService _vaultService;
    private readonly IActivityLogService _logger;
    private CancellationTokenSource? _loopbackCts;
    private string? _activeState;
    private OAuthSessionStart? _activeSession;
    private AccountProfile? _reauthTarget;

    public bool IsReauthMode => _reauthTarget is not null;
    public string DialogTitleText => IsReauthMode
        ? LocalizationService.Instance.Format("ReauthDialogTitle", _reauthTarget!.Email)
        : LocalizationService.Instance.Get("AddDialogTitle");
    public string DialogSubtitleText => IsReauthMode
        ? LocalizationService.Instance.Format("ReauthDialogSubtitle", _reauthTarget!.Email)
        : LocalizationService.Instance.Get("AddDialogSubtitle");

    [ObservableProperty]
    private string _label = string.Empty;

    [ObservableProperty]
    private string _authorizationUrl = string.Empty;

    [ObservableProperty]
    private string _manualCallbackInput = string.Empty;

    [ObservableProperty]
    private string _refreshTokenInput = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    private bool _isListeningLoopback;

    [ObservableProperty]
    private string _infoMessage = string.Empty;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    public event Action<AccountProfile>? AccountAuthenticated;

    public AddAccountViewModel(
        IOAuthService oauthService,
        IVaultService vaultService,
        IActivityLogService logger)
    {
        _oauthService = oauthService;
        _vaultService = vaultService;
        _logger = logger;
    }

    public void Reset()
    {
        CancelLoopback();
        _activeSession = null;
        _activeState = null;
        _reauthTarget = null;
        Label = string.Empty;
        AuthorizationUrl = string.Empty;
        ManualCallbackInput = string.Empty;
        RefreshTokenInput = string.Empty;
        InfoMessage = string.Empty;
        ErrorMessage = string.Empty;
        IsBusy = false;
        IsListeningLoopback = false;
        OnPropertyChanged(nameof(IsReauthMode));
        OnPropertyChanged(nameof(DialogTitleText));
        OnPropertyChanged(nameof(DialogSubtitleText));
    }

    public void PrepareForReauth(AccountProfile existingAccount)
    {
        Reset();
        _reauthTarget = existingAccount;
        Label = string.IsNullOrWhiteSpace(existingAccount.Label) ? existingAccount.Email : existingAccount.Label;
        OnPropertyChanged(nameof(IsReauthMode));
        OnPropertyChanged(nameof(DialogTitleText));
        OnPropertyChanged(nameof(DialogSubtitleText));
    }

    /// <summary>
    /// Prepares a PKCE authorization URL and starts listening on 127.0.0.1:51121/callback
    /// without forcing the browser open (so users can either copy the link or click Open in Browser).
    /// </summary>
    public string PrepareAuthLinkAndListen(bool silentOnPortBusy = false)
    {
        if (_activeSession is null || string.IsNullOrWhiteSpace(AuthorizationUrl))
        {
            _activeSession = _oauthService.StartPkceSession(Label);
            _activeState = _activeSession.State;
            AuthorizationUrl = _activeSession.AuthorizationUrl;
        }

        if (_loopbackCts is null)
        {
            _ = ListenForCallbackAsync(_activeSession.State, silentOnPortBusy);
        }

        return AuthorizationUrl;
    }

    [RelayCommand]
    private void RegenerateAuthLink()
    {
        CancelLoopback();
        _activeSession = null;
        _activeState = null;
        AuthorizationUrl = string.Empty;
        ErrorMessage = string.Empty;

        PrepareAuthLinkAndListen(silentOnPortBusy: false);
        InfoMessage = LocalizationService.Instance.Get("MsgAuthLinkRefreshed");
    }

    [RelayCommand]
    private void StartBrowserOAuth()
    {
        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;

        var url = PrepareAuthLinkAndListen(silentOnPortBusy: false);

        try
        {
            OAuthService.LaunchBrowser(url);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private async Task ListenForCallbackAsync(string expectedState, bool silentOnPortBusy)
    {
        var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        _loopbackCts = cts;
        IsListeningLoopback = true;

        try
        {
            var callbackUrl = await _oauthService.WaitForLoopbackCallbackAsync(expectedState, cts.Token);
            IsListeningLoopback = false;
            IsBusy = true;
            InfoMessage = string.Empty;

            var profile = await _oauthService.CompleteOAuthExchangeAsync(
                callbackUrl,
                expectedState,
                Label);

            var accepted = await TryAcceptAccountAsync(profile);
            if (!accepted)
            {
                // Prepare a fresh PKCE session so the user can retry with a different account immediately
                _activeSession = null;
                _activeState = null;
                AuthorizationUrl = string.Empty;
                PrepareAuthLinkAndListen(silentOnPortBusy: true);
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly
        }
        catch (Exception ex)
        {
            if (!silentOnPortBusy)
                ErrorMessage = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_loopbackCts, cts))
            {
                _loopbackCts = null;
                IsListeningLoopback = false;
            }
            cts.Dispose();
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CompleteManualOAuthAsync()
    {
        if (string.IsNullOrWhiteSpace(ManualCallbackInput))
        {
            ErrorMessage = "Callback URL veya yetki kodu yapıştırın.";
            return;
        }

        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;
        IsBusy = true;
        try
        {
            CancelLoopback();
            var profile = await _oauthService.CompleteOAuthExchangeAsync(
                ManualCallbackInput,
                _activeState,
                Label);

            var accepted = await TryAcceptAccountAsync(profile);
            if (!accepted)
            {
                ManualCallbackInput = string.Empty;
                _activeSession = null;
                _activeState = null;
                AuthorizationUrl = string.Empty;
                PrepareAuthLinkAndListen(silentOnPortBusy: true);
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ImportRefreshTokenAsync()
    {
        if (string.IsNullOrWhiteSpace(RefreshTokenInput))
        {
            ErrorMessage = "Refresh Token boş olamaz.";
            return;
        }

        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;
        IsBusy = true;
        try
        {
            var profile = await _oauthService.ImportWithRefreshTokenAsync(
                Label,
                RefreshTokenInput);

            await TryAcceptAccountAsync(profile);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<bool> TryAcceptAccountAsync(AccountProfile profile)
    {
        var cleanEmail = profile.Email?.Trim() ?? string.Empty;

        if (_reauthTarget is not null)
        {
            var expectedEmail = _reauthTarget.Email ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(cleanEmail) &&
                !string.Equals(cleanEmail, expectedEmail.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                InfoMessage = string.Empty;
                ErrorMessage = LocalizationService.Instance.Format("ErrReauthWrongAccount", cleanEmail, expectedEmail);
                _logger.Log("ERROR", "Yeniden girişte farklı hesap seçildi.", cleanEmail, $"Beklenen: {expectedEmail}");
                return false;
            }

            // Preserve identity, custom label, group, and any native desktop session link
            profile.Id = _reauthTarget.Id;
            profile.Label = string.IsNullOrWhiteSpace(Label)
                ? (string.IsNullOrWhiteSpace(_reauthTarget.Label) ? expectedEmail : _reauthTarget.Label)
                : Label.Trim();
            profile.GroupName = _reauthTarget.GroupName;
            profile.Status = _reauthTarget.Status == AccountStatus.Active ? AccountStatus.Active : AccountStatus.Standby;
            profile.CreatedAtUtc = _reauthTarget.CreatedAtUtc;
            profile.PriorityTier = _reauthTarget.PriorityTier;
            profile.LastInjectedAtUtc = _reauthTarget.LastInjectedAtUtc;
            profile.CredentialScopeId = _reauthTarget.CredentialScopeId;
            profile.CapturedCredentialBlobBase64 = _reauthTarget.CapturedCredentialBlobBase64;
            // Clear any stale/revoked native desktop token on explicit Re-Auth so a fresh session is cleanly established
            profile.NativeDesktopRefreshToken = null;
            profile.NativeDesktopAccessToken = null;
            profile.NativeDesktopTokenExpiresAtUtc = null;
            if (!profile.RequiresValidation)
                profile.LastError = null;

            _logger.Log("TOKEN", "Hesap yeniden doğrulandı (Re-Auth).", profile.Email);
            AccountAuthenticated?.Invoke(profile);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(cleanEmail))
        {
            var existingAccounts = await _vaultService.LoadAccountsAsync();
            var existing = existingAccounts.FirstOrDefault(a =>
                string.Equals(a.Email?.Trim(), cleanEmail, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                var existingLabel = string.IsNullOrWhiteSpace(existing.Label) ? existing.Email : existing.Label;
                InfoMessage = string.Empty;
                ErrorMessage = LocalizationService.Instance.Format("ErrAccountAlreadyExists", cleanEmail, existingLabel);
                _logger.Log("ERROR", "Mükerrer hesap ekleme engellendi.", cleanEmail, $"Mevcut etiket: {existingLabel}");
                return false;
            }
        }

        AccountAuthenticated?.Invoke(profile);
        return true;
    }

    public void CancelLoopback()
    {
        var cts = _loopbackCts;
        _loopbackCts = null;
        try
        {
            cts?.Cancel();
        }
        catch { /* ignored */ }
        finally
        {
            IsListeningLoopback = false;
        }
    }
}
