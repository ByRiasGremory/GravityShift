using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace AntigravityAccountSwitcher.Views;

public sealed partial class CloudAuthDialog : ContentDialog
{
    public CloudAuthViewModel ViewModel { get; }
    public LocalizationService Loc => LocalizationService.Instance;

    public CloudAuthDialog(CloudAuthViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        ViewModel.AuthenticationCompleted += OnAuthenticated;
        Loaded += async (_, _) =>
        {
            await ViewModel.TryAutoExecuteDeepLinkAsync();
            if (!ViewModel.NeedsMergeSelection)
                ViewModel.PrepareOAuthBridgeAndListen(silentOnPortBusy: true);
        };
        Closing += (_, _) =>
        {
            ViewModel.AuthenticationCompleted -= OnAuthenticated;
            ViewModel.CancelOAuthLoopback();
        };
    }

    private void OnCopyOAuthLinkClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ErrorMessage = string.Empty;
        var url = ViewModel.PrepareOAuthBridgeAndListen(silentOnPortBusy: false);
        if (string.IsNullOrWhiteSpace(url))
            return;

        var dp = new DataPackage();
        dp.SetText(url);
        Clipboard.SetContent(dp);
        ViewModel.InfoMessage = Loc.Get("CloudOAuthLinkCopied");
    }

    private void OnAuthenticated(CloudSessionState _)
    {
        DispatcherQueue.TryEnqueue(Hide);
    }
}
