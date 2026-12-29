using System.Text;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Strictly read-only background tail watcher for Antigravity's language_server.log.
/// Detects real-time quota exhaustion signatures ("Individual quota reached", "RESOURCE_EXHAUSTED",
/// "quota exhausted", "rateLimitExceeded") within ~2 seconds without touching live Antigravity files.
/// </summary>
public sealed class QuotaExhaustionWatcherService : IQuotaExhaustionWatcherService
{
    private static readonly string[] QuotaSignatures =
    [
        "Individual quota reached",
        "RESOURCE_EXHAUSTED",
        "quota exhausted",
        "quota_exceeded",
        "MODEL_CAPACITY_EXHAUSTED",
        "rateLimitExceeded"
    ];

    private readonly IActivityLogService _logger;
    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private string _logFilePath = string.Empty;
    private long _lastReadOffset;
    private int _cooldownSeconds = 90;
    private DateTimeOffset _lastTriggeredUtc = DateTimeOffset.MinValue;
    private bool _disposed;

    public event EventHandler<QuotaExhaustionEventArgs>? QuotaExhaustedDetected;
    public bool IsWatching { get; private set; }

    public QuotaExhaustionWatcherService(IActivityLogService logger)
    {
        _logger = logger;
    }

    public void Start(string antigravityAppDataPath, int cooldownSeconds = 90)
    {
        if (_disposed || string.IsNullOrWhiteSpace(antigravityAppDataPath))
            return;

        var targetLog = Path.Combine(antigravityAppDataPath, "logs", "language_server.log");
        lock (_sync)
        {
            _cooldownSeconds = Math.Clamp(cooldownSeconds, 15, 600);
            if (IsWatching && string.Equals(_logFilePath, targetLog, StringComparison.OrdinalIgnoreCase))
                return;

            StopInternal();
            _logFilePath = targetLog;
            _lastReadOffset = GetCurrentFileLengthSafe(_logFilePath);
            _cts = new CancellationTokenSource();
            IsWatching = true;
            _pollTask = Task.Run(() => PollLoopAsync(_cts.Token));
        }
    }

    public void UpdateCooldown(int cooldownSeconds)
    {
        lock (_sync)
        {
            _cooldownSeconds = Math.Clamp(cooldownSeconds, 15, 600);
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            StopInternal();
        }
    }

    private void StopInternal()
    {
        IsWatching = false;
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { _cts?.Dispose(); } catch { /* ignore */ }
        _cts = null;
        _pollTask = null;
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                CheckNewLogBytes();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Non-fatal: file may be temporarily rotated or locked
            }
        }
    }

    private void CheckNewLogBytes()
    {
        var path = _logFilePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (fs.Length < _lastReadOffset)
        {
            // Log file was truncated / rotated after Antigravity restart
            _lastReadOffset = 0;
        }

        if (fs.Length <= _lastReadOffset)
            return;

        var bytesToRead = (int)Math.Min(fs.Length - _lastReadOffset, 256 * 1024);
        fs.Seek(_lastReadOffset, SeekOrigin.Begin);
        var buffer = new byte[bytesToRead];
        var read = fs.Read(buffer, 0, bytesToRead);
        _lastReadOffset += read;

        if (read <= 0)
            return;

        var chunk = Encoding.UTF8.GetString(buffer, 0, read);
        foreach (var line in chunk.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
                continue;

            foreach (var sig in QuotaSignatures)
            {
                if (!trimmed.Contains(sig, StringComparison.OrdinalIgnoreCase))
                    continue;

                var now = DateTimeOffset.UtcNow;
                int cooldown;
                lock (_sync)
                {
                    cooldown = _cooldownSeconds;
                    if (now - _lastTriggeredUtc < TimeSpan.FromSeconds(cooldown))
                        return;
                    _lastTriggeredUtc = now;
                }

                var snippet = trimmed.Length > 240 ? trimmed[..240] + "…" : trimmed;
                _logger.Log("QUOTA", $"Antigravity canlı kota bitiş hatası algılandı ({sig}).", null, snippet);

                QuotaExhaustedDetected?.Invoke(this, new QuotaExhaustionEventArgs
                {
                    MatchedSignature = sig,
                    RawSnippet = snippet,
                    DetectedAtUtc = now
                });
                return;
            }
        }
    }

    private static long GetCurrentFileLengthSafe(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Stop();
    }
}
