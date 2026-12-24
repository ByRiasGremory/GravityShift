using AntigravityAccountSwitcher.Services.Interfaces;
using Microsoft.Win32;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Manages user-scoped Windows logon autostart (HKCU\...\Run) without requiring administrator privileges.
/// Launches GravityShift with --background when minimized-to-tray background mode is enabled.
/// </summary>
public sealed class WindowsStartupService : IStartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "GravityShift";

    private readonly IActivityLogService _logger;

    public WindowsStartupService(IActivityLogService logger)
    {
        _logger = logger;
    }

    public bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(AppValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public bool IsStartMinimizedConfigured()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(AppValueName) as string;
            return !string.IsNullOrWhiteSpace(value) &&
                   value.Contains("--background", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }

    public void ApplyStartupPreference(bool enableStartup, bool startMinimizedToTray)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null)
                return;

            if (!enableStartup)
            {
                if (key.GetValue(AppValueName) is not null)
                    key.DeleteValue(AppValueName, throwOnMissingValue: false);

                _logger.Log("SYSTEM", "Windows başlangıçta otomatik çalışma kapatıldı.");
                return;
            }

            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                exePath = Path.Combine(AppContext.BaseDirectory, "GravityShift.exe");

            var command = startMinimizedToTray
                ? $"\"{exePath}\" --background"
                : $"\"{exePath}\"";

            key.SetValue(AppValueName, command, RegistryValueKind.String);
            _logger.Log(
                "SYSTEM",
                "Windows başlangıçta otomatik çalışma etkinleştirildi.",
                null,
                startMinimizedToTray ? "Arka plan (sistem tepsisi) modu" : "Pencere açık modu");
        }
        catch (Exception ex)
        {
            _logger.Log("ERROR", "Windows başlangıç ayarı kaydedilemedi.", null, ex.Message);
        }
    }
}
