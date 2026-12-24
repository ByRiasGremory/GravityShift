using System.Globalization;
using System.Text;
using System.Text.Json;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Thread-safe persistent usage telemetry service stored at %LOCALAPPDATA%\GravityShift\analytics\usage_history.json.
/// Tracks positive quota consumption deltas (ignoring reset jumps), account switches, and hourly activity patterns.
/// </summary>
public sealed class UsageAnalyticsService : IUsageAnalyticsService
{
    private const int MaxStoredSamples = 5_000;
    private static readonly TimeSpan MaxHistoryAge = TimeSpan.FromDays(90);
    private static readonly TimeSpan DeduplicateWindow = TimeSpan.FromMinutes(2);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _sync = new();
    private readonly List<UsageSample> _samples = [];
    private readonly string _analyticsDir;
    private readonly string _historyFilePath;

    public event Action? DataChanged;

    public UsageAnalyticsService()
    {
        _analyticsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GravityShift",
            "analytics");
        Directory.CreateDirectory(_analyticsDir);
        _historyFilePath = Path.Combine(_analyticsDir, "usage_history.json");
    }

    public string GetAnalyticsDirectoryPath() => _analyticsDir;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_historyFilePath))
            return;

        try
        {
            var raw = await File.ReadAllTextAsync(_historyFilePath, Encoding.UTF8, ct);
            var parsed = JsonSerializer.Deserialize<List<UsageSample>>(raw, JsonOptions);
            if (parsed is null)
                return;

            var cutoff = DateTimeOffset.UtcNow - MaxHistoryAge;
            lock (_sync)
            {
                _samples.Clear();
                _samples.AddRange(parsed
                    .Where(s => s.TimestampUtc >= cutoff)
                    .OrderBy(s => s.TimestampUtc)
                    .TakeLast(MaxStoredSamples));
            }
        }
        catch
        {
            // Keep running cleanly if history file is missing or unreadable
        }
    }

    public void RecordQuotaSnapshot(AccountProfile account)
    {
        var now = DateTimeOffset.UtcNow;
        var currGem5h = Math.Clamp(Math.Round(account.Quotas.PrimaryGemini5hPct, 2), 0, 100);
        var currGemWk = Math.Clamp(Math.Round(account.Quotas.PrimaryGeminiWeeklyPct, 2), 0, 100);
        var currClaude5h = Math.Clamp(Math.Round(account.Quotas.PrimaryClaude5hPct, 2), 0, 100);
        var currClaudeWk = Math.Clamp(Math.Round(account.Quotas.PrimaryClaudeWeeklyPct, 2), 0, 100);

        List<UsageSample> snapshot;
        lock (_sync)
        {
            var prev = _samples.LastOrDefault(s =>
                string.Equals(s.EventType, "SYNC", StringComparison.OrdinalIgnoreCase) &&
                (s.AccountId == account.Id ||
                 (!string.IsNullOrWhiteSpace(account.Email) &&
                  string.Equals(s.AccountEmail, account.Email, StringComparison.OrdinalIgnoreCase))));

            double gemDelta = 0;
            double claudeDelta = 0;
            if (prev is not null)
            {
                gemDelta = prev.Gemini5hPct > currGem5h
                    ? Math.Round(prev.Gemini5hPct - currGem5h, 2)
                    : 0;
                claudeDelta = prev.Claude5hPct > currClaude5h
                    ? Math.Round(prev.Claude5hPct - currClaude5h, 2)
                    : 0;

                // Deduplicate rapid spam-clicks with identical values
                if (now - prev.TimestampUtc < DeduplicateWindow && gemDelta == 0 && claudeDelta == 0)
                    return;
            }

            _samples.Add(new UsageSample
            {
                TimestampUtc = now,
                AccountId = account.Id,
                AccountEmail = account.Email,
                AccountLabel = string.IsNullOrWhiteSpace(account.Label) ? account.Email : account.Label,
                Gemini5hPct = currGem5h,
                GeminiWeeklyPct = currGemWk,
                Claude5hPct = currClaude5h,
                ClaudeWeeklyPct = currClaudeWk,
                GeminiDeltaConsumedPct = gemDelta,
                ClaudeDeltaConsumedPct = claudeDelta,
                EventType = "SYNC"
            });

            TrimLocked(now);
            snapshot = _samples.ToList();
        }

        DataChanged?.Invoke();
        _ = PersistSnapshotAsync(snapshot);
    }

    public void RecordAccountSwitch(AccountProfile account)
    {
        var now = DateTimeOffset.UtcNow;
        List<UsageSample> snapshot;
        lock (_sync)
        {
            _samples.Add(new UsageSample
            {
                TimestampUtc = now,
                AccountId = account.Id,
                AccountEmail = account.Email,
                AccountLabel = string.IsNullOrWhiteSpace(account.Label) ? account.Email : account.Label,
                Gemini5hPct = Math.Clamp(Math.Round(account.Quotas.PrimaryGemini5hPct, 2), 0, 100),
                GeminiWeeklyPct = Math.Clamp(Math.Round(account.Quotas.PrimaryGeminiWeeklyPct, 2), 0, 100),
                Claude5hPct = Math.Clamp(Math.Round(account.Quotas.PrimaryClaude5hPct, 2), 0, 100),
                ClaudeWeeklyPct = Math.Clamp(Math.Round(account.Quotas.PrimaryClaudeWeeklyPct, 2), 0, 100),
                GeminiDeltaConsumedPct = 0,
                ClaudeDeltaConsumedPct = 0,
                EventType = "SWITCH"
            });

            TrimLocked(now);
            snapshot = _samples.ToList();
        }

        DataChanged?.Invoke();
        _ = PersistSnapshotAsync(snapshot);
    }

    public IReadOnlyList<UsageSample> GetSamples(DateTimeOffset? sinceUtc = null, Guid? accountId = null)
    {
        lock (_sync)
        {
            IEnumerable<UsageSample> query = _samples;
            if (sinceUtc.HasValue)
                query = query.Where(s => s.TimestampUtc >= sinceUtc.Value);

            if (accountId.HasValue)
                query = query.Where(s => s.AccountId == accountId.Value);

            return query.OrderBy(s => s.TimestampUtc).ToList();
        }
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        lock (_sync)
        {
            _samples.Clear();
        }

        DataChanged?.Invoke();

        try
        {
            await File.WriteAllTextAsync(_historyFilePath, "[]", Encoding.UTF8, ct);
        }
        catch { /* non-fatal */ }
    }

    public async Task ExportCsvAsync(string filePath, CancellationToken ct = default)
    {
        var items = GetSamples();
        var sb = new StringBuilder();
        sb.AppendLine("TimestampLocal,AccountEmail,AccountLabel,EventType,Gemini5hPct,GeminiWeeklyPct,Claude5hPct,ClaudeWeeklyPct,GeminiConsumedDeltaPct,ClaudeConsumedDeltaPct");

        foreach (var s in items)
        {
            sb.Append(EscapeCsv(s.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeCsv(s.AccountEmail)).Append(',');
            sb.Append(EscapeCsv(s.AccountLabel)).Append(',');
            sb.Append(EscapeCsv(s.EventType)).Append(',');
            sb.Append(s.Gemini5hPct.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(s.GeminiWeeklyPct.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(s.Claude5hPct.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(s.ClaudeWeeklyPct.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(s.GeminiDeltaConsumedPct.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.AppendLine(s.ClaudeDeltaConsumedPct.ToString("F2", CultureInfo.InvariantCulture));
        }

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var tempPath = filePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);
        File.Move(tempPath, filePath, overwrite: true);
    }

    private void TrimLocked(DateTimeOffset now)
    {
        var cutoff = now - MaxHistoryAge;
        _samples.RemoveAll(s => s.TimestampUtc < cutoff);
        if (_samples.Count > MaxStoredSamples)
            _samples.RemoveRange(0, _samples.Count - MaxStoredSamples);
    }

    private async Task PersistSnapshotAsync(List<UsageSample> snapshot)
    {
        try
        {
            Directory.CreateDirectory(_analyticsDir);
            var json = JsonSerializer.Serialize(snapshot, JsonOptions);
            var tempPath = _historyFilePath + ".tmp";
            await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8);
            File.Move(tempPath, _historyFilePath, overwrite: true);
        }
        catch { /* non-fatal background telemetry write */ }
    }

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return $"\"{value.Replace("\"", "\"\"")}\"";

        return value;
    }
}
