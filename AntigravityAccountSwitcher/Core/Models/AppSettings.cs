using System.Text.Json.Serialization;

namespace AntigravityAccountSwitcher.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SwitchTargetMode
{
    Both = 0,
    DesktopAppOnly = 1,
    IdeOnly = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum QuotaFailoverMode
{
    Off = 0,
    NotifyAndAsk = 1,
    AutoSwitch = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FailoverPlanScope
{
    All = 0,
    PaidOnly = 1,
    TrialOnly = 2,
    FreeOnly = 3,
    PaidAndTrial = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FailoverStrategy
{
    Highest5hQuota = 0,
    Highest5hLowestWeekly = 1,
    LowestWeeklyUsable = 2,
    HighestWeeklyQuota = 3,
    HighestGemini5h = 4,
    HighestClaude5h = 5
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

    public string CloudBaseUrl { get; set; } = "https://gravity-shift.que.ink";

    public bool SyncAppearancePreferences { get; set; } = false;

    public string CloudDeviceId { get; set; } = string.Empty;

    public string CloudCustomDeviceName { get; set; } = string.Empty;

    // Smart Quota Exhaustion Detection & Auto-Failover
    public QuotaFailoverMode QuotaFailoverMode { get; set; } = QuotaFailoverMode.NotifyAndAsk;

    public FailoverPlanScope FailoverPlanScope { get; set; } = FailoverPlanScope.All;

    public FailoverStrategy FailoverStrategy { get; set; } = FailoverStrategy.Highest5hQuota;

    public int FailoverCooldownSeconds { get; set; } = 90;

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
