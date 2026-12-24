namespace AntigravityAccountSwitcher.Core.Models;

/// <summary>
/// Read-only snapshot of the currently active Antigravity Desktop App &amp; IDE sessions and running process states.
/// </summary>
public sealed class DesktopSessionStatus
{
    public string? ActiveEmail { get; set; }
    public bool IsAntigravityRunning { get; set; }
    public int RunningProcessCount { get; set; }
    public bool HasUnifiedCredential { get; set; }
    public string? WriterId { get; set; }

    // Dual-target breakdown (Desktop App + VS Code-based Antigravity IDE)
    public bool IsDesktopAppInstalled { get; set; }
    public int DesktopAppProcessCount { get; set; }
    public string? DesktopActiveEmail { get; set; }

    public bool IsIdeInstalled { get; set; }
    public bool IsIdeRunning { get; set; }
    public int IdeProcessCount { get; set; }
    public string? IdeActiveEmail { get; set; }

    public bool IsDesktopAppRunning => DesktopAppProcessCount > 0;

    public bool IsDesynced =>
        !string.IsNullOrWhiteSpace(DesktopActiveEmail) &&
        !string.IsNullOrWhiteSpace(IdeActiveEmail) &&
        !string.Equals(DesktopActiveEmail, IdeActiveEmail, StringComparison.OrdinalIgnoreCase);
}
