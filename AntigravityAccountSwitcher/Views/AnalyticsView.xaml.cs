using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.Services.Interfaces;
using AntigravityAccountSwitcher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AntigravityAccountSwitcher.Views;

public sealed partial class AnalyticsView : UserControl
{
    private readonly App _app;
    private readonly IUsageAnalyticsService _analyticsService;

    public MainViewModel MainVm { get; }
    public AnalyticsViewModel ViewModel { get; }
    public LocalizationService Loc => LocalizationService.Instance;

    public AnalyticsView()
    {
        _app = (App)Application.Current;
        _analyticsService = _app.UsageAnalyticsService;
        MainVm = _app.MainViewModel;
        ViewModel = MainVm.Analytics;
        InitializeComponent();
    }

    private async void OnExportCsvClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"GravityShift-Usage-{DateTime.Now:yyyyMMdd-HHmm}"
            };
            picker.FileTypeChoices.Add("CSV", [".csv"]);

            if (_app.CurrentWindow is not null)
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_app.CurrentWindow));

            var file = await picker.PickSaveFileAsync();
            if (file is null)
                return;

            await _analyticsService.ExportCsvAsync(file.Path);
            ExportInfoBar.Severity = InfoBarSeverity.Success;
            ExportInfoBar.Message = Loc.Format("AnalyticsCsvSaved", file.Name);
            ExportInfoBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            ExportInfoBar.Severity = InfoBarSeverity.Error;
            ExportInfoBar.Message = ex.Message;
            ExportInfoBar.IsOpen = true;
        }
    }
}
