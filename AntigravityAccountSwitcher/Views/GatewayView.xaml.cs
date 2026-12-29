using AntigravityAccountSwitcher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AntigravityAccountSwitcher.Views;

public sealed partial class GatewayView : UserControl
{
    public GatewayViewModel ViewModel => ((App)Application.Current).MainViewModel.Gateway;

    public GatewayView()
    {
        InitializeComponent();
    }

    private void OnTestModelClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CustomModelDisplayItem item })
            ViewModel.TestModelCommand.Execute(item);
    }

    private void OnSetDefaultModelClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CustomModelDisplayItem item })
            ViewModel.SetDefaultModelCommand.Execute(item);
    }

    private void OnEditModelClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CustomModelDisplayItem item })
            ViewModel.BeginEditModelCommand.Execute(item);
    }

    private void OnDeleteModelClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CustomModelDisplayItem item })
            ViewModel.DeleteModelCommand.Execute(item);
    }
}
