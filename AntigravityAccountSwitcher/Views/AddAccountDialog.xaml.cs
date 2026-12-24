using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace AntigravityAccountSwitcher.Views;

public sealed partial class AddAccountDialog : ContentDialog
{
    public AddAccountViewModel ViewModel { get; }
    public LocalizationService Loc => LocalizationService.Instance;

    public AddAccountDialog(AddAccountViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        ViewModel.AccountAuthenticated += OnAuthenticated;
        Loaded += (_, _) => ViewModel.PrepareAuthLinkAndListen(silentOnPortBusy: true);
        Closing += (_, _) =>
        {
            ViewModel.AccountAuthenticated -= OnAuthenticated;
            ViewModel.CancelLoopback();
        };
    }

    private void OnCopyAuthLinkClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ErrorMessage = string.Empty;
        var url = ViewModel.PrepareAuthLinkAndListen(silentOnPortBusy: false);

        var dp = new DataPackage();
        dp.SetText(url);
        Clipboard.SetContent(dp);
        ViewModel.InfoMessage = Loc.Get("MsgAuthLinkCopied");
    }

    private void OnAuthenticated(Core.Models.AccountProfile _)
    {
        DispatcherQueue.TryEnqueue(Hide);
    }
}
