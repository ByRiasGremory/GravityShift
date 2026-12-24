using System.Diagnostics;
using AntigravityAccountSwitcher.Core.Models;
using Microsoft.Win32;

namespace AntigravityAccountSwitcher.Services;

public sealed record DetectedAntigravityPaths(
    string ExecutablePath,
    bool ExecutableFound,
    string AppDataPath,
    bool AppDataFound,
    string ExecutableSource,
    string AppDataSource);

public sealed record DetectedAntigravitySuite(
    string DesktopExePath,
    bool DesktopExeFound,
    string DesktopExeSource,
    string DesktopAppDataPath,
    bool DesktopAppDataFound,
    string DesktopAppDataSource,
    string IdeExePath,
    bool IdeExeFound,
    string IdeExeSource,
    string IdeStateDbPath,
    bool IdeStateDbFound,
    string IdeStateDbSource);

/// <summary>
/// Read-only universal detector for Antigravity Desktop App and VS Code-based Antigravity IDE paths on Windows.
/// Checks running processes, Windows Uninstall/App Paths registry keys, standard install folders, and PATH.
/// Never kills, restarts, or modifies any process or file.
/// </summary>
public static class AntigravityPathDetector
{
    /// <summary>
    /// Backward-compatible Desktop App path detector.
    /// </summary>
    public static DetectedAntigravityPaths Detect()
    {
        var suite = DetectSuite();
        return new DetectedAntigravityPaths(
            suite.DesktopExePath,
            suite.DesktopExeFound,
            suite.DesktopAppDataPath,
            suite.DesktopAppDataFound,
            suite.DesktopExeSource,
            suite.DesktopAppDataSource);
    }

    /// <summary>
    /// Detects both Antigravity Desktop App and VS Code-based Antigravity IDE paths in a single read-only pass.
    /// </summary>
    public static DetectedAntigravitySuite DetectSuite()
    {
        var (desktopExe, desktopExeFound, desktopExeSource) = DetectDesktopExecutablePath();
        var (desktopData, desktopDataFound, desktopDataSource) = DetectDesktopAppDataPath();
        var (ideExe, ideExeFound, ideExeSource) = DetectIdeExecutablePath();
        var (ideDb, ideDbFound, ideDbSource) = DetectIdeStateDbPath();

        return new DetectedAntigravitySuite(
            desktopExe,
            desktopExeFound,
            desktopExeSource,
            desktopData,
            desktopDataFound,
            desktopDataSource,
            ideExe,
            ideExeFound,
            ideExeSource,
            ideDb,
            ideDbFound,
            ideDbSource);
    }

    /// <summary>
    /// Distinguishes VS Code-based Antigravity IDE installs from the standalone Electron/Desktop App.
    /// Returns true if the executable is named 'Antigravity IDE.exe' or has a sibling 'resources\app\product.json'.
    /// </summary>
    public static bool IsVsCodeBasedIdeInstall(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            return false;

        try
        {
            var fileName = Path.GetFileName(exePath.Trim());
            if (string.Equals(fileName, "Antigravity IDE.exe", StringComparison.OrdinalIgnoreCase))
                return true;

            var dir = Path.GetDirectoryName(exePath.Trim());
            if (!string.IsNullOrWhiteSpace(dir))
            {
                var productJson = Path.Combine(dir, "resources", "app", "product.json");
                if (File.Exists(productJson))
                    return true;
            }
        }
        catch { /* read-only inspection */ }

        return false;
    }

