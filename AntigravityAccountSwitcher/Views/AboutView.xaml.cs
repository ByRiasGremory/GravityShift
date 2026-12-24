using System.Diagnostics;
using AntigravityAccountSwitcher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AntigravityAccountSwitcher.Views;

public sealed partial class AboutView : UserControl
{
    public LocalizationService Loc => LocalizationService.Instance;

    public AboutView()
    {
        InitializeComponent();
    }

    private void OnOpenHbyWebsiteClick(object sender, RoutedEventArgs e) =>
        OpenUrl("https://www.hby.biz");

    private void OnOpenDeveloperWebsiteClick(object sender, RoutedEventArgs e) =>
        OpenUrl("https://www.beratyildiz.com.tr");

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        if (Application.Current is not App app || app.CurrentWindow is null)
            return;

        AboutCheckUpdatesBtn.IsEnabled = false;
        try
        {
            await app.CurrentWindow.CheckAndPromptForUpdateAsync(showUpToDateDialog: true);
        }
        finally
        {
            AboutCheckUpdatesBtn.IsEnabled = true;
        }
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch { /* ignore shell launch failures */ }
    }
}
