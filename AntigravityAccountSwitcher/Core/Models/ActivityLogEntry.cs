using System.Text.Json.Serialization;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AntigravityAccountSwitcher.Core.Models;

/// <summary>
/// Persistent system activity log entry tracking token keep-alives, quota levels, switches, and errors.
/// </summary>
public sealed class ActivityLogEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
    public string Category { get; set; } = "SYSTEM"; // SYSTEM, TOKEN, QUOTA, SWITCH, ERROR
    public string AccountEmail { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;

    [JsonIgnore]
    public string FormattedTime => TimestampUtc.ToLocalTime().ToString("dd.MM HH:mm:ss");

    [JsonIgnore]
    public string AccountDisplay => string.IsNullOrWhiteSpace(AccountEmail) ? "Sistem" : AccountEmail;

    [JsonIgnore]
    public SolidColorBrush CategoryBackground => Category.ToUpperInvariant() switch
    {
        "TOKEN" => new SolidColorBrush(Color.FromArgb(40, 16, 185, 129)),
        "QUOTA" => new SolidColorBrush(Color.FromArgb(40, 0, 240, 255)),
        "SWITCH" => new SolidColorBrush(Color.FromArgb(42, 139, 92, 246)),
        "BACKUP" => new SolidColorBrush(Color.FromArgb(42, 245, 158, 11)),
        "ERROR" => new SolidColorBrush(Color.FromArgb(45, 239, 68, 68)),
        _ => new SolidColorBrush(Color.FromArgb(35, 148, 163, 184))
    };

    [JsonIgnore]
    public SolidColorBrush CategoryForeground => Category.ToUpperInvariant() switch
    {
        "TOKEN" => new SolidColorBrush(Color.FromArgb(255, 16, 185, 129)),
        "QUOTA" => new SolidColorBrush(Color.FromArgb(255, 0, 212, 235)),
        "SWITCH" => new SolidColorBrush(Color.FromArgb(255, 167, 139, 250)),
        "BACKUP" => new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
        "ERROR" => new SolidColorBrush(Color.FromArgb(255, 239, 68, 68)),
        _ => new SolidColorBrush(Color.FromArgb(255, 148, 163, 184))
    };
}
