using System.Collections.ObjectModel;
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

public sealed partial class CustomModelDisplayItem : ObservableObject
{
    public CustomModelEntry Model { get; }
    public Guid Id => Model.Id;
    public string DisplayName => Model.DisplayName;
    public string AliasModelId => Model.AliasModelId;
    public string UpstreamModelId => Model.UpstreamModelId;
    public string BaseUrl => Model.BaseUrl;
    public CustomProviderKind ProviderKind => Model.ProviderKind;
    public string ProviderBadge => Model.ProviderKind switch
    {
        CustomProviderKind.OpenAI => "OpenAI",
        CustomProviderKind.Anthropic => "Anthropic",
        CustomProviderKind.DashScope => "DashScope (Qwen)",
        CustomProviderKind.OpenRouter => "OpenRouter",
        CustomProviderKind.OllamaLocal => "Ollama / Local",
        _ => "OpenAI-Compatible"
    };
    public string MaskedApiKey => string.IsNullOrWhiteSpace(Model.ApiKey)
        ? "(API Key yok / Yerel)"
        : Model.ApiKey.Length <= 8
            ? "••••••••"
            : $"{Model.ApiKey[..4]}••••{Model.ApiKey[^4..]}";

    [ObservableProperty]
    private bool _isDefault;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private string _testStatusText = string.Empty;

    [ObservableProperty]
    private SolidColorBrush _testStatusBrush = new(Color.FromArgb(255, 148, 163, 184));

    public Visibility DefaultBadgeVisibility => IsDefault ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TestStatusVisibility => string.IsNullOrWhiteSpace(TestStatusText) ? Visibility.Collapsed : Visibility.Visible;

    partial void OnIsDefaultChanged(bool value) => OnPropertyChanged(nameof(DefaultBadgeVisibility));
    partial void OnTestStatusTextChanged(string value) => OnPropertyChanged(nameof(TestStatusVisibility));

    public CustomModelDisplayItem(CustomModelEntry model, bool isDefault)
    {
        Model = model;
        _isDefault = isDefault;
        _isEnabled = model.IsEnabled;
    }
}

public sealed partial class GatewayViewModel : ObservableObject
{
    private readonly ICustomGatewayService _gatewayService;
    private readonly IInjectionService _injectionService;
    private readonly IVaultService _vaultService;
    private readonly IActivityLogService _logger;
    private readonly DispatcherQueue _dispatcherQueue;
    private bool _suppressProviderUrlAutoFill;

    public LocalizationService Loc => LocalizationService.Instance;

