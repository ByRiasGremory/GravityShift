using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.Services.Interfaces;
using AntigravityAccountSwitcher.ViewModels;
using Microsoft.UI.Xaml;

namespace AntigravityAccountSwitcher;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\HBY.GravityShift.SingleInstance";
    private const string RestoreEventName = @"Local\HBY.GravityShift.RestoreEvent";

    private MainWindow? _window;
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _restoreEvent;
    private readonly bool _isBackgroundLaunch;

    public ILocalizationService Localization { get; }
    public IVaultService VaultService { get; }
    public IActivityLogService ActivityLogService { get; }
    public IUsageAnalyticsService UsageAnalyticsService { get; }
    public IStartupService StartupService { get; }
    public IQuotaService QuotaService { get; }
    public IOAuthService OAuthService { get; }
    public IInjectionService InjectionService { get; }
    public IThemeService ThemeService { get; }
    public ITrayIconService TrayIconService { get; }
    public IEncryptedBackupService EncryptedBackupService { get; }
    public ICloudEnvelopeCryptoService CloudEnvelopeCryptoService { get; }
    public IDeviceTelemetryService DeviceTelemetryService { get; }
    public IUriProtocolRegistrar UriProtocolRegistrar { get; }
    public ICloudAuthService CloudAuthService { get; }
    public ICloudSyncService CloudSyncService { get; }
    public IAppUpdateService AppUpdateService { get; }
    public IQuotaExhaustionWatcherService QuotaWatcherService { get; }
    public ICustomGatewayService CustomGatewayService { get; }

    public MainWindow? CurrentWindow => _window;
    public MainViewModel MainViewModel { get; }

    public App()
    {
        var args = Environment.GetCommandLineArgs();
        _isBackgroundLaunch = args.Any(a =>
            string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        var incomingProtocolUri = args.FirstOrDefault(a =>
            a.Trim().Trim('"').StartsWith("gravityshift://", StringComparison.OrdinalIgnoreCase));

        UriProtocolRegistrar = new UriProtocolRegistrar();

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            if (!string.IsNullOrWhiteSpace(incomingProtocolUri))
                UriProtocolRegistrar.WritePendingUri(incomingProtocolUri);

            if (!_isBackgroundLaunch || !string.IsNullOrWhiteSpace(incomingProtocolUri))
            {
                try
                {
                    using var evt = EventWaitHandle.OpenExisting(RestoreEventName);
                    evt.Set();
                }
                catch { /* primary instance may still be initializing */ }
            }

            Environment.Exit(0);
            throw new InvalidOperationException("Duplicate instance exiting.");
        }

        UriProtocolRegistrar.EnsureRegistered();
        if (!string.IsNullOrWhiteSpace(incomingProtocolUri))
            UriProtocolRegistrar.WritePendingUri(incomingProtocolUri);

        _restoreEvent = new EventWaitHandle(false, EventResetMode.AutoReset, RestoreEventName);
        StartRestoreSignalListener();

        InitializeComponent();

        this.UnhandledException += (_, e) =>
        {
            try
            {
                var logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "GravityShift", "logs");
                Directory.CreateDirectory(logDir);
                var msg = $"[{DateTimeOffset.Now:O}] XAML UnhandledException: {e.Message}\r\n{e.Exception}\r\n\r\n";
                File.AppendAllText(Path.Combine(logDir, "crash.log"), msg);
            }
            catch { /* ignore */ }
        };

        Localization = LocalizationService.Instance;
        VaultService = new VaultService();
        ActivityLogService = new ActivityLogService();
        UsageAnalyticsService = new UsageAnalyticsService();
        StartupService = new WindowsStartupService(ActivityLogService);

        var quotaService = new QuotaService(ActivityLogService);
        var oauthService = new OAuthService(quotaService, ActivityLogService);
        quotaService.AttachTokenResolver(oauthService.EnsureValidAccessTokenAsync);

        QuotaService = quotaService;
        OAuthService = oauthService;
        InjectionService = new AntigravityInjectionService(ActivityLogService);
        ThemeService = new ThemeService();
        TrayIconService = new TrayIconService(Localization);
        EncryptedBackupService = new EncryptedBackupService(ActivityLogService);

        CloudEnvelopeCryptoService = new CloudEnvelopeCryptoService();
        DeviceTelemetryService = new DeviceTelemetryService(InjectionService);
        CloudAuthService = new CloudAuthService(CloudEnvelopeCryptoService, DeviceTelemetryService, ActivityLogService);
        CloudSyncService = new CloudSyncService(VaultService, CloudAuthService, ActivityLogService, Localization);
        AppUpdateService = new AppUpdateService(ActivityLogService);
        QuotaWatcherService = new QuotaExhaustionWatcherService(ActivityLogService);
        CustomGatewayService = new CustomGatewayService(ActivityLogService);

        var dashboardVm = new DashboardViewModel(
            VaultService,
            OAuthService,
            QuotaService,
            InjectionService,
            TrayIconService,
            ActivityLogService,
            UsageAnalyticsService,
            Localization,
            CloudSyncService);

        var analyticsVm = new AnalyticsViewModel(
            UsageAnalyticsService,
            VaultService,
            Localization);

        var gatewayVm = new GatewayViewModel(CustomGatewayService, InjectionService, VaultService, ActivityLogService);

        var addAccountVm = new AddAccountViewModel(OAuthService, VaultService, ActivityLogService);
        var settingsVm = new SettingsViewModel(VaultService, StartupService, CloudAuthService, CloudSyncService);
        var cloudAuthVm = new CloudAuthViewModel(
            CloudAuthService,
            CloudSyncService,
            CloudEnvelopeCryptoService,
            VaultService,
            settingsVm);

        MainViewModel = new MainViewModel(
            VaultService,
            ThemeService,
            InjectionService,
            ActivityLogService,
            CloudAuthService,
            CloudSyncService,
            dashboardVm,
            analyticsVm,
            gatewayVm,
            addAccountVm,
            settingsVm,
            cloudAuthVm);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow(
            MainViewModel,
            TrayIconService,
            UriProtocolRegistrar,
            AppUpdateService,
            QuotaWatcherService,
            CustomGatewayService,
            _isBackgroundLaunch);
        if (!_isBackgroundLaunch)
            _window.Activate();
    }

    private void StartRestoreSignalListener()
    {
        var evt = _restoreEvent;
        if (evt is null)
            return;

        var listener = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    evt.WaitOne();
                    _window?.RequestRestoreFromExternalInstance();
                }
                catch
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "GravityShift.RestoreSignalListener"
        };
        listener.Start();
    }
}
