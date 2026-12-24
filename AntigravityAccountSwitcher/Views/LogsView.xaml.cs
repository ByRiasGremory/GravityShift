using System.Diagnostics;
using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.Services.Interfaces;
using AntigravityAccountSwitcher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AntigravityAccountSwitcher.Views;

public sealed partial class LogsView : UserControl
{
    private readonly IActivityLogService _logService;
    private readonly IInjectionService _injectionService;

    public DashboardViewModel Dashboard { get; }
    public LocalizationService Loc => LocalizationService.Instance;

    public LogsView()
    {
        var app = (App)Application.Current;
        Dashboard = app.MainViewModel.Dashboard;
        _logService = app.ActivityLogService;
        _injectionService = app.InjectionService;
        InitializeComponent();
    }

    private void OnOpenLogsFolderClick(object sender, RoutedEventArgs e) =>
        OpenFolder(_logService.GetLogDirectoryPath());

    private void OnOpenBackupsFolderClick(object sender, RoutedEventArgs e) =>
        OpenFolder(_injectionService.GetBackupsRootPath());

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }
}