    /// <summary>
    /// Automatically fills or heals missing/non-existent paths in AppSettings without overwriting valid custom paths.
    /// Returns true if any setting was updated.
    /// </summary>
    public static bool NormalizeAndHealPaths(AppSettings settings)
    {
        var changed = false;

        var desktopExeValid = !string.IsNullOrWhiteSpace(settings.AntigravityExecutablePath) &&
                              File.Exists(settings.AntigravityExecutablePath);
        var desktopDataValid = !string.IsNullOrWhiteSpace(settings.AntigravityAppDataPath) &&
                               Directory.Exists(settings.AntigravityAppDataPath);
        var ideExeValid = !string.IsNullOrWhiteSpace(settings.AntigravityIdeExecutablePath) &&
                          File.Exists(settings.AntigravityIdeExecutablePath);
        var ideDbValid = !string.IsNullOrWhiteSpace(settings.AntigravityIdeStateDbPath) &&
                         File.Exists(settings.AntigravityIdeStateDbPath);

        if (desktopExeValid && desktopDataValid && ideExeValid && ideDbValid)
            return false;

        var suite = DetectSuite();

        if (!desktopExeValid && (suite.DesktopExeFound || string.IsNullOrWhiteSpace(settings.AntigravityExecutablePath)))
        {
            if (!string.Equals(settings.AntigravityExecutablePath, suite.DesktopExePath, StringComparison.OrdinalIgnoreCase))
            {
                settings.AntigravityExecutablePath = suite.DesktopExePath;
                changed = true;
            }
        }

        if (!desktopDataValid && (suite.DesktopAppDataFound || string.IsNullOrWhiteSpace(settings.AntigravityAppDataPath)))
        {
            if (!string.Equals(settings.AntigravityAppDataPath, suite.DesktopAppDataPath, StringComparison.OrdinalIgnoreCase))
            {
                settings.AntigravityAppDataPath = suite.DesktopAppDataPath;
                changed = true;
            }
        }

        if (!ideExeValid && (suite.IdeExeFound || string.IsNullOrWhiteSpace(settings.AntigravityIdeExecutablePath)))
        {
            if (!string.Equals(settings.AntigravityIdeExecutablePath, suite.IdeExePath, StringComparison.OrdinalIgnoreCase))
            {
                settings.AntigravityIdeExecutablePath = suite.IdeExePath;
                changed = true;
            }
        }

        if (!ideDbValid && (suite.IdeStateDbFound || string.IsNullOrWhiteSpace(settings.AntigravityIdeStateDbPath)))
        {
            if (!string.Equals(settings.AntigravityIdeStateDbPath, suite.IdeStateDbPath, StringComparison.OrdinalIgnoreCase))
            {
                settings.AntigravityIdeStateDbPath = suite.IdeStateDbPath;
                changed = true;
            }
        }

        return changed;
    }

    private static (string Path, bool Found, string Source) DetectDesktopExecutablePath()
    {
        // 1. Live running Antigravity Desktop App process (read-only MainModule query)
        try
        {
            foreach (var proc in Process.GetProcessesByName("Antigravity"))
            {
                try
                {
                    var fileName = proc.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(fileName) &&
                        File.Exists(fileName) &&
                        !IsVsCodeBasedIdeInstall(fileName))
                    {
                        return (fileName, true, "Running process");
                    }
                }
                catch { /* may lack access or be exiting */ }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch { /* ignore process enumeration failure */ }

        // 2. Windows Uninstall registry keys (HKCU, HKLM, WOW6432Node)
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var subPath in new[]
            {
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            })
            {
                var found = TryFindExeInUninstallKey(root, subPath, wantIde: false);
                if (found is not null)
                    return (found, true, "Windows Registry");
            }
        }

