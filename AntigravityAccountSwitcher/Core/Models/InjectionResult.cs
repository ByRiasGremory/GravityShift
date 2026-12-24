namespace AntigravityAccountSwitcher.Core.Models;

/// <summary>
/// Audit record returned after a dry-run or live account injection operation.
/// </summary>
public sealed class InjectionResult
{
    public bool Success { get; set; }

    public bool IsDryRun { get; set; }

    public Guid AccountId { get; set; }

    public string AccountLabel { get; set; } = string.Empty;

    public string AccountEmail { get; set; } = string.Empty;

    public string BackupDirectoryPath { get; set; } = string.Empty;

    public string TargetDirectoryPath { get; set; } = string.Empty;

    public List<string> StepsLog { get; set; } = [];

    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;

    public string? ErrorMessage { get; set; }
}

/// <summary>
/// Represents a timestamped session backup folder created before injection.
/// </summary>
public sealed class BackupEntry
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public bool IsDryRun { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public int FileCount { get; set; }
    public long TotalBytes { get; set; }

    public string FormattedSize =>
        TotalBytes >= 1024 * 1024
            ? $"{TotalBytes / (1024.0 * 1024.0):F2} MB"
            : $"{Math.Max(1, TotalBytes / 1024.0):F1} KB";

    public string FormattedTimestamp => CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
}