    public ObservableCollection<CustomModelDisplayItem> Models { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModels))]
    private bool _hasNoModels = true;

    public bool HasModels => !HasNoModels;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProxyStatusText))]
    [NotifyPropertyChangedFor(nameof(ProxyStatusBrush))]
    private bool _isProxyRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AntigravityModeText))]
    private bool _isAntigravityGatewayActive;

    [ObservableProperty]
    private bool _autoRestartAntigravityOnToggle = true;

    [ObservableProperty]
    private string _localEndpointDisplay = "http://127.0.0.1:24180/v1";

    [ObservableProperty]
    private int _listenPort = 24180;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusBanner))]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _statusIsError;

    public bool HasStatusBanner => !string.IsNullOrWhiteSpace(StatusMessage);

    public string ProxyStatusText => IsProxyRunning
        ? $"Aktif ({LocalEndpointDisplay})"
        : "Durduruldu";

    public SolidColorBrush ProxyStatusBrush => IsProxyRunning
        ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
        : new SolidColorBrush(Color.FromArgb(255, 100, 116, 139));

    public string AntigravityModeText => IsAntigravityGatewayActive
        ? "3. Parti OpenAI / Anthropic / DashScope Modu AKTİF"
        : "Varsayılan Google Antigravity Modu";

    // Add / Edit Form Properties
    [ObservableProperty]
    private Guid? _editingModelId;

    [ObservableProperty]
    private string _formHeaderText = "Yeni 3. Parti Model Ekle";

    [ObservableProperty]
    private int _selectedProviderIndex;

    [ObservableProperty]
    private string _inputDisplayName = string.Empty;

    [ObservableProperty]
    private string _inputUpstreamModelId = "gpt-4.1";

    [ObservableProperty]
    private string _inputAliasModelId = string.Empty;

    [ObservableProperty]
    private string _inputBaseUrl = "https://api.openai.com/v1";

    [ObservableProperty]
    private string _inputApiKey = string.Empty;

    public Visibility CancelEditVisibility => EditingModelId.HasValue ? Visibility.Visible : Visibility.Collapsed;

    partial void OnEditingModelIdChanged(Guid? value)
    {
        OnPropertyChanged(nameof(CancelEditVisibility));
        FormHeaderText = value.HasValue ? "3. Parti Modeli Düzenle" : "Yeni 3. Parti Model Ekle";
    }

    partial void OnSelectedProviderIndexChanged(int value)
    {
        if (_suppressProviderUrlAutoFill)
            return;

        var kind = (CustomProviderKind)Math.Clamp(value, 0, 5);
        InputBaseUrl = CustomModelEntry.GetDefaultBaseUrl(kind);
        InputUpstreamModelId = CustomModelEntry.GetExampleModelId(kind);
    }

    public GatewayViewModel(
        ICustomGatewayService gatewayService,
        IInjectionService injectionService,
        IVaultService vaultService,
        IActivityLogService logger)
    {
        _gatewayService = gatewayService;
        _injectionService = injectionService;
        _vaultService = vaultService;
        _logger = logger;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _gatewayService.StatusChanged += () => _dispatcherQueue.TryEnqueue(RefreshRuntimeState);
    }

    public async Task InitializeAsync()
    {
        var cfg = await _gatewayService.LoadConfigAsync();
        ListenPort = cfg.ListenPort;
        IsAntigravityGatewayActive = cfg.IsGatewayEnabled;
        RebuildList(cfg);

        if (cfg.IsGatewayEnabled && cfg.Models.Any(m => m.IsEnabled))
            await _gatewayService.StartProxyAsync();

        RefreshRuntimeState();
    }

    private void RefreshRuntimeState()
    {
        IsProxyRunning = _gatewayService.IsProxyRunning;
        LocalEndpointDisplay = _gatewayService.LocalEndpointUrl;
        IsAntigravityGatewayActive = _gatewayService.CurrentConfig.IsGatewayEnabled;
    }

    private void RebuildList(CustomGatewayConfig cfg)
    {
        Models.Clear();
        foreach (var m in cfg.Models)
        {
            var isDef = string.Equals(m.AliasModelId, cfg.DefaultModelAlias, StringComparison.OrdinalIgnoreCase);
            Models.Add(new CustomModelDisplayItem(m, isDef));
        }
        HasNoModels = Models.Count == 0;
    }

    [RelayCommand]
    private async Task SaveModelAsync()
    {
        if (IsBusy) return;

        var display = InputDisplayName.Trim();
        var upstream = InputUpstreamModelId.Trim();
        var baseUrl = InputBaseUrl.Trim();
        var apiKey = InputApiKey.Trim();
        var kind = (CustomProviderKind)Math.Clamp(SelectedProviderIndex, 0, 5);

        if (string.IsNullOrWhiteSpace(display))
        {
            SetStatus("Lütfen model için kendinize özel bir görünen ad (Display Name) girin.", isError: true);
            return;
        }
        if (string.IsNullOrWhiteSpace(upstream) || string.IsNullOrWhiteSpace(baseUrl))
        {
            SetStatus("Upstream Model ID ve Base URL alanları zorunludur.", isError: true);
            return;
        }

        var alias = string.IsNullOrWhiteSpace(InputAliasModelId)
            ? CustomModelEntry.BuildSlug(display, upstream)
            : CustomModelEntry.BuildSlug(InputAliasModelId, upstream);

        IsBusy = true;
        try
        {
            var cfg = _gatewayService.CurrentConfig;
            if (EditingModelId.HasValue)
            {
                var existing = cfg.Models.FirstOrDefault(m => m.Id == EditingModelId.Value);
                if (existing is not null)
                {
                    existing.DisplayName = display;
                    existing.AliasModelId = alias;
                    existing.ProviderKind = kind;
                    existing.BaseUrl = baseUrl;
                    existing.UpstreamModelId = upstream;
                    if (!string.IsNullOrWhiteSpace(apiKey))
                        existing.ApiKey = apiKey;
                }
                EditingModelId = null;
            }
            else
            {
                // Ensure unique alias
                var uniqueAlias = alias;
                var n = 2;
                while (cfg.Models.Any(m => string.Equals(m.AliasModelId, uniqueAlias, StringComparison.OrdinalIgnoreCase)))
                    uniqueAlias = $"{alias}-{n++}";

                var entry = new CustomModelEntry
                {
                    DisplayName = display,
                    AliasModelId = uniqueAlias,
                    ProviderKind = kind,
                    BaseUrl = baseUrl,
                    ApiKey = apiKey,
                    UpstreamModelId = upstream,
                    IsEnabled = true
                };
                cfg.Models.Add(entry);
                if (string.IsNullOrWhiteSpace(cfg.DefaultModelAlias))
                    cfg.DefaultModelAlias = entry.AliasModelId;
            }

            cfg.ListenPort = Math.Clamp(ListenPort, 1024, 65535);
            await _gatewayService.SaveConfigAsync(cfg);

            if (cfg.IsGatewayEnabled)
                await _gatewayService.ApplyToAntigravityConfigAsync(enableGateway: true);

            RebuildList(cfg);
            ClearForm();
            SetStatus($"'{display}' kaydedildi (DPAPI şifreli).", isError: false);
            _logger.Log("GATEWAY", $"3. parti model kaydedildi: {display} ({kind})");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void BeginEditModel(CustomModelDisplayItem? item)
    {
        if (item is null) return;
        _suppressProviderUrlAutoFill = true;
        try
        {
            EditingModelId = item.Id;
            SelectedProviderIndex = (int)item.ProviderKind;
            InputDisplayName = item.DisplayName;
            InputAliasModelId = item.AliasModelId;
            InputUpstreamModelId = item.UpstreamModelId;
            InputBaseUrl = item.BaseUrl;
            InputApiKey = string.Empty; // Keep existing key unless user enters a new one
        }
        finally
        {
            _suppressProviderUrlAutoFill = false;
        }
    }

    [RelayCommand]
    private void CancelEdit() => ClearForm();

    private void ClearForm()
    {
        EditingModelId = null;
        InputDisplayName = string.Empty;
        InputAliasModelId = string.Empty;
        InputApiKey = string.Empty;
        var kind = (CustomProviderKind)Math.Clamp(SelectedProviderIndex, 0, 5);
        InputBaseUrl = CustomModelEntry.GetDefaultBaseUrl(kind);
        InputUpstreamModelId = CustomModelEntry.GetExampleModelId(kind);
    }

    [RelayCommand]
    private async Task DeleteModelAsync(CustomModelDisplayItem? item)
    {
        if (item is null || IsBusy) return;
        IsBusy = true;
        try
        {
            var cfg = _gatewayService.CurrentConfig;
            cfg.Models.RemoveAll(m => m.Id == item.Id);
            if (string.Equals(cfg.DefaultModelAlias, item.AliasModelId, StringComparison.OrdinalIgnoreCase))
                cfg.DefaultModelAlias = cfg.Models.FirstOrDefault(m => m.IsEnabled)?.AliasModelId;

            await _gatewayService.SaveConfigAsync(cfg);
            if (cfg.IsGatewayEnabled)
                await _gatewayService.ApplyToAntigravityConfigAsync(enableGateway: cfg.Models.Any(m => m.IsEnabled));

            RebuildList(cfg);
            SetStatus($"'{item.DisplayName}' silindi.", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SetDefaultModelAsync(CustomModelDisplayItem? item)
    {
        if (item is null || IsBusy) return;
        IsBusy = true;
        try
        {
            var cfg = _gatewayService.CurrentConfig;
            cfg.DefaultModelAlias = item.AliasModelId;
            await _gatewayService.SaveConfigAsync(cfg);
            if (cfg.IsGatewayEnabled)
                await _gatewayService.ApplyToAntigravityConfigAsync(enableGateway: true);
            RebuildList(cfg);
            SetStatus($"Varsayılan 3. parti model: {item.DisplayName}", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task TestModelAsync(CustomModelDisplayItem? item)
    {
        if (item is null || IsBusy) return;
        IsBusy = true;
        item.TestStatusText = "Test ediliyor…";
        item.TestStatusBrush = new SolidColorBrush(Color.FromArgb(255, 56, 189, 248));
        try
        {
            var res = await _gatewayService.TestModelConnectionAsync(item.Model);
            item.TestStatusText = res.Message;
            item.TestStatusBrush = res.Success
                ? new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
                : new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
            SetStatus($"{item.DisplayName}: {res.Message}", isError: !res.Success);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleAntigravityGatewayAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var targetEnable = !_gatewayService.CurrentConfig.IsGatewayEnabled;
            await _gatewayService.ApplyToAntigravityConfigAsync(targetEnable);
            RefreshRuntimeState();

            var restartNote = string.Empty;
            if (AutoRestartAntigravityOnToggle)
            {
                var settings = await _vaultService.LoadSettingsAsync();
                restartNote = " " + await _injectionService.RestartAntigravityForGatewayAsync(settings);
            }
            else
            {
                restartNote = " Değişikliğin geçerli olması için Antigravity'yi yeniden başlatın.";
            }

            SetStatus(
                (targetEnable
                    ? $"Antigravity 3. Parti Gateway Modu açıldı ({LocalEndpointDisplay})."
                    : "Antigravity Gateway Modu kapatıldı — varsayılan Google moduna dönüldü.") + restartNote,
                isError: false);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestartAntigravityNowAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var settings = await _vaultService.LoadSettingsAsync();
            var msg = await _injectionService.RestartAntigravityForGatewayAsync(settings);
            SetStatus(msg, isError: false);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleProxyServerAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (_gatewayService.IsProxyRunning)
            {
                _gatewayService.StopProxy();
                SetStatus("Yerel Gateway proxy durduruldu.", isError: false);
            }
            else
            {
                var cfg = _gatewayService.CurrentConfig;
                cfg.ListenPort = Math.Clamp(ListenPort, 1024, 65535);
                await _gatewayService.SaveConfigAsync(cfg);
                var ok = await _gatewayService.StartProxyAsync();
                SetStatus(ok ? $"Yerel Gateway başlatıldı: {LocalEndpointDisplay}" : "Gateway portu başlatılamadı.", isError: !ok);
            }
            RefreshRuntimeState();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void SetStatus(string msg, bool isError)
    {
        StatusIsError = isError;
        StatusMessage = msg;
    }
}
