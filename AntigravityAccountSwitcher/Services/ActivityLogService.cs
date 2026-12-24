using System.Text.Json;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Thread-safe persistent activity logger stored under %LOCALAPPDATA%\GravityShift\logs\activity_logs.json.
/// </summary>
public sealed class ActivityLogService : IActivityLogService
{
    private const int MaxStoredEntries = 500;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _sync = new();
    private readonly List<ActivityLogEntry> _entries = [];
    private readonly string _logDir;
    private readonly string _logFilePath;

    public event Action<ActivityLogEntry>? EntryAdded;
    public event Action? LogsCleared;

    public ActivityLogService()
    {
        _logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GravityShift",
            "logs");
        Directory.CreateDirectory(_logDir);
        _logFilePath = Path.Combine(_logDir, "activity_logs.json");
    }

    public string GetLogDirectoryPath() => _logDir;

    public IReadOnlyList<ActivityLogEntry> GetAllEntries()
    {
        lock (_sync)
        {
            return _entries.ToList();
        }
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_logFilePath))
            return;

        try
        {
            var raw = await File.ReadAllTextAsync(_logFilePath, ct);
            var parsed = JsonSerializer.Deserialize<List<ActivityLogEntry>>(raw, JsonOptions);
            if (parsed is null)
                return;

            lock (_sync)
            {
                _entries.Clear();
                _entries.AddRange(parsed.OrderByDescending(e => e.TimestampUtc).Take(MaxStoredEntries));
            }
        }
        catch
        {
            // Keep running cleanly if log file was corrupted
        }
    }

    public void Log(string category, string message, string? accountEmail = null, string? details = null)
    {
        var entry = new ActivityLogEntry
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Category = string.IsNullOrWhiteSpace(category) ? "SYSTEM" : category.Trim().ToUpperInvariant(),
            AccountEmail = accountEmail?.Trim() ?? string.Empty,
            Message = message,
            Details = details ?? string.Empty
        };

        List<ActivityLogEntry> snapshot;
        lock (_sync)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > MaxStoredEntries)
                _entries.RemoveRange(MaxStoredEntries, _entries.Count - MaxStoredEntries);
            snapshot = _entries.ToList();
        }

        EntryAdded?.Invoke(entry);
        _ = PersistSnapshotAsync(snapshot);
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        lock (_sync)
        {
            _entries.Clear();
        }

        LogsCleared?.Invoke();

        try
        {
            await File.WriteAllTextAsync(_logFilePath, "[]", ct);
        }
        catch { /* ignored */ }
    }

    private async Task PersistSnapshotAsync(List<ActivityLogEntry> snapshot)
    {
        try
        {
            Directory.CreateDirectory(_logDir);
            var json = JsonSerializer.Serialize(snapshot, JsonOptions);
            var tmp = _logFilePath + ".tmp";
            await File.WriteAllTextAsync(tmp, json);
            File.Move(tmp, _logFilePath, overwrite: true);
        }
        catch { /* non-fatal background log write */ }
    }
}
