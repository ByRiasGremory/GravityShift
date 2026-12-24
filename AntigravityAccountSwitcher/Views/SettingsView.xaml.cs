using System.Diagnostics;
using System.Security.Cryptography;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services;
using AntigravityAccountSwitcher.Services.Interfaces;
using AntigravityAccountSwitcher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AntigravityAccountSwitcher.Views;

public sealed partial class SettingsView : UserControl
{
    private bool _suppressPrompt;

    private readonly App _app;
    private readonly IVaultService _vaultService;
    private readonly IEncryptedBackupService _backupService;

    public SettingsViewModel ViewModel { get; }
    public LocalizationService Loc => LocalizationService.Instance;

    public SettingsView()
    {
        _app = (App)Application.Current;
        _vaultService = _app.VaultService;
        _backupService = _app.EncryptedBackupService;
        ViewModel = _app.MainViewModel.Settings;
        InitializeComponent();

        CurrentVersionBadge.Text = $"v{_app.AppUpdateService.CurrentVersion}";
        UpdateSourceLabel.Text = _app.AppUpdateService.UpdateSourceLabel;

        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsViewModel.CloudStatusMessage))
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (string.IsNullOrWhiteSpace(ViewModel.CloudStatusMessage))
                    {
                        CloudStatusBar.IsOpen = false;
                        return;
                    }
                    CloudStatusBar.Severity = ViewModel.CloudStatusIsError
                        ? InfoBarSeverity.Error
                        : InfoBarSeverity.Success;
                    CloudStatusBar.Message = ViewModel.CloudStatusMessage;
                    CloudStatusBar.IsOpen = true;
                });
            }
        };
    }

    private void OnOpenCloudAuthClick(object sender, RoutedEventArgs e) =>
        _app.CurrentWindow?.OpenCloudAuthDialog();

    private async void OnRevokeDeviceClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string deviceId } && !string.IsNullOrWhiteSpace(deviceId))
            await ViewModel.RevokeDeviceCommand.ExecuteAsync(deviceId);
    }

    private async void OnSignOutCloudClick(object sender, RoutedEventArgs e)
    {
        var keepRadio = new RadioButton
        {
            Content = Loc.Get("CloudSignOutKeepLocal"),
            IsChecked = true,
            GroupName = "SignOutVaultMode"
        };
        var clearRadio = new RadioButton
        {
            Content = Loc.Get("CloudSignOutClearLocal"),
            GroupName = "SignOutVaultMode"
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.Get("CloudSignOutConfirmMsg"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13
        });
        panel.Children.Add(keepRadio);
        panel.Children.Add(clearRadio);

        var dialog = new ContentDialog
        {
            Title = Loc.Get("CloudSignOutConfirmTitle"),
            Content = panel,
            PrimaryButtonText = Loc.Get("CloudSignOutBtn"),
            CloseButtonText = Loc.Get("BtnCancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        var res = await dialog.ShowAsync();
        if (res != ContentDialogResult.Primary)
            return;

        var clearLocal = clearRadio.IsChecked == true;
        await ViewModel.SignOutCloudAsync(clearLocal);
        if (clearLocal)
            await _app.MainViewModel.Dashboard.ReloadFromVaultAsync(ViewModel.ToSettings());
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GravityShift");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo
        {
            FileName = dir,
            UseShellExecute = true
        });
    }

    private void OnOpenAboutClick(object sender, RoutedEventArgs e) =>
        _app.MainViewModel.NavigateToCommand.Execute("About");

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        if (_app.CurrentWindow is null)
            return;

        CheckUpdatesBtn.IsEnabled = false;
        try
        {
            await _app.CurrentWindow.CheckAndPromptForUpdateAsync(showUpToDateDialog: true);
        }
        finally
        {
            CheckUpdatesBtn.IsEnabled = true;
        }
    }

    private async void OnExportEncryptedBackupClick(object sender, RoutedEventArgs e)
    {
        var pwdBox = new PasswordBox
        {
            Header = Loc.Get("BackupPasswordLabel"),
            PlaceholderText = Loc.Get("BackupPasswordPlaceholder")
        };

        var confirmBox = new PasswordBox
        {
            Header = Loc.Get("BackupPasswordConfirmLabel"),
            PlaceholderText = Loc.Get("BackupPasswordPlaceholder")
        };

        var includeSettingsBox = new CheckBox
        {
            Content = Loc.Get("BackupIncludeSettings"),
            IsChecked = true
        };

        var validationText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 239, 68, 68)),
            Visibility = Visibility.Collapsed
        };

        var panel = new StackPanel { Spacing = 12, MinWidth = 380 };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.Get("BackupExportDialogSubtitle"),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.85
        });
        panel.Children.Add(pwdBox);
        panel.Children.Add(confirmBox);
        panel.Children.Add(includeSettingsBox);
        panel.Children.Add(validationText);

        var dialog = new ContentDialog
        {
            Title = Loc.Get("BackupExportDialogTitle"),
            Content = panel,
            PrimaryButtonText = Loc.Get("BackupConfirmBtn"),
            CloseButtonText = Loc.Get("BtnCancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (pwdBox.Password.Length < 8)
            {
                args.Cancel = true;
                validationText.Text = Loc.Get("BackupErrPasswordTooShort");
                validationText.Visibility = Visibility.Visible;
                return;
            }

            if (!string.Equals(pwdBox.Password, confirmBox.Password, StringComparison.Ordinal))
            {
                args.Cancel = true;
                validationText.Text = Loc.Get("BackupErrPasswordMismatch");
                validationText.Visibility = Visibility.Visible;
                return;
            }

            validationText.Visibility = Visibility.Collapsed;
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
            return;

        var password = pwdBox.Password;
        var includeSettings = includeSettingsBox.IsChecked == true;

        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"GravityShift-Backup-{DateTime.Now:yyyyMMdd-HHmm}"
            };
            picker.FileTypeChoices.Add(Loc.Get("BackupFileTypeName"), [".gsbackup"]);

            if (_app.CurrentWindow is not null)
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_app.CurrentWindow));

            var file = await picker.PickSaveFileAsync();
            if (file is null)
                return;

            var accounts = await _vaultService.LoadAccountsAsync();
            var settings = ViewModel.ToSettings();

            await _backupService.ExportEncryptedBackupAsync(file.Path, password, accounts, settings, includeSettings);
            ShowBackupStatus(InfoBarSeverity.Success, Loc.Format("BackupMsgExportSuccess", file.Name));
        }
        catch (Exception ex)
        {
            ShowBackupStatus(InfoBarSeverity.Error, ex.Message);
        }
    }

    private async void OnImportEncryptedBackupClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            picker.FileTypeFilter.Add(".gsbackup");

            if (_app.CurrentWindow is not null)
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_app.CurrentWindow));

            var file = await picker.PickSingleFileAsync();
            if (file is null)
                return;

            var metadata = await _backupService.InspectBackupMetadataAsync(file.Path);
            var settingsPresence = metadata.IncludesSettings ? Loc.Get("BackupYes") : Loc.Get("BackupNo");

            var pwdBox = new PasswordBox
            {
                Header = Loc.Get("BackupPasswordLabel"),
                PlaceholderText = Loc.Get("BackupPasswordPlaceholder")
            };

            var mergeRadio = new RadioButton
            {
                Content = Loc.Get("BackupRestoreModeMerge"),
                IsChecked = true,
                GroupName = "RestoreMode"
            };
            var replaceRadio = new RadioButton
            {
                Content = Loc.Get("BackupRestoreModeReplace"),
                GroupName = "RestoreMode"
            };

            var restoreSettingsBox = new CheckBox
            {
                Content = Loc.Get("BackupRestoreSettingsToggle"),
                IsChecked = metadata.IncludesSettings,
                IsEnabled = metadata.IncludesSettings
            };

            var panel = new StackPanel { Spacing = 12, MinWidth = 390 };
            panel.Children.Add(new TextBlock
            {
                Text = Loc.Format(
                    "BackupRestoreMetaFormat",
                    metadata.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                    metadata.AccountCount,
                    settingsPresence),
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.85
            });
            panel.Children.Add(pwdBox);

            var modeStack = new StackPanel { Spacing = 4 };
            modeStack.Children.Add(new TextBlock
            {
                Text = Loc.Get("BackupRestoreModeLabel"),
                FontSize = 12.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            });
            modeStack.Children.Add(mergeRadio);
            modeStack.Children.Add(replaceRadio);
            panel.Children.Add(modeStack);
            panel.Children.Add(restoreSettingsBox);

            var dialog = new ContentDialog
            {
                Title = Loc.Get("BackupRestoreDialogTitle"),
                Content = panel,
                PrimaryButtonText = Loc.Get("BackupRestoreConfirmBtn"),
                CloseButtonText = Loc.Get("BtnCancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = XamlRoot
            };

            var res = await dialog.ShowAsync();
            if (res != ContentDialogResult.Primary)
                return;

            var payload = await _backupService.ImportEncryptedBackupAsync(file.Path, pwdBox.Password);
            var mode = replaceRadio.IsChecked == true ? BackupRestoreMode.ReplaceAll : BackupRestoreMode.MergeAccounts;
            var restoreSettings = restoreSettingsBox.IsChecked == true && metadata.IncludesSettings;

            var outcome = await _app.MainViewModel.RestoreFromEncryptedBackupAsync(payload, mode, restoreSettings);
            ShowBackupStatus(
                InfoBarSeverity.Success,
                Loc.Format("BackupMsgRestoreSuccess", outcome.TotalAccountsAfter, outcome.AddedCount, outcome.UpdatedCount));
        }
        catch (CryptographicException)
        {
            ShowBackupStatus(InfoBarSeverity.Error, Loc.Get("BackupErrWrongPassword"));
        }
        catch (Exception ex)
        {
            ShowBackupStatus(InfoBarSeverity.Error, ex.Message);
        }
    }

    private void ShowBackupStatus(InfoBarSeverity severity, string message)
    {
        BackupStatusBar.Severity = severity;
        BackupStatusBar.Message = message;
        BackupStatusBar.IsOpen = true;
    }

    private void OnAutoDetectPathsClick(object sender, RoutedEventArgs e)
    {
        var summary = ViewModel.AutoDetectPaths();
        var anyFound = (ViewModel.IsExePathValid && ViewModel.IsAppDataPathValid) ||
                       (ViewModel.IsIdeExePathValid && ViewModel.IsIdeStateDbPathValid);
        PathDetectInfoBar.Severity = anyFound ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        PathDetectInfoBar.Message = summary;
        PathDetectInfoBar.IsOpen = true;
    }

    private async void OnBrowseExeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.ComputerFolder
            };
            picker.FileTypeFilter.Add(".exe");

            if (_app.CurrentWindow is not null)
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_app.CurrentWindow));

            var file = await picker.PickSingleFileAsync();
            if (file is not null)
                ViewModel.AntigravityExecutablePath = file.Path;
        }
        catch (Exception ex)
        {
            PathDetectInfoBar.Severity = InfoBarSeverity.Error;
            PathDetectInfoBar.Message = ex.Message;
            PathDetectInfoBar.IsOpen = true;
        }
    }

    private async void OnBrowseAppDataClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker
            {
                SuggestedStartLocation = PickerLocationId.ComputerFolder
            };
            picker.FileTypeFilter.Add("*");

            if (_app.CurrentWindow is not null)
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_app.CurrentWindow));

            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null)
                ViewModel.AntigravityAppDataPath = folder.Path;
        }
        catch (Exception ex)
        {
            PathDetectInfoBar.Severity = InfoBarSeverity.Error;
            PathDetectInfoBar.Message = ex.Message;
            PathDetectInfoBar.IsOpen = true;
        }
    }

    private async void OnBrowseIdeExeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.ComputerFolder
            };
            picker.FileTypeFilter.Add(".exe");

            if (_app.CurrentWindow is not null)
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_app.CurrentWindow));

            var file = await picker.PickSingleFileAsync();
            if (file is not null)
                ViewModel.AntigravityIdeExecutablePath = file.Path;
        }
        catch (Exception ex)
        {
            PathDetectInfoBar.Severity = InfoBarSeverity.Error;
            PathDetectInfoBar.Message = ex.Message;
            PathDetectInfoBar.IsOpen = true;
        }
    }

    private async void OnBrowseIdeStateDbClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.ComputerFolder
            };
            picker.FileTypeFilter.Add(".vscdb");

            if (_app.CurrentWindow is not null)
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_app.CurrentWindow));

            var file = await picker.PickSingleFileAsync();
            if (file is not null)
                ViewModel.AntigravityIdeStateDbPath = file.Path;
        }
        catch (Exception ex)
        {
            PathDetectInfoBar.Severity = InfoBarSeverity.Error;
            PathDetectInfoBar.Message = ex.Message;
            PathDetectInfoBar.IsOpen = true;
        }
    }

    private async void OnDryRunToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressPrompt)
            return;

        if (!DryRunToggle.IsOn)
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
            if (res != ContentDialogResult.Primary)
            {
                _suppressPrompt = true;
                DryRunToggle.IsOn = true;
                ViewModel.IsDryRunMode = true;
                _suppressPrompt = false;
            }
        }
    }
}
