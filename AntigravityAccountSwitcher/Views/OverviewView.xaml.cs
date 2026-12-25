using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AntigravityAccountSwitcher.Views;

public sealed partial class OverviewView : UserControl
{
    private bool _dialogOpen;

    public MainViewModel MainVm { get; }
    public DashboardViewModel ViewModel => MainVm.Dashboard;
    public LocalizationService Loc => LocalizationService.Instance;

    public event Action? AddAccountRequested;
    public event Action<AccountCardViewModel>? ReauthAccountRequested;
    public event Func<AccountCardViewModel, Task<bool>>? LiveSwitchConfirmationRequested;

    public OverviewView()
    {
        MainVm = ((App)Application.Current).MainViewModel;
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

    private async void OnSwitchAccountClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || _dialogOpen || TryGetCard(sender) is not { } card || card.IsActive)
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

    private async void OnSyncAccountClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || _dialogOpen || TryGetCard(sender) is not { } card)
            return;

        await ViewModel.SyncSingleAccountCommand.ExecuteAsync(card);
    }

    private void OnReauthAccountClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || _dialogOpen || TryGetCard(sender) is not { } card)
            return;

        ReauthAccountRequested?.Invoke(card);
    }

    private async void OnEditAccountClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || _dialogOpen || TryGetCard(sender) is not { } card)
            return;

        await ShowEditAccountDialogAsync(card);
    }

    private async void OnDeleteAccountClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || _dialogOpen || TryGetCard(sender) is not { } card)
            return;

        await ConfirmAndDeleteAccountAsync(card);
    }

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

    private static AccountCardViewModel? TryGetCard(object sender) =>
        sender is FrameworkElement fe ? (fe.Tag ?? fe.DataContext) as AccountCardViewModel : null;
}
