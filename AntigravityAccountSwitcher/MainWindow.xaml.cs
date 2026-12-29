using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.Services.Interfaces;
using AntigravityAccountSwitcher.ViewModels;
using AntigravityAccountSwitcher.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace AntigravityAccountSwitcher;

public sealed partial class MainWindow : Window
{
    private readonly ITrayIconService _trayService;
    private readonly IUriProtocolRegistrar _protocolRegistrar;
    private readonly IAppUpdateService _updateService;
    private readonly IQuotaExhaustionWatcherService _quotaWatcher;
    private readonly ICustomGatewayService _gatewayService;
    private readonly DispatcherQueueTimer _autoRefreshTimer;
    private readonly DispatcherQueueTimer _cloudPollTimer;
    private readonly bool _startMinimized;
    private bool _initialized;
    private bool _allowExit;
    private bool _updateCheckInFlight;
    private bool _failoverPromptOpen;
    private DateTimeOffset _lastPowerResumeHandledUtc = DateTimeOffset.MinValue;

    public MainViewModel ViewModel { get; }

    public MainWindow(
        MainViewModel viewModel,
        ITrayIconService trayService,
        IUriProtocolRegistrar protocolRegistrar,
        IAppUpdateService updateService,
        IQuotaExhaustionWatcherService quotaWatcher,
        ICustomGatewayService gatewayService,
        bool startMinimized = false)
    {
        ViewModel = viewModel;
        _trayService = trayService;
        _protocolRegistrar = protocolRegistrar;
        _updateService = updateService;
        _quotaWatcher = quotaWatcher;
        _gatewayService = gatewayService;
        _startMinimized = startMinimized;

        InitializeComponent();

        ConfigureWindowChrome();
        ConfigureTrayIntegration();

        DashboardPageView.AddAccountRequested += OnAddAccountRequested;
        DashboardPageView.ReauthAccountRequested += OnReauthAccountRequested;
        DashboardPageView.LiveSwitchConfirmationRequested += ConfirmLiveSwitchAsync;
        OverviewPageView.AddAccountRequested += OnAddAccountRequested;
        OverviewPageView.ReauthAccountRequested += OnReauthAccountRequested;
        OverviewPageView.LiveSwitchConfirmationRequested += ConfirmLiveSwitchAsync;
        ViewModel.SettingsUpdated += OnSettingsUpdated;
        ViewModel.CloudAuthRequested += () => OpenCloudAuthDialog();
        ViewModel.CloudSignOutRequested += OnCloudSignOutRequested;
        ViewModel.CloudAlertRaised += msg => _trayService.ShowBalloon("GravityShift Cloud", msg);
        _quotaWatcher.QuotaExhaustedDetected += OnQuotaExhaustedDetected;

        _autoRefreshTimer = DispatcherQueue.CreateTimer();
        _autoRefreshTimer.Tick += async (_, _) =>
        {
            if (ViewModel.Settings.AutoRefreshEnabled && !ViewModel.Dashboard.IsBusy)
                await ViewModel.Dashboard.RunBackgroundKeepAliveAsync();

            await ViewModel.RunCloudPeriodicSyncAsync();
        };

        // Lightweight 15s cloud heartbeat poll so web panel deletions, edits, and device revocations reflect near-instantly
        _cloudPollTimer = DispatcherQueue.CreateTimer();
        _cloudPollTimer.Interval = TimeSpan.FromSeconds(15);
        _cloudPollTimer.Tick += async (_, _) => await ViewModel.RunCloudHeartbeatPollAsync();
        _cloudPollTimer.Start();

        RootGrid.Loaded += OnRootLoaded;

        if (_startMinimized)
        {
            AppWindow.Hide();
            DispatcherQueue.TryEnqueue(async () => await EnsureInitializedAsync());
        }
    }

    public void RequestRestoreFromExternalInstance() =>
        DispatcherQueue.TryEnqueue(() =>
        {
            RestoreWindow();
            ProcessPendingProtocolUri();
        });

    private async void OnRootLoaded(object sender, RoutedEventArgs e) =>
        await EnsureInitializedAsync();

