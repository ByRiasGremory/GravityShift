using System.Collections.ObjectModel;
using System.Globalization;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AntigravityAccountSwitcher.ViewModels;

public sealed partial class AnalyticsViewModel : ObservableObject
{
    private readonly IUsageAnalyticsService _analytics;
    private readonly IVaultService _vaultService;
    private readonly ILocalizationService _loc;
    private readonly DispatcherQueue _dispatcherQueue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Range24hBg))]
    [NotifyPropertyChangedFor(nameof(Range7dBg))]
    [NotifyPropertyChangedFor(nameof(Range30dBg))]
    private int _selectedRangeDays = 7;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasAnalyticsData;

    [ObservableProperty]
    private bool _hasNoAnalyticsData = true;

    [ObservableProperty]
    private string _totalConsumedText = "0%";

    [ObservableProperty]
    private string _totalConsumedBreakdown = "Gemini 0% • Claude 0%";

    [ObservableProperty]
    private string _peakHourText = "—";

    [ObservableProperty]
    private string _peakHourSubtext = "—";

    [ObservableProperty]
    private string _mostActiveAccountName = "—";

    [ObservableProperty]
    private string _mostActiveAccountEmail = "—";

    [ObservableProperty]
    private string _totalEventsCountText = "0";

    [ObservableProperty]
    private string _totalEventsBreakdown = "—";

    public ObservableCollection<DailyUsagePoint> DailyPoints { get; } = [];
    public ObservableCollection<HourlyActivityPoint> HourlyPoints { get; } = [];
    public ObservableCollection<AccountUsageRow> AccountRows { get; } = [];

    public SolidColorBrush Range24hBg => GetRangeBrush(SelectedRangeDays == 1);
    public SolidColorBrush Range7dBg => GetRangeBrush(SelectedRangeDays == 7);
    public SolidColorBrush Range30dBg => GetRangeBrush(SelectedRangeDays == 30);

    public AnalyticsViewModel(
        IUsageAnalyticsService analytics,
        IVaultService vaultService,
        ILocalizationService loc)
    {
        _analytics = analytics;
        _vaultService = vaultService;
        _loc = loc;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        _analytics.DataChanged += () =>
        {
            _dispatcherQueue.TryEnqueue(async () => await RefreshAsync());
        };
    }

    partial void OnSelectedRangeDaysChanged(int value)
    {
        _ = RefreshAsync();
    }

    [RelayCommand]
    private void SetRange(string daysText)
    {
        if (int.TryParse(daysText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days))
            SelectedRangeDays = days is 1 or 7 or 30 ? days : 7;
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsLoading)
            return;

        IsLoading = true;
        try
        {
            await Task.Yield();
            var sinceUtc = DateTimeOffset.UtcNow.AddDays(-SelectedRangeDays);
            var samples = _analytics.GetSamples(sinceUtc: sinceUtc);
            var accounts = await _vaultService.LoadAccountsAsync();

            var totalGemConsumed = samples.Sum(s => s.GeminiDeltaConsumedPct);
            var totalClaudeConsumed = samples.Sum(s => s.ClaudeDeltaConsumedPct);
            var totalConsumed = totalGemConsumed + totalClaudeConsumed;
            var syncCount = samples.Count(s => string.Equals(s.EventType, "SYNC", StringComparison.OrdinalIgnoreCase));
            var switchCount = samples.Count(s => string.Equals(s.EventType, "SWITCH", StringComparison.OrdinalIgnoreCase));

            HasAnalyticsData = samples.Count > 0;
            HasNoAnalyticsData = samples.Count == 0;

            TotalConsumedText = $"{totalConsumed:F1}%";
            TotalConsumedBreakdown = $"Gemini {totalGemConsumed:F1}% • Claude {totalClaudeConsumed:F1}%";
            TotalEventsCountText = samples.Count.ToString(CultureInfo.InvariantCulture);
            TotalEventsBreakdown = $"{syncCount} sync • {switchCount} switch";

            BuildDailyChart(samples);
            BuildHourlyChart(samples);
            BuildAccountTable(samples, accounts, totalConsumed);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task ClearAnalyticsAsync()
    {
        await _analytics.ClearAsync();
        await RefreshAsync();
    }

    public void RefreshLocalization()
    {
        _ = RefreshAsync();
    }

    private void BuildDailyChart(IReadOnlyList<UsageSample> samples)
    {
        var dayCount = SelectedRangeDays == 1 ? 7 : Math.Min(SelectedRangeDays, 14);
        var todayLocal = DateTime.Now.Date;
        var startDate = todayLocal.AddDays(-(dayCount - 1));

        var rawDays = new List<(DateTime Date, double Gem, double Claude, int Syncs)>();
        for (int i = 0; i < dayCount; i++)
        {
            var d = startDate.AddDays(i);
            var daySamples = samples.Where(s => s.TimestampUtc.ToLocalTime().Date == d).ToList();
            rawDays.Add((
                d,
                Math.Round(daySamples.Sum(s => s.GeminiDeltaConsumedPct), 1),
                Math.Round(daySamples.Sum(s => s.ClaudeDeltaConsumedPct), 1),
                daySamples.Count));
        }

        var maxVal = Math.Max(1.0, rawDays.Max(x => Math.Max(x.Gem, x.Claude)));
        const double maxBarHeight = 112.0;

        DailyPoints.Clear();
        foreach (var (date, gem, claude, syncs) in rawDays)
        {
            var gemH = gem > 0 ? Math.Max(6.0, (gem / maxVal) * maxBarHeight) : 2.0;
            var claudeH = claude > 0 ? Math.Max(6.0, (claude / maxVal) * maxBarHeight) : 2.0;

            DailyPoints.Add(new DailyUsagePoint
            {
                LocalDate = date,
                DayLabel = date.ToString("dd MMM", CultureInfo.CurrentCulture),
                GeminiConsumedPct = gem,
                ClaudeConsumedPct = claude,
                GeminiBarHeight = gemH,
                ClaudeBarHeight = claudeH,
                SyncCount = syncs,
                ToolTipText = $"{date:yyyy-MM-dd}\nGemini: {gem:F1}% | Claude: {claude:F1}%\nEvents: {syncs}"
            });
        }
    }

    private void BuildHourlyChart(IReadOnlyList<UsageSample> samples)
    {
        var buckets = new (double Consumed, int Events)[24];
        foreach (var s in samples)
        {
            var h = s.TimestampUtc.ToLocalTime().Hour;
            buckets[h].Consumed += s.GeminiDeltaConsumedPct + s.ClaudeDeltaConsumedPct;
            buckets[h].Events += 1;
        }

        var maxConsumed = buckets.Max(b => b.Consumed);
        var maxEvents = buckets.Max(b => b.Events);
        var useConsumed = maxConsumed > 0;
        var scaleMax = useConsumed ? maxConsumed : Math.Max(1, maxEvents);
        const double maxBarHeight = 112.0;

        int peakHour = -1;
        double peakScore = 0;
        for (int h = 0; h < 24; h++)
        {
            var score = useConsumed ? buckets[h].Consumed : buckets[h].Events;
            if (score > peakScore)
            {
                peakScore = score;
                peakHour = h;
            }
        }

        if (peakHour >= 0)
        {
            PeakHourText = $"{peakHour:D2}:00 – {(peakHour + 1) % 24:D2}:00";
            PeakHourSubtext = $"{buckets[peakHour].Consumed:F1}% • {buckets[peakHour].Events} events";
        }
        else
        {
            PeakHourText = "—";
            PeakHourSubtext = _loc.Get("AnalyticsNoData");
        }

        HourlyPoints.Clear();
        for (int h = 0; h < 24; h++)
        {
            var val = useConsumed ? buckets[h].Consumed : buckets[h].Events;
            var height = val > 0 ? Math.Max(6.0, (val / scaleMax) * maxBarHeight) : 4.0;
            var isPeak = h == peakHour && peakScore > 0;
            var color = isPeak
                ? Color.FromArgb(255, 16, 185, 129) // Emerald peak highlight
                : val > 0
                    ? Color.FromArgb(255, 34, 211, 238) // Cyan active
                    : Color.FromArgb(55, 100, 116, 139); // Subtle muted baseline

            HourlyPoints.Add(new HourlyActivityPoint
            {
                Hour = h,
                HourLabel = h % 3 == 0 ? $"{h:D2}" : string.Empty,
                TotalConsumedPct = Math.Round(buckets[h].Consumed, 1),
                EventCount = buckets[h].Events,
                BarHeight = height,
                BarBrush = new SolidColorBrush(color),
                ToolTipText = $"{h:D2}:00 – {(h + 1) % 24:D2}:00\nConsumed: {buckets[h].Consumed:F1}%\nEvents: {buckets[h].Events}"
            });
        }
    }

    private void BuildAccountTable(
        IReadOnlyList<UsageSample> samples,
        IReadOnlyList<AccountProfile> accounts,
        double fleetTotalConsumed)
    {
        var grouped = samples
            .GroupBy(s => s.AccountEmail, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                var liveAcc = accounts.FirstOrDefault(a =>
                    string.Equals(a.Email, g.Key, StringComparison.OrdinalIgnoreCase));

                var gem = g.Sum(s => s.GeminiDeltaConsumedPct);
                var claude = g.Sum(s => s.ClaudeDeltaConsumedPct);
                var total = gem + claude;
                var switches = g.Count(s => string.Equals(s.EventType, "SWITCH", StringComparison.OrdinalIgnoreCase));
                var syncs = g.Count(s => string.Equals(s.EventType, "SYNC", StringComparison.OrdinalIgnoreCase));

                var peakBucket = g
                    .GroupBy(s => s.TimestampUtc.ToLocalTime().Hour)
                    .OrderByDescending(hg => hg.Sum(x => x.GeminiDeltaConsumedPct + x.ClaudeDeltaConsumedPct))
                    .ThenByDescending(hg => hg.Count())
                    .FirstOrDefault();

                var lastUtc = g.Max(s => s.TimestampUtc);
                var share = fleetTotalConsumed > 0
                    ? Math.Clamp((total / fleetTotalConsumed) * 100.0, 0, 100)
                    : (samples.Count > 0 ? Math.Clamp((g.Count() / (double)samples.Count) * 100.0, 0, 100) : 0);

                var color = total >= 50
                    ? Color.FromArgb(255, 245, 158, 11)
                    : total > 0
                        ? Color.FromArgb(255, 34, 211, 238)
                        : Color.FromArgb(255, 16, 185, 129);

                return new AccountUsageRow
                {
                    Label = liveAcc?.Label is { Length: > 0 } lbl ? lbl : (string.IsNullOrWhiteSpace(first.AccountLabel) ? g.Key : first.AccountLabel),
                    Email = g.Key,
                    TotalConsumedPct = Math.Round(total, 1),
                    TotalConsumedText = $"{total:F1}%",
                    GeminiConsumedPct = Math.Round(gem, 1),
                    GeminiConsumedText = $"{gem:F1}%",
                    ClaudeConsumedPct = Math.Round(claude, 1),
                    ClaudeConsumedText = $"{claude:F1}%",
                    CurrentGemini5hText = liveAcc is not null ? $"%{liveAcc.Quotas.PrimaryGemini5hPct:F0}" : "—",
                    CurrentClaude5hText = liveAcc is not null ? $"%{liveAcc.Quotas.PrimaryClaude5hPct:F0}" : "—",
                    SwitchCount = switches,
                    SyncCount = syncs,
                    PeakHourText = peakBucket is not null ? $"{peakBucket.Key:D2}:00" : "—",
                    LastActiveText = lastUtc.ToLocalTime().ToString("dd MMM HH:mm", CultureInfo.CurrentCulture),
                    BarBrush = new SolidColorBrush(color),
                    SharePct = share
                };
            })
            .OrderByDescending(r => r.TotalConsumedPct)
            .ThenByDescending(r => r.SwitchCount)
            .ThenByDescending(r => r.SyncCount)
            .ToList();

        AccountRows.Clear();
        foreach (var row in grouped)
            AccountRows.Add(row);

        var top = grouped.FirstOrDefault();
        if (top is not null)
        {
            MostActiveAccountName = top.Label;
            MostActiveAccountEmail = $"{top.Email} ({top.TotalConsumedText})";
        }
        else
        {
            MostActiveAccountName = "—";
            MostActiveAccountEmail = _loc.Get("AnalyticsNoData");
        }
    }

    private static SolidColorBrush GetRangeBrush(bool active) => active
        ? new SolidColorBrush(Color.FromArgb(48, 6, 182, 212))
        : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
}