        // 3. App Paths registry
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\Antigravity.exe");
                var val = CleanExeValue(key?.GetValue(null) as string);
                if (!string.IsNullOrWhiteSpace(val) && File.Exists(val) && !IsVsCodeBasedIdeInstall(val))
                    return (val, true, "App Paths");
            }
            catch { /* ignore */ }
        }

        // 4. Standard installation directories across Windows users
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var candidates = new[]
        {
            Path.Combine(localApp, "Programs", "antigravity", "Antigravity.exe"),
            Path.Combine(localApp, "Programs", "Antigravity", "Antigravity.exe"),
            Path.Combine(localApp, "Antigravity", "Antigravity.exe"),
            Path.Combine(localApp, "antigravity", "Antigravity.exe"),
            Path.Combine(progFiles, "Antigravity", "Antigravity.exe"),
            Path.Combine(progFilesX86, "Antigravity", "Antigravity.exe"),
            Path.Combine(userProfile, "Antigravity", "Antigravity.exe")
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate) && !IsVsCodeBasedIdeInstall(candidate))
                return (candidate, true, "Standard folder");
        }

        // 5. PATH environment variable scan
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                try
                {
                    var exeCandidate = Path.Combine(dir, "Antigravity.exe");
                    if (File.Exists(exeCandidate) && !IsVsCodeBasedIdeInstall(exeCandidate))
                        return (exeCandidate, true, "PATH");

                    var binSibling = Path.GetFullPath(Path.Combine(dir, "..", "Antigravity.exe"));
                    if (dir.EndsWith("\\bin", StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(binSibling) &&
                        !IsVsCodeBasedIdeInstall(binSibling))
                    {
                        return (binSibling, true, "PATH (bin)");
                    }
                }
                catch { /* ignore invalid PATH segments */ }
            }
        }

        return (AppSettings.GetDefaultExePath(), false, "Default");
    }

    private static (string Path, bool Found, string Source) DetectDesktopAppDataPath()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var candidates = new[]
        {
            (Path.Combine(roaming, "Antigravity"), "Roaming AppData"),
            (Path.Combine(roaming, "antigravity"), "Roaming AppData"),
            (Path.Combine(local, "Antigravity"), "Local AppData"),
            (Path.Combine(local, "antigravity"), "Local AppData"),
            (Path.Combine(userProfile, ".antigravity"), "User Profile")
        };

        // Prefer folder that actually contains Desktop App session metadata
        foreach (var (dir, source) in candidates)
        {
            if (Directory.Exists(dir) &&
                (File.Exists(Path.Combine(dir, "app_storage.json")) ||
                 File.Exists(Path.Combine(dir, "credential-user-scope"))))
            {
                return (dir, true, source);
            }
        }

        foreach (var (dir, source) in candidates)
        {
            if (Directory.Exists(dir))
                return (dir, true, source);
        }

        return (AppSettings.GetDefaultAppDataPath(), false, "Default");
    }

    private static (string Path, bool Found, string Source) DetectIdeExecutablePath()
    {
        // 1. Live running Antigravity IDE processes (read-only MainModule query)
        foreach (var procName in new[] { "Antigravity IDE", "Antigravity" })
        {
            try
            {
                foreach (var proc in Process.GetProcessesByName(procName))
                {
                    try
                    {
                        var fileName = proc.MainModule?.FileName;
                        if (!string.IsNullOrWhiteSpace(fileName) &&
                            File.Exists(fileName) &&
                            IsVsCodeBasedIdeInstall(fileName))
                        {
                            return (fileName, true, "Running process");
                        }
                    }
                    catch { /* may lack access or be exiting */ }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
            catch { /* ignore process enumeration failure */ }
        }

        // 2. Windows Uninstall registry keys (HKCU, HKLM, WOW6432Node)
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var subPath in new[]
            {
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            })
            {
                var found = TryFindExeInUninstallKey(root, subPath, wantIde: true);
                if (found is not null)
                    return (found, true, "Windows Registry");
            }
        }

        // 3. App Paths registry
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var appPathName in new[] { "Antigravity IDE.exe", "Antigravity.exe" })
            {
                try
                {
                    using var key = root.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\App Paths\{appPathName}");
                    var val = CleanExeValue(key?.GetValue(null) as string);
                    if (!string.IsNullOrWhiteSpace(val) && File.Exists(val) && IsVsCodeBasedIdeInstall(val))
                        return (val, true, "App Paths");
                }
                catch { /* ignore */ }
            }
        }

        // 4. Standard IDE installation directories
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        var ideCandidates = new[]
        {
            Path.Combine(localApp, "Programs", "Antigravity IDE", "Antigravity IDE.exe"),
            Path.Combine(progFiles, "Antigravity IDE", "Antigravity IDE.exe"),
            Path.Combine(progFilesX86, "Antigravity IDE", "Antigravity IDE.exe"),
            Path.Combine(localApp, "Antigravity IDE", "Antigravity IDE.exe"),
            // Some VS Code-based Antigravity IDE builds install as Antigravity.exe with resources\app\product.json
            Path.Combine(localApp, "Programs", "Antigravity", "Antigravity.exe"),
            Path.Combine(localApp, "Programs", "antigravity", "Antigravity.exe"),
            Path.Combine(progFiles, "Antigravity", "Antigravity.exe")
        };

        foreach (var candidate in ideCandidates)
        {
            if (File.Exists(candidate) && IsVsCodeBasedIdeInstall(candidate))
                return (candidate, true, "Standard folder");
        }

        return (AppSettings.GetDefaultIdeExePath(), false, "Default");
    }

    private static (string Path, bool Found, string Source) DetectIdeStateDbPath()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var candidates = new[]
        {
            (Path.Combine(roaming, "Antigravity IDE", "User", "globalStorage", "state.vscdb"), "Roaming AppData (IDE)"),
            (Path.Combine(roaming, "Antigravity", "User", "globalStorage", "state.vscdb"), "Roaming AppData (Shared)"),
            (Path.Combine(local, "Antigravity IDE", "User", "globalStorage", "state.vscdb"), "Local AppData (IDE)"),
            (Path.Combine(local, "Antigravity", "User", "globalStorage", "state.vscdb"), "Local AppData (Shared)")
        };

        foreach (var (dbPath, source) in candidates)
        {
            if (File.Exists(dbPath))
                return (dbPath, true, source);
        }

        return (AppSettings.GetDefaultIdeStateDbPath(), false, "Default");
    }

    private static string? TryFindExeInUninstallKey(RegistryKey root, string subKeyPath, bool wantIde)
    {
        try
        {
            using var parent = root.OpenSubKey(subKeyPath, writable: false);
            if (parent is null)
                return null;

            foreach (var name in parent.GetSubKeyNames())
            {
                try
                {
                    using var entry = parent.OpenSubKey(name, writable: false);
                    var displayName = entry?.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(displayName) ||
                        !displayName.Contains("Antigravity", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var iconExe = CleanExeValue(entry?.GetValue("DisplayIcon") as string);
                    if (!string.IsNullOrWhiteSpace(iconExe) &&
                        iconExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(iconExe))
                    {
                        if (IsVsCodeBasedIdeInstall(iconExe) == wantIde)
                            return iconExe;
                    }

                    var installLoc = entry?.GetValue("InstallLocation") as string;
                    if (!string.IsNullOrWhiteSpace(installLoc))
                    {
                        var trimmedLoc = installLoc.Trim().Trim('"');
                        var exeNames = wantIde
                            ? new[] { "Antigravity IDE.exe", "Antigravity.exe" }
                            : new[] { "Antigravity.exe" };

                        foreach (var exeName in exeNames)
                        {
                            var candidate = Path.Combine(trimmedLoc, exeName);
                            if (File.Exists(candidate) && IsVsCodeBasedIdeInstall(candidate) == wantIde)
                                return candidate;
                        }
                    }
                }
                catch { /* ignore individual unreadable entries */ }
            }
        }
        catch { /* ignore registry key access issues */ }

        return null;
    }

    private static string? CleanExeValue(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var trimmed = raw.Trim();
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
                return trimmed[1..endQuote];
        }

        var commaIdx = trimmed.LastIndexOf(',');
        if (commaIdx > 0)
            trimmed = trimmed[..commaIdx].Trim();

        return trimmed.Trim('"');
    }
}