    private async Task EnsureInitializedAsync()
    {
        if (_initialized)
            return;

        _initialized = true;
        await ViewModel.InitializeAsync(RootGrid);
        var initSettings = ViewModel.Settings.ToSettings();
        ConfigureAutoRefreshTimer(initSettings);
        ConfigureQuotaWatcher(initSettings);

        if (_startMinimized)
        {
            _trayService.ShowBalloon(
                "GravityShift",
                LocalizationService.Instance.Get("TrayMinimizedTip"));
        }

        ProcessPendingProtocolUri();

        // Fire-and-forget anonymous install ping (no PII; no-op in PUBLIC_OSS builds)
        _ = Task.Run(() => _updateService.SendAnonymousInstallPingAsync());

        // Non-blocking startup auto-update check
        if (ViewModel.Settings.AutoCheckUpdates)
        {
            _ = RunStartupUpdateCheckAsync();
        }
    }

    private async Task RunStartupUpdateCheckAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            await CheckAndPromptForUpdateAsync(showUpToDateDialog: false);
        }
        catch { /* ignore background startup check errors */ }
    }

    public async Task CheckAndPromptForUpdateAsync(bool showUpToDateDialog)
    {
        if (_updateCheckInFlight)
            return;

        _updateCheckInFlight = true;
        try
        {
            var result = await _updateService.CheckForUpdatesAsync();
            var loc = LocalizationService.Instance;

            if (!result.Success)
            {
                if (showUpToDateDialog && RootGrid.XamlRoot is not null)
                {
                    var errDialog = new ContentDialog
                    {
                        Title = loc.Get("SettingsUpdatesTitle"),
                        Content = loc.Format("UpdateCheckFailed", result.ErrorMessage ?? "Network error"),
                        CloseButtonText = loc.Get("BtnCancel"),
                        XamlRoot = RootGrid.XamlRoot
                    };
                    await errDialog.ShowAsync();
                }
                return;
            }

            if (!result.IsUpdateAvailable)
            {
                if (showUpToDateDialog && RootGrid.XamlRoot is not null)
                {
                    var okDialog = new ContentDialog
                    {
                        Title = loc.Get("SettingsUpdatesTitle"),
                        Content = loc.Format("UpdateUpToDate", result.CurrentVersion),
                        CloseButtonText = "OK",
                        XamlRoot = RootGrid.XamlRoot
                    };
                    await okDialog.ShowAsync();
                }
                return;
            }

            // Update is available
            if (_startMinimized && !showUpToDateDialog)
            {
                _trayService.ShowBalloon(
                    loc.Format("UpdateAvailableTitle", result.LatestVersion),
                    loc.Format("UpdateAvailableBody", result.CurrentVersion, result.LatestVersion, result.SourceName));
                return;
            }

            if (RootGrid.XamlRoot is null)
                return;

            var statusText = new TextBlock
            {
                Text = loc.Format("UpdateAvailableBody", result.CurrentVersion, result.LatestVersion, result.SourceName),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13.5
            };

            var progressBar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Visibility = Visibility.Collapsed
            };

            var progressLabel = new TextBlock
            {
                FontSize = 12,
                Visibility = Visibility.Collapsed,
                TextWrapping = TextWrapping.Wrap
            };

            var panel = new StackPanel { Spacing = 10, MinWidth = 420 };
            panel.Children.Add(statusText);

            if (!string.IsNullOrWhiteSpace(result.ReleaseNotes))
            {
                var notesBox = new TextBox
                {
                    Text = result.ReleaseNotes,
                    IsReadOnly = true,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 160
                };
                panel.Children.Add(notesBox);
            }

            if (string.IsNullOrWhiteSpace(result.DownloadUrl))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = loc.Get("UpdateNoDownloadUrl"),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12.5
                });
            }

            panel.Children.Add(progressBar);
            panel.Children.Add(progressLabel);

            var hasDownload = !string.IsNullOrWhiteSpace(result.DownloadUrl);
            var updateDialog = new ContentDialog
            {
                Title = loc.Format("UpdateAvailableTitle", result.LatestVersion),
                Content = panel,
                PrimaryButtonText = hasDownload ? loc.Get("UpdateBtnInstallNow") : string.Empty,
                CloseButtonText = loc.Get("BtnCancel"),
                DefaultButton = hasDownload ? ContentDialogButton.Primary : ContentDialogButton.Close,
                XamlRoot = RootGrid.XamlRoot
            };

            updateDialog.PrimaryButtonClick += async (senderDialog, args) =>
            {
                var deferral = args.GetDeferral();
                args.Cancel = true;
                senderDialog.IsPrimaryButtonEnabled = false;
                senderDialog.IsSecondaryButtonEnabled = false;

                progressBar.Visibility = Visibility.Visible;
                progressLabel.Visibility = Visibility.Visible;
                progressLabel.Text = loc.Format("UpdateDownloading", 0);

                try
                {
                    var progress = new Progress<double>(pct =>
                    {
                        DispatcherQueue.TryEnqueue(() =>
                        {
                            progressBar.Value = pct;
                            progressLabel.Text = pct >= 99.5
                                ? loc.Get("UpdateVerifying")
                                : loc.Format("UpdateDownloading", (int)Math.Round(pct));
                        });
                    });

                    var installerPath = await _updateService.DownloadAndVerifyInstallerAsync(result, progress);
                    _updateService.LaunchSilentInstallerAndExit(installerPath);

                    _allowExit = true;
                    _autoRefreshTimer.Stop();
                    _cloudPollTimer.Stop();
                    _quotaWatcher.Dispose();
                    _gatewayService.Dispose();
                    _trayService.Dispose();
                    deferral.Complete();
                    Close();
                }
                catch (Exception ex)
                {
                    progressLabel.Text = loc.Format("UpdateCheckFailed", ex.Message);
                    senderDialog.IsPrimaryButtonEnabled = true;
                    deferral.Complete();
                }
            };

            await updateDialog.ShowAsync();
        }
        finally
        {
            _updateCheckInFlight = false;
        }
    }

    public async void OpenCloudAuthDialog()
    {
        if (RootGrid.XamlRoot is null)
            return;

        ViewModel.CloudAuth.Reset();
        var dialog = new CloudAuthDialog(ViewModel.CloudAuth)
        {
            XamlRoot = RootGrid.XamlRoot
        };
        await dialog.ShowAsync();
    }

    private async void OnCloudSignOutRequested()
    {
        if (RootGrid.XamlRoot is null || ViewModel.Settings.IsCloudBusy)
            return;

        var loc = LocalizationService.Instance;
        var keepRadio = new RadioButton
        {
            Content = loc.Get("CloudSignOutKeepLocal"),
            IsChecked = true,
            GroupName = "SidebarSignOutVaultMode"
        };
        var clearRadio = new RadioButton
        {
            Content = loc.Get("CloudSignOutClearLocal"),
            GroupName = "SidebarSignOutVaultMode"
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(new TextBlock
        {
            Text = loc.Get("CloudSignOutConfirmMsg"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13
        });
        panel.Children.Add(keepRadio);
        panel.Children.Add(clearRadio);

        var dialog = new ContentDialog
        {
            Title = loc.Get("CloudSignOutConfirmTitle"),
            Content = panel,
            PrimaryButtonText = loc.Get("CloudSignOutBtn"),
            CloseButtonText = loc.Get("BtnCancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot
        };

        var res = await dialog.ShowAsync();
        if (res != ContentDialogResult.Primary)
            return;

        var clearLocal = clearRadio.IsChecked == true;
        await ViewModel.Settings.SignOutCloudAsync(clearLocal);
        if (clearLocal)
            await ViewModel.Dashboard.ReloadFromVaultAsync(ViewModel.Settings.ToSettings());
    }

    public async void OnProtocolUriReceived(string rawUri)
    {
        if (!_protocolRegistrar.TryParseCloudAuthUri(rawUri, out var code, out var serverUrl) ||
            string.IsNullOrWhiteSpace(code))
        {
            return;
        }

        RestoreWindow();
        if (RootGrid.XamlRoot is null)
            return;

        ViewModel.CloudAuth.PrepareFromDeepLink(code, serverUrl);
        var dialog = new CloudAuthDialog(ViewModel.CloudAuth)
        {
            XamlRoot = RootGrid.XamlRoot
        };
        await dialog.ShowAsync();
    }

    private void ProcessPendingProtocolUri()
    {
        var pending = _protocolRegistrar.ConsumePendingUri();
        if (!string.IsNullOrWhiteSpace(pending))
            OnProtocolUriReceived(pending);
    }

    private void ConfigureWindowChrome()
    {
        Title = "GravityShift — Antigravity Account Switcher";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragRegion);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "GravityShift.ico");
        if (File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);

        AppWindow.Resize(new SizeInt32(1380, 880));
        AppWindow.Closing += OnAppWindowClosing;
    }

    private void ConfigureTrayIntegration()
    {
        _trayService.Initialize(this);
        _trayService.OpenRequested += () => DispatcherQueue.TryEnqueue(RestoreWindow);
        _trayService.RefreshQuotasRequested += () => DispatcherQueue.TryEnqueue(async () =>
            await ViewModel.Dashboard.RefreshAllQuotasAsync());
        _trayService.SwitchAccountRequested += accountId => DispatcherQueue.TryEnqueue(async () =>
        {
            await ViewModel.Dashboard.ActivateAccountByIdAsync(accountId);
            if (!string.IsNullOrWhiteSpace(ViewModel.Dashboard.StatusMessage))
                _trayService.ShowBalloon("GravityShift", ViewModel.Dashboard.StatusMessage);
        });
        _trayService.ExitRequested += () => DispatcherQueue.TryEnqueue(() =>
        {
            _allowExit = true;
            _autoRefreshTimer.Stop();
            _cloudPollTimer.Stop();
            _quotaWatcher.Dispose();
            _gatewayService.Dispose();
            _trayService.Dispose();
            Close();
        });
        _trayService.PowerResumed += () => DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                if (now - _lastPowerResumeHandledUtc < TimeSpan.FromSeconds(15))
                    return;
                _lastPowerResumeHandledUtc = now;

                // Give Windows network stack 2s to reconnect after sleep/hibernate, then immediately restore sessions
                await Task.Delay(TimeSpan.FromSeconds(2));
                await ViewModel.Dashboard.EnsureActiveDesktopSessionAliveAsync("wake");
                await ViewModel.RunCloudHeartbeatPollAsync();
            }
            catch { /* non-fatal wake handler */ }
        });
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_allowExit && ViewModel.Settings.MinimizeToTrayOnClose)
        {
            args.Cancel = true;
            sender.Hide();
            _trayService.ShowBalloon(
                "GravityShift",
                LocalizationService.Instance.Get("TrayMinimizedTip"));
            return;
        }

        _autoRefreshTimer.Stop();
        _cloudPollTimer.Stop();
        _quotaWatcher.Dispose();
        _gatewayService.Dispose();
        _trayService.Dispose();
    }

    private void RestoreWindow()
    {
        AppWindow.Show();
        Activate();
    }

    private void OnSettingsUpdated(AppSettings updated)
    {
        ConfigureAutoRefreshTimer(updated);
        ConfigureQuotaWatcher(updated);
    }

    private void ConfigureQuotaWatcher(AppSettings settings)
    {
        if (settings.QuotaFailoverMode == QuotaFailoverMode.Off)
        {
            _quotaWatcher.Stop();
            return;
        }

        _quotaWatcher.Start(settings.AntigravityAppDataPath, settings.FailoverCooldownSeconds);
    }

    private void OnQuotaExhaustedDetected(object? sender, QuotaExhaustionEventArgs e)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                var settings = ViewModel.Settings.ToSettings();
                if (settings.QuotaFailoverMode == QuotaFailoverMode.Off)
                    return;

                var activeAcc = await ViewModel.Dashboard.RefreshActiveAccountAfterQuotaExhaustionAsync();
                var candidate = ViewModel.Dashboard.SelectBestFailoverCandidate(settings);

                if (candidate is null)
                {
                    _trayService.ShowBalloon(
                        "GravityShift — Kota Bitti",
                        $"Aktif hesap ({activeAcc?.Email ?? "Antigravity"}) kotası doldu ancak seçilen filtreye uygun yedek hesap bulunamadı.");
                    return;
                }

                if (settings.QuotaFailoverMode == QuotaFailoverMode.AutoSwitch)
                {
                    _trayService.ShowBalloon(
                        "GravityShift — Otomatik Hesap Geçişi",
                        $"Kota bitti ({e.MatchedSignature}). Otomatik geçiliyor → {candidate.Label} (5s: %{candidate.Quotas.OverallHealthPct:F0} | Hft: %{candidate.Quotas.EffectiveWeeklyPct:F0})");
                    await ViewModel.Dashboard.ActivateAccountByIdAsync(candidate.Id);
                    return;
                }

                // NotifyAndAsk mode
                if (_failoverPromptOpen)
                    return;

                _failoverPromptOpen = true;
                try
                {
                    if (RootGrid.XamlRoot is null)
                    {
                        _trayService.ShowBalloon(
                            "GravityShift — Kota Bitti",
                            $"Önerilen hesap: {candidate.Label} (5s: %{candidate.Quotas.OverallHealthPct:F0}, Hft: %{candidate.Quotas.EffectiveWeeklyPct:F0}). Geçmek için GravityShift'i açın.");
                        return;
                    }

                    RestoreWindow();

                    var infoText = new TextBlock
                    {
                        Text = $"Antigravity aktif hesabında kota bitişi algılandı ({activeAcc?.Email ?? "mevcut hesap"}).\n\n" +
                               $"Seçili stratejinize göre önerilen sonraki hesap:\n" +
                               $"• {candidate.Label} ({candidate.Email})\n" +
                               $"• Plan: {candidate.TierName}  |  5s Kota: %{candidate.Quotas.OverallHealthPct:F0}  |  Haftalık: %{candidate.Quotas.EffectiveWeeklyPct:F0}",
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 13.5
                    };

                    var autoSwitchBox = new CheckBox
                    {
                        Content = "Bir daha sorma — kota bitince otomatik değiştir",
                        IsChecked = false
                    };

                    var panel = new StackPanel { Spacing = 12, MinWidth = 420 };
                    panel.Children.Add(infoText);
                    panel.Children.Add(autoSwitchBox);

                    var dialog = new ContentDialog
                    {
                        Title = "Antigravity Kotası Doldu — Hesap Değiştirilsin mi?",
                        Content = panel,
                        PrimaryButtonText = $"{candidate.Label} Hesabına Geç",
                        CloseButtonText = "Şimdi Değil",
                        DefaultButton = ContentDialogButton.Primary,
                        XamlRoot = RootGrid.XamlRoot
                    };

                    var res = await dialog.ShowAsync();
                    if (autoSwitchBox.IsChecked == true)
                    {
                        ViewModel.Settings.QuotaFailoverMode = QuotaFailoverMode.AutoSwitch;
                    }

                    if (res == ContentDialogResult.Primary)
                    {
                        await ViewModel.Dashboard.ActivateAccountByIdAsync(candidate.Id);
                    }
                }
                finally
                {
                    _failoverPromptOpen = false;
                }
            }
            catch { /* non-fatal failover handler */ }
        });
    }

    private void ConfigureAutoRefreshTimer(AppSettings settings)
    {
        _autoRefreshTimer.Stop();
        if (!settings.AutoRefreshEnabled)
            return;

        var mins = Math.Clamp(settings.AutoRefreshIntervalMinutes, 1, 60);
        _autoRefreshTimer.Interval = TimeSpan.FromMinutes(mins);
        _autoRefreshTimer.Start();
    }

    private async void OnAddAccountRequested()
    {
        if (ViewModel.Dashboard.IsBusy)
            return;

        ViewModel.AddAccount.Reset();
        var dialog = new AddAccountDialog(ViewModel.AddAccount)
        {
            XamlRoot = RootGrid.XamlRoot
        };

        await dialog.ShowAsync();
    }

    private async void OnReauthAccountRequested(AccountCardViewModel card)
    {
        if (ViewModel.Dashboard.IsBusy)
            return;

        ViewModel.AddAccount.PrepareForReauth(card.Model);
        var dialog = new AddAccountDialog(ViewModel.AddAccount)
        {
            XamlRoot = RootGrid.XamlRoot
        };

        await dialog.ShowAsync();
    }

    private async Task<bool> ConfirmLiveSwitchAsync(AccountCardViewModel card)
    {
        if (!ViewModel.Settings.ConfirmBeforeLiveSwitch)
            return true;

        var loc = LocalizationService.Instance;
        var messageText = new TextBlock
        {
            Text = loc.Format("ConfirmLiveMessage", card.Email),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13.5
        };

        var dontShowBox = new CheckBox
        {
            Content = loc.Get("ConfirmLiveDontShowAgain"),
            IsChecked = false
        };

        var contentPanel = new StackPanel
        {
            Spacing = 12,
            MinWidth = 380
        };
        contentPanel.Children.Add(messageText);
        contentPanel.Children.Add(dontShowBox);

        var dialog = new ContentDialog
        {
            Title = loc.Get("ConfirmLiveTitle"),
            Content = contentPanel,
            PrimaryButtonText = loc.Get("BtnSwitchAccount"),
            CloseButtonText = loc.Get("BtnCancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot
        };

        var res = await dialog.ShowAsync();
        if (res != ContentDialogResult.Primary)
            return false;

        if (dontShowBox.IsChecked == true)
            ViewModel.Settings.ConfirmBeforeLiveSwitch = false;

        return true;
    }
}
