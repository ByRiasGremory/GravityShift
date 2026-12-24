using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AntigravityAccountSwitcher.Core.Models;

/// <summary>
/// Persisted telemetry sample capturing account quota snapshots and positive consumption deltas.
/// Reset jumps (remaining % increasing) record 0 consumed delta.
/// </summary>
public sealed class UsageSample
{
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid AccountId { get; set; }
    public string AccountEmail { get; set; } = string.Empty;
    public string AccountLabel { get; set; } = string.Empty;
    public double Gemini5hPct { get; set; } = 100.0;
    public double GeminiWeeklyPct { get; set; } = 100.0;
    public double Claude5hPct { get; set; } = 100.0;
    public double ClaudeWeeklyPct { get; set; } = 100.0;
    public double GeminiDeltaConsumedPct { get; set; }
    public double ClaudeDeltaConsumedPct { get; set; }
    public string EventType { get; set; } = "SYNC"; // "SYNC" or "SWITCH"
}

public sealed class HourlyActivityPoint
{
    public int Hour { get; init; }
    public string HourLabel { get; init; } = string.Empty;
    public double TotalConsumedPct { get; init; }
    public int EventCount { get; init; }
    public double BarHeight { get; init; } = 4.0;
    public SolidColorBrush BarBrush { get; init; } = new(Color.FromArgb(255, 6, 182, 212));
    public string ToolTipText { get; init; } = string.Empty;
}

public sealed class DailyUsagePoint
{
    public DateTime LocalDate { get; init; }
    public string DayLabel { get; init; } = string.Empty;
    public double GeminiConsumedPct { get; init; }
    public double ClaudeConsumedPct { get; init; }
    public double GeminiBarHeight { get; init; } = 2.0;
    public double ClaudeBarHeight { get; init; } = 2.0;
    public int SyncCount { get; init; }
    public string ToolTipText { get; init; } = string.Empty;
}

public sealed class AccountUsageRow
{
    public string Label { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public double TotalConsumedPct { get; init; }
    public string TotalConsumedText { get; init; } = string.Empty;
    public double GeminiConsumedPct { get; init; }
    public string GeminiConsumedText { get; init; } = string.Empty;
    public double ClaudeConsumedPct { get; init; }
    public string ClaudeConsumedText { get; init; } = string.Empty;
    public string CurrentGemini5hText { get; init; } = string.Empty;
    public string CurrentClaude5hText { get; init; } = string.Empty;
    public int SwitchCount { get; init; }
    public int SyncCount { get; init; }
    public string PeakHourText { get; init; } = "—";
    public string LastActiveText { get; init; } = "—";
    public SolidColorBrush BarBrush { get; init; } = new(Color.FromArgb(255, 6, 182, 212));
    public double SharePct { get; init; }
}
