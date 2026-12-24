using System.Text.Json.Serialization;

namespace AntigravityAccountSwitcher.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SwitchTargetMode
{
    Both = 0,
    DesktopAppOnly = 1,
    IdeOnly = 2
}

/// <summary>
/// Persisted application configuration for GravityShift.
/// DryRunMode defaults to true to protect any active Antigravity Desktop App / IDE session during development/testing.
/// </summary>
public sealed class AppSettings
{
    public string Language { get; set; } = "tr-TR";

    public string Theme { get; set; } = "Dark";

    public bool IsDryRunMode { get; set; } = true;

    public bool ConfirmBeforeLiveSwitch { get; set; } = true;

    public bool AutoRelaunchAntigravity { get; set; } = false;

    public bool MinimizeToTrayOnClose { get; set; } = true;

    public bool StartWithWindows { get; set; } = false;

    public bool StartMinimizedToTray { get; set; } = true;

    public bool AutoRefreshEnabled { get; set; } = true;

    public int AutoRefreshIntervalMinutes { get; set; } = 5;

    public bool AutoCheckUpdates { get; set; } = true;

    public SwitchTargetMode TargetMode { get; set; } = SwitchTargetMode.Both;

    public string AntigravityExecutablePath { get; set; } = GetDefaultExePath();

    public string AntigravityAppDataPath { get; set; } = GetDefaultAppDataPath();

    public string AntigravityIdeExecutablePath { get; set; } = GetDefaultIdeExePath();

    public string AntigravityIdeStateDbPath { get; set; } = GetDefaultIdeStateDbPath();

    public CloudSyncMode SyncMode { get; set; } = CloudSyncMode.LocalOnly;

    public string CloudBaseUrl { get; set; } = string.Empty;

    public bool SyncAppearancePreferences { get; set; } = false;

    public string CloudDeviceId { get; set; } = string.Empty;

    public string CloudCustomDeviceName { get; set; } = string.Empty;

    public static string GetDefaultExePath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "Antigravity",
            "Antigravity.exe");

    public static string GetDefaultAppDataPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Antigravity");

    public static string GetDefaultIdeExePath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "Antigravity IDE",
            "Antigravity IDE.exe");

    public static string GetDefaultIdeStateDbPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Antigravity IDE",
            "User",
            "globalStorage",
            "state.vscdb");
}
