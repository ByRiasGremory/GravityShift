using System.Diagnostics;
using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.Services.Interfaces;
using AntigravityAccountSwitcher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace AntigravityAccountSwitcher.Views;

public sealed partial class DashboardView : UserControl
{
    private readonly IInjectionService _injectionService;
    private bool _dialogOpen;

    public MainViewModel MainVm { get; }
    public DashboardViewModel ViewModel => MainVm.Dashboard;
    public LocalizationService Loc => LocalizationService.Instance;

    public event Action? AddAccountRequested;
    public event Action<AccountCardViewModel>? ReauthAccountRequested;
    public event Func<AccountCardViewModel, Task<bool>>? LiveSwitchConfirmationRequested;

    public DashboardView()
    {
        var app = (App)Application.Current;
        MainVm = app.MainViewModel;
        _injectionService = app.InjectionService;
        InitializeComponent();
    }

    private void OnAddAccountClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || _dialogOpen)
            return;

        AddAccountRequested?.Invoke();
    }

    private void OnDismissStatusClick(object sender, RoutedEventArgs e) =>
        ViewModel.StatusMessage = string.Empty;

    private void OnOpenLogsClick(object sender, RoutedEventArgs e) =>
        MainVm.NavigateToCommand.Execute("Logs");

    private void OnSelectAccountClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && (fe.Tag ?? fe.DataContext) is AccountCardViewModel card)
            ViewModel.SelectAccount(card);
    }

    private void OnOpenBackupsFolderClick(object sender, RoutedEventArgs e)
    {
        var path = _injectionService.GetBackupsRootPath();
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }

    private async void OnActivateSelectedClick(object sender, RoutedEventArgs e)
    {
        var card = ViewModel.SelectedAccount;
        if (card is null || ViewModel.IsBusy || _dialogOpen || card.IsActive)
            return;

        if (!ViewModel.IsDryRunMode && LiveSwitchConfirmationRequested is not null)
        {
            _dialogOpen = true;
            try
            {
                var confirmed = await LiveSwitchConfirmationRequested.Invoke(card);
                if (!confirmed)
                    return;
            }
            finally
            {
                _dialogOpen = false;
            }
        }

        await ViewModel.ActivateAccountCommand.ExecuteAsync(card);
        if (ViewModel.StatusMessage.Contains("(aicode)", StringComparison.OrdinalIgnoreCase))
            ReauthAccountRequested?.Invoke(card);
    }

    private async void OnSyncSelectedClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedAccount is not null && !ViewModel.IsBusy && !_dialogOpen)
            await ViewModel.SyncSingleAccountCommand.ExecuteAsync(ViewModel.SelectedAccount);
    }

    private void OnReauthSelectedClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedAccount is not null && !ViewModel.IsBusy && !_dialogOpen)
            ReauthAccountRequested?.Invoke(ViewModel.SelectedAccount);
    }

    private async void OnDeleteSelectedClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedAccount is not null && !ViewModel.IsBusy && !_dialogOpen)
            await ConfirmAndDeleteAccountAsync(ViewModel.SelectedAccount);
    }

    private async void OnVerifyAccountInBrowserClick(object sender, RoutedEventArgs e)
    {
        var card = ViewModel.SelectedAccount;
        if (card is null || ViewModel.IsBusy || _dialogOpen)
            return;

        var url = await ViewModel.EnsureFreshValidationUrlAsync(card);
        if (!string.IsNullOrWhiteSpace(url))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
            ViewModel.StatusMessage = Loc.Format("MsgVerifyBrowserOpened", card.Email);
        }
        else if (!card.Model.RequiresValidation)
        {
            ViewModel.StatusMessage = Loc.Format("MsgVerifyCleared", card.Email);
        }
    }

    private async void OnCopyVerificationLinkClick(object sender, RoutedEventArgs e)
    {
        var card = ViewModel.SelectedAccount;
        if (card is null || ViewModel.IsBusy || _dialogOpen)
            return;

        var url = await ViewModel.EnsureFreshValidationUrlAsync(card);
        if (!string.IsNullOrWhiteSpace(url))
        {
            var dp = new DataPackage();
            dp.SetText(url);
            Clipboard.SetContent(dp);
            ViewModel.StatusMessage = Loc.Format("MsgVerifyLinkCopied", card.Email);
        }
        else if (!card.Model.RequiresValidation)
        {
            ViewModel.StatusMessage = Loc.Format("MsgVerifyCleared", card.Email);
        }
    }

    private async void OnEnableLiveModeClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || _dialogOpen)
            return;

        _dialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = Loc.Get("ConfirmDisableDryRunTitle"),
                Content = Loc.Get("ConfirmDisableDryRunMsg"),
                PrimaryButtonText = Loc.Get("BtnSave"),
                CloseButtonText = Loc.Get("BtnCancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.Primary)
            {
                MainVm.Settings.AutoRelaunchAntigravity = true;
                MainVm.Settings.IsDryRunMode = false;
            }
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async void OnRecheckValidationClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedAccount is not null && !ViewModel.IsBusy && !_dialogOpen)
            await ViewModel.RecheckValidationAsync(ViewModel.SelectedAccount);
    }

    private async void OnRenameSelectedClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedAccount is not null && !ViewModel.IsBusy && !_dialogOpen)
            await ShowEditAccountDialogAsync(ViewModel.SelectedAccount);
    }

    private async void OnRenameAccountContextClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsBusy && !_dialogOpen && TryGetCardFromSender(sender) is { } card)
            await ShowEditAccountDialogAsync(card);
    }

    private void OnReauthAccountContextClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsBusy && !_dialogOpen && TryGetCardFromSender(sender) is { } card)
            ReauthAccountRequested?.Invoke(card);
    }

    private async void OnActivateAccountContextClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || _dialogOpen || TryGetCardFromSender(sender) is not { } card || card.IsActive)
            return;

        ViewModel.SelectAccount(card);
        if (!ViewModel.IsDryRunMode && LiveSwitchConfirmationRequested is not null)
        {
            _dialogOpen = true;
            try
            {
                var confirmed = await LiveSwitchConfirmationRequested.Invoke(card);
                if (!confirmed)
                    return;
            }
            finally
            {
                _dialogOpen = false;
            }
        }

        await ViewModel.ActivateAccountCommand.ExecuteAsync(card);
        if (ViewModel.StatusMessage.Contains("(aicode)", StringComparison.OrdinalIgnoreCase))
            ReauthAccountRequested?.Invoke(card);
    }

    private async void OnSyncAccountContextClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsBusy && !_dialogOpen && TryGetCardFromSender(sender) is { } card)
            await ViewModel.SyncSingleAccountCommand.ExecuteAsync(card);
    }

    private void OnCopyEmailContextClick(object sender, RoutedEventArgs e)
    {
        if (TryGetCardFromSender(sender) is not { } card)
            return;

        var dp = new DataPackage();
        dp.SetText(card.Email);
        Clipboard.SetContent(dp);
        ViewModel.StatusMessage = Loc.Format("MsgEmailCopied", card.Email);
    }

    private async void OnDeleteAccountContextClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsBusy && !_dialogOpen && TryGetCardFromSender(sender) is { } card)
            await ConfirmAndDeleteAccountAsync(card);
    }

    private static AccountCardViewModel? TryGetCardFromSender(object sender) =>
        sender is FrameworkElement fe ? (fe.Tag ?? fe.DataContext) as AccountCardViewModel : null;

    private async Task ShowEditAccountDialogAsync(AccountCardViewModel card)
    {
        _dialogOpen = true;
        try
        {
            var labelBox = new TextBox
            {
                Header = Loc.Get("RenameFieldLabel"),
                Text = card.Label,
                MinWidth = 360
            };
            labelBox.SelectAll();

            var groupBox = new TextBox
            {
                Header = Loc.Get("GroupFieldLabel"),
                PlaceholderText = Loc.Get("GroupFieldPlaceholder"),
                Text = card.GroupName,
                MinWidth = 360
            };

            var stack = new StackPanel { Spacing = 12 };
            stack.Children.Add(new TextBlock
            {
                Text = Loc.Format("EditAccountDialogSubtitle", card.Email),
                FontSize = 12.5,
                Opacity = 0.8,
                TextWrapping = TextWrapping.Wrap
            });
            stack.Children.Add(labelBox);
            stack.Children.Add(groupBox);

            var existingGroups = ViewModel.ExistingGroupNames;
            if (existingGroups.Count > 0)
            {
                var chipsPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                foreach (var g in existingGroups.Take(5))
                {
                    var chipBtn = new Button
                    {
                        Content = g,
                        Padding = new Thickness(9, 4, 9, 4),
                        CornerRadius = new CornerRadius(6),
                        FontSize = 11
                    };
                    chipBtn.Click += (_, _) => groupBox.Text = g;
                    chipsPanel.Children.Add(chipBtn);
                }

                stack.Children.Add(new ScrollViewer
                {
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Content = chipsPanel
                });
            }

            var dialog = new ContentDialog
            {
                Title = Loc.Get("EditAccountDialogTitle"),
                Content = stack,
                PrimaryButtonText = Loc.Get("BtnSave"),
                CloseButtonText = Loc.Get("BtnCancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = XamlRoot
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.Primary)
                await ViewModel.UpdateAccountMetadataAsync(card, labelBox.Text, groupBox.Text);
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async Task ConfirmAndDeleteAccountAsync(AccountCardViewModel card)
    {
        _dialogOpen = true;
        try
        {
            var stack = new StackPanel { Spacing = 10, MinWidth = 360 };
            stack.Children.Add(new TextBlock
            {
                Text = Loc.Format("ConfirmDeleteMessage", card.Email),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13
            });

            if (card.IsActive)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = Loc.Get("ConfirmDeleteActiveWarning"),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["LabDangerCrimsonBrush"]
                });
            }

            var dialog = new ContentDialog
            {
                Title = Loc.Get("ConfirmDeleteTitle"),
                Content = stack,
                PrimaryButtonText = Loc.Get("BtnDeleteConfirm"),
                CloseButtonText = Loc.Get("BtnCancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.Primary)
                await ViewModel.DeleteAccountCommand.ExecuteAsync(card);
        }
        finally
        {
            _dialogOpen = false;
        }
    }
}
