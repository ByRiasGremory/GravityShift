using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AntigravityAccountSwitcher.Core.Constants;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Queries Antigravity upstream endpoints dynamically for project discovery, subscription tier,
/// live quota groups, and the modern model catalog (Neon, Carbon, Helium, Hydrogen, Claude 5.5, Image, Flash).
/// </summary>
public sealed class QuotaService : IQuotaService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly IActivityLogService _logger;
    private Func<AccountProfile, CancellationToken, Task<string>>? _tokenResolver;

    public QuotaService(IActivityLogService logger)
    {
        _logger = logger;
    }

    public void AttachTokenResolver(Func<AccountProfile, CancellationToken, Task<string>> tokenResolver)
    {
        _tokenResolver = tokenResolver;
    }

    public async Task DiscoverProjectAndPlanAsync(AccountProfile account, string accessToken, CancellationToken ct = default)
    {
        var loadBody = """{"metadata":{"ideType":"ANTIGRAVITY","platform":"PLATFORM_UNSPECIFIED","pluginType":"GEMINI"}}""";
        var loadEndpoints = new[]
        {
            $"{AntigravityConstants.ProdBaseUrl}/v1internal:loadCodeAssist",
            $"{AntigravityConstants.DailyBaseUrl}/v1internal:loadCodeAssist",
            $"{AntigravityConstants.CompanionBaseUrl}/v1internal:loadCodeAssist"
        };

        foreach (var url in loadEndpoints)
        {
            try
            {
                using var res = await SendUpstreamPostAsync(url, accessToken, account.ProjectId, loadBody, ct);
                if (!res.IsSuccessStatusCode)
                    continue;

                var json = await res.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                ExtractTierInfo(root, account);
                var discoveredProject = ExtractProjectId(root);
                if (!string.IsNullOrWhiteSpace(discoveredProject))
                {
                    account.ProjectId = discoveredProject;
                    return;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { /* Try next endpoint */ }
        }

        if (!string.IsNullOrWhiteSpace(account.ProjectId))
            return;

        var onboardBody = JsonSerializer.Serialize(new
        {
            tier_id = "free-tier",
            metadata = new
            {
                ide_type = "ANTIGRAVITY",
                ide_name = "antigravity",
                ide_version = AntigravityConstants.UserAgent
            }
        });
        var onboardEndpoints = new[]
        {
            $"{AntigravityConstants.DailyBaseUrl}/v1internal:onboardUser",
            $"{AntigravityConstants.ProdBaseUrl}/v1internal:onboardUser"
        };

        foreach (var url in onboardEndpoints)
        {
            try
            {
                using var res = await SendUpstreamPostAsync(url, accessToken, account.ProjectId, onboardBody, ct);
                if (!res.IsSuccessStatusCode)
                    continue;

                var json = await res.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                var discoveredProject = ExtractProjectId(doc.RootElement);
                if (!string.IsNullOrWhiteSpace(discoveredProject))
                {
                    account.ProjectId = discoveredProject;
                    return;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { /* Try next endpoint */ }
        }
    }

    public async Task<AccountQuotaSnapshot> SyncAccountQuotasAsync(AccountProfile account, CancellationToken ct = default)
    {
        var accessToken = _tokenResolver is not null
            ? await _tokenResolver(account, ct)
            : account.AccessToken;

        if (string.IsNullOrWhiteSpace(accessToken))
            throw new InvalidOperationException("No valid access token available for quota sync.");

        try { await DiscoverProjectAndPlanAsync(account, accessToken, ct); }
        catch { /* Continue with cached/fallback project and tier */ }

        var project = string.IsNullOrWhiteSpace(account.ProjectId)
            ? AntigravityConstants.ConsumerFallbackProjectId
            : account.ProjectId;
        var projectPayload = JsonSerializer.Serialize(new { project });

        JsonDocument? rawModelsDoc = null;
        JsonDocument? rawSummaryDoc = null;
        JsonDocument? rawUserQuotaDoc = null;
        string? summaryError = null;
        bool isValidationRequired = false;
        string? validationUrl = null;
        Exception? lastErr = null;

        foreach (var baseUrl in new[] { AntigravityConstants.DailyBaseUrl, AntigravityConstants.ProdBaseUrl })
        {
            try
            {
                var modelsTask = TryPostJsonAsync($"{baseUrl}/v1internal:fetchAvailableModels", accessToken, project, "{}", ct);
                var summaryTask = TryPostJsonWithErrorAsync($"{baseUrl}/v1internal:retrieveUserQuotaSummary", accessToken, project, projectPayload, ct);
                var quotaTask = TryPostJsonAsync($"{baseUrl}/v1internal:retrieveUserQuota", accessToken, project, projectPayload, ct);

                await Task.WhenAll(modelsTask, summaryTask, quotaTask);

                rawModelsDoc = modelsTask.Result;
                (rawSummaryDoc, summaryError, isValidationRequired, validationUrl) = summaryTask.Result;
                rawUserQuotaDoc = quotaTask.Result;

                if (rawModelsDoc is not null || rawSummaryDoc is not null || rawUserQuotaDoc is not null)
                    break;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                lastErr = ex;
            }
        }

        using (rawModelsDoc)
        using (rawSummaryDoc)
        using (rawUserQuotaDoc)
        {
            if (rawModelsDoc is null && rawSummaryDoc is null && rawUserQuotaDoc is null)
                throw lastErr ?? new InvalidOperationException("Failed to fetch quota telemetry from Antigravity upstream.");

            var snapshot = ParseQuotaSnapshot(rawModelsDoc, rawSummaryDoc, rawUserQuotaDoc);
            account.Quotas = snapshot;
            account.LastSyncAtUtc = snapshot.SyncedAtUtc;

            if (isValidationRequired)
            {
                account.RequiresValidation = true;
                account.HealthCategory = AccountHealthCategory.ValidationRequired;
                account.ValidationUrl = validationUrl;
                account.ValidationUrlFetchedAtUtc = DateTimeOffset.UtcNow;
                account.LastError = summaryError;
            }
            else if (!string.IsNullOrWhiteSpace(summaryError))
            {
                account.RequiresValidation = false;
                account.ValidationUrl = null;
                account.ValidationUrlFetchedAtUtc = null;
                account.LastError = summaryError;
                account.HealthCategory = ClassifyUpstreamHealthError(summaryError);

                if (account.HealthCategory is AccountHealthCategory.TosViolation or AccountHealthCategory.AuthRejected)
                    account.Status = AccountStatus.AuthError;
            }
            else
            {
                account.RequiresValidation = false;
                account.ValidationUrl = null;
                account.ValidationUrlFetchedAtUtc = null;
                account.LastError = null;
                account.HealthCategory = snapshot.IsWeeklyExhausted
                    ? AccountHealthCategory.QuotaExhausted
                    : AccountHealthCategory.Healthy;
            }

            if ((snapshot.IsWeeklyExhausted || snapshot.OverallHealthPct <= 1.0) && account.Status == AccountStatus.Standby)
                account.Status = AccountStatus.CoolingDown;
            else if (account.Status == AccountStatus.CoolingDown && !snapshot.IsWeeklyExhausted && snapshot.OverallHealthPct > 5.0)
                account.Status = AccountStatus.Standby;

            var groupSummary = snapshot.Groups.Count > 0
                ? string.Join(" | ", snapshot.Groups.Select(g =>
                {
                    var five = g.FiveHour is not null ? $"5s %{g.FiveHour.RemainingPercent:F0}" : "5s —";
                    var wk = g.Weekly is not null ? $"Hft %{g.Weekly.RemainingPercent:F0}" : "Hft —";
                    return $"{g.GroupName}: {five} ({wk})";
                }))
                : snapshot.HasClaudeAccess
                    ? $"Gemini: 5s %{snapshot.Gemini5hPct:F0} | Claude: 5s %{snapshot.Claude5hPct:F0}"
                    : $"Gemini: 5s %{snapshot.Gemini5hPct:F0} (Claude yok)";

            if (!string.IsNullOrWhiteSpace(summaryError))
            {
                _logger.Log(
                    "QUOTA",
                    $"Kota uyarısı ({account.TierName})",
                    account.Email,
                    $"{summaryError} | {groupSummary}");
            }
            else
            {
                _logger.Log(
                    "QUOTA",
                    $"Kota kontrol edildi ({account.TierName})",
                    account.Email,
                    groupSummary);
            }

            return snapshot;
        }
    }

    public static AccountHealthCategory ClassifyUpstreamHealthError(string? errorText)
    {
        if (string.IsNullOrWhiteSpace(errorText))
            return AccountHealthCategory.Healthy;

        var upper = errorText.ToUpperInvariant();
        if (upper.Contains("TOS_VIOLATION") || upper.Contains("TERMS OF SERVICE") || upper.Contains("DISABLED IN THIS ACCOUNT"))
            return AccountHealthCategory.TosViolation;

        if (upper.Contains("VALIDATION_REQUIRED") || upper.Contains("AGE_VERIFICATION") || upper.Contains("VERIFY YOUR ACCOUNT") || upper.Contains("18 YEARS OLD"))
            return AccountHealthCategory.ValidationRequired;

        if (upper.Contains("UNAUTHENTICATED") || upper.Contains("INVALID_GRANT") || upper.Contains("HTTP 401"))
            return AccountHealthCategory.AuthRejected;

        if (upper.Contains("BILLING") || upper.Contains("RESTRICTED_CLIENT") || upper.Contains("NO_ENTITLEMENT") || upper.Contains("HTTP 403"))
            return AccountHealthCategory.NoEntitlement;

        if (upper.Contains("RESOURCE_EXHAUSTED") || upper.Contains("HTTP 429") || upper.Contains("QUOTA"))
            return AccountHealthCategory.QuotaExhausted;

        if (upper.Contains("HTTP 5") || upper.Contains("HTTP 408") || upper.Contains("TIMEOUT"))
            return AccountHealthCategory.NetworkTransient;

        return AccountHealthCategory.Healthy;
    }

    public static string ClassifyModelFamily(string modelId)
    {
        var lower = (modelId ?? string.Empty).ToLowerInvariant();
        if (lower.Contains("image") || lower.Contains("imagen") || lower.Contains("nano-banana"))
            return "image";
        if (lower.Contains("neon"))
            return "neon";
        if (lower.Contains("carbon"))
            return "carbon";
        if (lower.Contains("helium"))
            return "helium";
        if (lower.Contains("hydrogen"))
            return "hydrogen";
        if (lower.Contains("claude") || lower.Contains("gpt-"))
            return "claude";
        if (lower.Contains("flash"))
            return "flash";
        if (lower.Contains("pro"))
            return "pro";
        return "other";
    }

    public static bool IsInternalUtilityModel(string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
            return true;

        var lower = modelId.ToLowerInvariant();
        return lower.StartsWith("chat_", StringComparison.Ordinal) ||
               lower.StartsWith("tab_", StringComparison.Ordinal) ||
               lower.EndsWith("-disabled", StringComparison.Ordinal) ||
               lower.EndsWith("-tiered", StringComparison.Ordinal) ||
               lower.Contains("-tiered-", StringComparison.Ordinal) ||
               lower.EndsWith("-sonar", StringComparison.Ordinal);
    }

    /// <summary>
    /// Cleans, reclassifies, and deduplicates cached snapshots loaded from vault.dat.
    /// </summary>
    public static void RepairCachedSnapshot(AccountQuotaSnapshot snapshot)
    {
        if (snapshot is null)
            return;

        QuotaBucketItem? gemini5h = null;
        QuotaBucketItem? geminiWeekly = null;
        QuotaBucketItem? claude5h = null;
        QuotaBucketItem? claudeWeekly = null;

        foreach (var grp in snapshot.Groups)
        {
            var id = (grp.FiveHour?.BucketId ?? grp.Weekly?.BucketId ?? grp.GroupName).ToLowerInvariant();
            if (id.Contains("3p") || id.Contains("claude"))
            {
                claude5h ??= grp.FiveHour;
                claudeWeekly ??= grp.Weekly;
            }
            else if (id.Contains("gemini") && !id.Contains("argon"))
            {
                gemini5h ??= grp.FiveHour;
                geminiWeekly ??= grp.Weekly;
            }
        }

        // Clean, reclassify, and deduplicate by DisplayName
        var cleaned = snapshot.Models
            .Where(m => !IsInternalUtilityModel(m.ModelId))
            .Select(m =>
            {
                m.Family = ClassifyModelFamily(m.ModelId);
                var wk = m.Family == "claude" ? claudeWeekly : geminiWeekly;
                if (wk is not null)
                {
                    m.WeeklyRemainingPercent = wk.RemainingPercent;
                    m.WeeklyResetTimeIso = wk.ResetTimeIso;
                }
                return m;
            });

        snapshot.Models = DeduplicateModelsByDisplayName(cleaned);

        if (gemini5h is not null)
        {
            snapshot.Gemini5hPct = gemini5h.RemainingPercent;
            snapshot.Gemini5hResetIso = gemini5h.ResetTimeIso;
        }
        if (geminiWeekly is not null)
        {
            snapshot.GeminiWeeklyPct = geminiWeekly.RemainingPercent;
            snapshot.GeminiWeeklyResetIso = geminiWeekly.ResetTimeIso;
            snapshot.ImageWeeklyPct = geminiWeekly.RemainingPercent;
            snapshot.ImageWeeklyResetIso = geminiWeekly.ResetTimeIso;
        }
        if (claude5h is not null)
        {
            snapshot.Claude5hPct = claude5h.RemainingPercent;
            snapshot.Claude5hResetIso = claude5h.ResetTimeIso;
        }
        if (claudeWeekly is not null)
        {
            snapshot.ClaudeWeeklyPct = claudeWeekly.RemainingPercent;
            snapshot.ClaudeWeeklyResetIso = claudeWeekly.ResetTimeIso;
        }

        if (!snapshot.HasClaudeAccess)
        {
            snapshot.Claude5hPct = 0;
            snapshot.ClaudeWeeklyPct = 0;
            snapshot.Claude5hResetIso = null;
            snapshot.ClaudeWeeklyResetIso = null;
        }
    }

    private static List<ModelQuotaItem> DeduplicateModelsByDisplayName(IEnumerable<ModelQuotaItem> models)
    {
        return models
            .GroupBy(m => m.DisplayName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g
                .OrderByDescending(m => ScoreCanonicalModelId(m.ModelId))
                .ThenBy(m => m.ModelId, StringComparer.Ordinal)
                .First())
            .ToList();
    }

    private static int ScoreCanonicalModelId(string modelId)
    {
        var lower = modelId.ToLowerInvariant();
        if (lower.Contains("gemini-3.5-flash-lite")) return 100;
        if (lower.Contains("gemini-4-")) return 90;
        if (lower.Contains("gemini-2.5-")) return 10; // Prefer newer canonical IDs when DisplayName matches
        return 50;
    }

    private static AccountQuotaSnapshot ParseQuotaSnapshot(
        JsonDocument? rawModelsDoc,
        JsonDocument? rawSummaryDoc,
        JsonDocument? rawUserQuotaDoc)
    {
        var parsedGroups = new List<QuotaGroupItem>();
        QuotaBucketItem? gemini5h = null, geminiWeekly = null;
        QuotaBucketItem? claude5h = null, claudeWeekly = null;

        if (rawSummaryDoc is not null &&
            rawSummaryDoc.RootElement.TryGetProperty("groups", out var groupsEl) &&
            groupsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var grp in groupsEl.EnumerateArray())
            {
                if (grp.ValueKind != JsonValueKind.Object) continue;

                var groupName = grp.TryGetProperty("displayName", out var dn) ? dn.GetString()?.Trim() ?? "Model Group" : "Model Group";
                var desc = grp.TryGetProperty("description", out var dEl) ? dEl.GetString()?.Trim() : null;

                QuotaBucketItem? group5h = null;
                QuotaBucketItem? groupWeekly = null;

                if (grp.TryGetProperty("buckets", out var bucketsEl) && bucketsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var b in bucketsEl.EnumerateArray())
                    {
                        if (b.ValueKind != JsonValueKind.Object) continue;

                        var bucketId = b.TryGetProperty("bucketId", out var bi) ? bi.GetString()?.Trim() ?? "" : "";
                        var window = b.TryGetProperty("window", out var wEl) ? wEl.GetString()?.Trim() ?? "" : "";
                        var frac = b.TryGetProperty("remainingFraction", out var rf) && rf.TryGetDouble(out var f) ? f : 1.0;
                        var pct = Math.Round(Math.Clamp(frac * 100.0, 0.0, 100.0), 2);
                        var resetTime = b.TryGetProperty("resetTime", out var rt) ? rt.GetString() : null;
                        var bDisplay = b.TryGetProperty("displayName", out var bdn) ? bdn.GetString() ?? window : window;
                        var bDesc = b.TryGetProperty("description", out var bde) ? bde.GetString() : null;

                        var detail = new QuotaBucketItem
                        {
                            BucketId = bucketId,
                            DisplayName = bDisplay,
                            Window = window,
                            RemainingPercent = pct,
                            ResetTimeIso = resetTime,
                            Description = bDesc
                        };

                        if (window == "5h" || bucketId.EndsWith("-5h", StringComparison.OrdinalIgnoreCase))
                            group5h = detail;
                        else if (window == "weekly" || bucketId.EndsWith("-weekly", StringComparison.OrdinalIgnoreCase))
                            groupWeekly = detail;

                        var lowerBucket = bucketId.ToLowerInvariant();
                        if (lowerBucket.Contains("3p") || lowerBucket.Contains("claude"))
                        {
                            if (window == "5h" || lowerBucket.Contains("5h")) claude5h = detail;
                            if (window == "weekly" || lowerBucket.Contains("weekly")) claudeWeekly = detail;
                        }
                        else if (lowerBucket.Contains("gemini") && !lowerBucket.Contains("argon"))
                        {
                            if (window == "5h" || lowerBucket.Contains("5h")) gemini5h = detail;
                            if (window == "weekly" || lowerBucket.Contains("weekly")) geminiWeekly = detail;
                        }
                    }
                }

                parsedGroups.Add(new QuotaGroupItem
                {
                    GroupName = groupName,
                    Description = desc,
                    FiveHour = group5h,
                    Weekly = groupWeekly
                });
            }
        }

        var modelMap = new Dictionary<string, ModelQuotaItem>(StringComparer.Ordinal);

        if (rawModelsDoc is not null &&
            rawModelsDoc.RootElement.TryGetProperty("models", out var modelsObj) &&
            modelsObj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in modelsObj.EnumerateObject())
            {
                var modelId = prop.Name;
                if (IsInternalUtilityModel(modelId))
                    continue;

                var info = prop.Value;
                if (info.ValueKind != JsonValueKind.Object) continue;

                var frac = 1.0;
                string? resetTime = null;
                if (info.TryGetProperty("quotaInfo", out var qInfo) && qInfo.ValueKind == JsonValueKind.Object)
                {
                    if (qInfo.TryGetProperty("remainingFraction", out var rf) && rf.TryGetDouble(out var f))
                        frac = f;
                    if (qInfo.TryGetProperty("resetTime", out var rt))
                        resetTime = rt.GetString();
                }

                var displayName = info.TryGetProperty("displayName", out var dn) && !string.IsNullOrWhiteSpace(dn.GetString())
                    ? dn.GetString()!.Trim()
                    : modelId;

                var family = ClassifyModelFamily(modelId);
                var weeklyBucket = family == "claude" ? claudeWeekly : geminiWeekly;

                modelMap[modelId] = new ModelQuotaItem
                {
                    ModelId = modelId,
                    DisplayName = displayName,
                    Family = family,
                    RemainingPercent = Math.Round(Math.Clamp(frac * 100.0, 0.0, 100.0), 2),
                    ResetTimeIso = resetTime,
                    WeeklyRemainingPercent = weeklyBucket?.RemainingPercent,
                    WeeklyResetTimeIso = weeklyBucket?.ResetTimeIso,
                    ContextLength = info.TryGetProperty("maxTokens", out var mt) && mt.TryGetInt32(out var ctx) ? ctx : null,
                    MaxOutputTokens = info.TryGetProperty("maxOutputTokens", out var mo) && mo.TryGetInt32(out var outTok) ? outTok : null,
                    SupportsThinking = info.TryGetProperty("supportsThinking", out var st) && st.ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? st.GetBoolean()
                        : null
                };
            }
        }

        if (rawUserQuotaDoc is not null &&
            rawUserQuotaDoc.RootElement.TryGetProperty("buckets", out var userBuckets) &&
            userBuckets.ValueKind == JsonValueKind.Array)
        {
            foreach (var b in userBuckets.EnumerateArray())
            {
                if (b.ValueKind != JsonValueKind.Object) continue;
                if (!b.TryGetProperty("modelId", out var mEl)) continue;

                var modelId = mEl.GetString()?.Trim();
                if (IsInternalUtilityModel(modelId))
                    continue;

                var frac = b.TryGetProperty("remainingFraction", out var rf) && rf.TryGetDouble(out var f) ? f : 1.0;
                var pct = Math.Round(Math.Clamp(frac * 100.0, 0.0, 100.0), 2);
                var resetTime = b.TryGetProperty("resetTime", out var rt) ? rt.GetString() : null;
                var family = ClassifyModelFamily(modelId!);
                var weeklyBucket = family == "claude" ? claudeWeekly : geminiWeekly;

                if (modelMap.TryGetValue(modelId!, out var existing))
                {
                    existing.RemainingPercent = pct;
                    if (!string.IsNullOrWhiteSpace(resetTime)) existing.ResetTimeIso = resetTime;
                    if (weeklyBucket is not null)
                    {
                        existing.WeeklyRemainingPercent = weeklyBucket.RemainingPercent;
                        existing.WeeklyResetTimeIso = weeklyBucket.ResetTimeIso;
                    }
                }
                else
                {
                    modelMap[modelId!] = new ModelQuotaItem
                    {
                        ModelId = modelId!,
                        DisplayName = modelId!,
                        Family = family,
                        RemainingPercent = pct,
                        ResetTimeIso = resetTime,
                        WeeklyRemainingPercent = weeklyBucket?.RemainingPercent,
                        WeeklyResetTimeIso = weeklyBucket?.ResetTimeIso
                    };
                }
            }
        }

        var details = DeduplicateModelsByDisplayName(modelMap.Values);

        var imageModels = details.Where(d => d.Family == "image").ToList();
        var claudeModels = details.Where(d => d.Family == "claude").ToList();
        var geminiModels = details.Where(d => d.Family is not ("claude" or "image")).ToList();

        var gemini5hPct = gemini5h?.RemainingPercent ?? (geminiModels.Count > 0 ? geminiModels.Min(m => m.RemainingPercent) : 100.0);
        var gemini5hReset = gemini5h?.ResetTimeIso ?? geminiModels.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m.ResetTimeIso))?.ResetTimeIso;
        var geminiWeeklyPct = geminiWeekly?.RemainingPercent ?? 100.0;
        var geminiWeeklyReset = geminiWeekly?.ResetTimeIso;

        var hasClaude = claude5h is not null || claudeWeekly is not null || claudeModels.Count > 0;
        var claude5hPct = hasClaude
            ? (claude5h?.RemainingPercent ?? (claudeModels.Count > 0 ? claudeModels.Min(m => m.RemainingPercent) : 0.0))
            : 0.0;
        var claude5hReset = hasClaude
            ? (claude5h?.ResetTimeIso ?? claudeModels.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m.ResetTimeIso))?.ResetTimeIso)
            : null;
        var claudeWeeklyPct = hasClaude ? (claudeWeekly?.RemainingPercent ?? 100.0) : 0.0;
        var claudeWeeklyReset = hasClaude ? claudeWeekly?.ResetTimeIso : null;

        var image5hPct = imageModels.Count > 0 ? imageModels.Min(m => m.RemainingPercent) : gemini5hPct;
        var image5hReset = imageModels.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m.ResetTimeIso))?.ResetTimeIso ?? gemini5hReset;

        return new AccountQuotaSnapshot
        {
            Gemini5hPct = Math.Round(gemini5hPct, 2),
            Gemini5hResetIso = gemini5hReset,
            GeminiWeeklyPct = Math.Round(geminiWeeklyPct, 2),
            GeminiWeeklyResetIso = geminiWeeklyReset,

            Claude5hPct = Math.Round(claude5hPct, 2),
            Claude5hResetIso = claude5hReset,
            ClaudeWeeklyPct = Math.Round(claudeWeeklyPct, 2),
            ClaudeWeeklyResetIso = claudeWeeklyReset,

            Image5hPct = Math.Round(image5hPct, 2),
            Image5hResetIso = image5hReset,
            ImageWeeklyPct = Math.Round(geminiWeeklyPct, 2),
            ImageWeeklyResetIso = geminiWeeklyReset,

            Groups = parsedGroups,
            Models = details,
            SyncedAtUtc = DateTimeOffset.UtcNow
        };
    }

    private static async Task<(JsonDocument? Doc, string? ErrorSummary, bool IsValidationRequired, string? ValidationUrl)> TryPostJsonWithErrorAsync(
        string url,
        string accessToken,
        string projectId,
        string body,
        CancellationToken ct)
    {
        try
        {
            using var res = await SendUpstreamPostAsync(url, accessToken, projectId, body, ct);
            var text = await res.Content.ReadAsStringAsync(ct);

            if (!res.IsSuccessStatusCode)
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    try
                    {
                        using var errDoc = JsonDocument.Parse(text);
                        if (errDoc.RootElement.TryGetProperty("error", out var errObj) && errObj.ValueKind == JsonValueKind.Object)
                        {
                            var msg = errObj.TryGetProperty("message", out var mEl) ? mEl.GetString() : null;
                            string? reason = null;
                            string? validationUrl = null;
                            bool isValidationRequired = false;

                            if (errObj.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var d in details.EnumerateArray())
                                {
                                    if (d.TryGetProperty("reason", out var rEl) && rEl.ValueKind == JsonValueKind.String)
                                    {
                                        var rStr = rEl.GetString();
                                        reason ??= rStr;
                                        if (string.Equals(rStr, "VALIDATION_REQUIRED", StringComparison.OrdinalIgnoreCase))
                                            isValidationRequired = true;
                                    }

                                    if (string.IsNullOrWhiteSpace(validationUrl) &&
                                        d.TryGetProperty("metadata", out var meta) &&
                                        meta.ValueKind == JsonValueKind.Object &&
                                        meta.TryGetProperty("validation_url", out var vUrlEl) &&
                                        vUrlEl.ValueKind == JsonValueKind.String)
                                    {
                                        validationUrl = vUrlEl.GetString();
                                    }

                                    if (string.IsNullOrWhiteSpace(validationUrl) &&
                                        d.TryGetProperty("links", out var links) &&
                                        links.ValueKind == JsonValueKind.Array)
                                    {
                                        foreach (var lk in links.EnumerateArray())
                                        {
                                            if (lk.TryGetProperty("url", out var lkUrlEl) &&
                                                lkUrlEl.ValueKind == JsonValueKind.String &&
                                                (lkUrlEl.GetString()?.StartsWith("https://accounts.google.com/", StringComparison.OrdinalIgnoreCase) == true))
                                            {
                                                validationUrl = lkUrlEl.GetString();
                                                break;
                                            }
                                        }
                                    }
                                }
                            }

                            var summary = !string.IsNullOrWhiteSpace(reason)
                                ? $"{reason}: {msg ?? res.StatusCode.ToString()}"
                                : (msg ?? $"HTTP {(int)res.StatusCode}");
                            return (null, summary, isValidationRequired, validationUrl);
                        }
                    }
                    catch { /* fall back to status code */ }
                }

                return (null, $"HTTP {(int)res.StatusCode}", false, null);
            }

            return (string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text), null, false, null);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return (null, null, false, null);
        }
    }

    private static async Task<JsonDocument?> TryPostJsonAsync(
        string url,
        string accessToken,
        string projectId,
        string body,
        CancellationToken ct)
    {
        try
        {
            using var res = await SendUpstreamPostAsync(url, accessToken, projectId, body, ct);
            if (!res.IsSuccessStatusCode)
                return null;

            var text = await res.Content.ReadAsStringAsync(ct);
            return string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return null;
        }
    }

    private static Task<HttpResponseMessage> SendUpstreamPostAsync(
        string url,
        string accessToken,
        string projectId,
        string jsonBody,
        CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };

        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Accept.ParseAdd("application/json");
        req.Headers.TryAddWithoutValidation("User-Agent", AntigravityConstants.UserAgent);
        req.Headers.TryAddWithoutValidation("x-goog-api-client", AntigravityConstants.ApiClientHeader);
        if (!string.IsNullOrWhiteSpace(projectId))
            req.Headers.TryAddWithoutValidation("x-goog-request-params", $"project={projectId}");

        return Http.SendAsync(req, ct);
    }

    private static void ExtractTierInfo(JsonElement root, AccountProfile account)
    {
        string? paidName = null;
        string? currentName = null;
        string? paidId = null;
        string? currentId = null;

        if (root.TryGetProperty("paidTier", out var paid) && paid.ValueKind == JsonValueKind.Object)
        {
            paidId = paid.TryGetProperty("id", out var pid) ? pid.GetString() : null;
            paidName = paid.TryGetProperty("name", out var pname) ? pname.GetString() : null;
        }

        if (root.TryGetProperty("currentTier", out var curr) && curr.ValueKind == JsonValueKind.Object)
        {
            currentId = curr.TryGetProperty("id", out var cid) ? cid.GetString() : null;
            currentName = curr.TryGetProperty("name", out var cname) ? cname.GetString() : null;
        }

        var hasPaidIdOrName = !string.IsNullOrWhiteSpace(paidId ?? paidName);
        var isTrialOrFree = (paidName ?? string.Empty).Contains("trial", StringComparison.OrdinalIgnoreCase) ||
                            (paidId ?? string.Empty).Contains("free", StringComparison.OrdinalIgnoreCase) ||
                            (currentName ?? string.Empty).Contains("trial", StringComparison.OrdinalIgnoreCase);

        account.IsPaidTierFlag = hasPaidIdOrName && !isTrialOrFree;

        if (!string.IsNullOrWhiteSpace(paidId ?? currentId))
            account.TierId = (paidId ?? currentId)!;
        else if (string.IsNullOrWhiteSpace(account.TierId))
            account.TierId = "free-tier";

        if (!string.IsNullOrWhiteSpace(paidName ?? currentName))
            account.TierName = (paidName ?? currentName)!;
        else if (string.IsNullOrWhiteSpace(account.TierName))
            account.TierName = "Free";
    }

    private static string? ExtractProjectId(JsonElement root)
    {
        static string? ExtractFromElement(JsonElement el)
        {
            if (el.ValueKind == JsonValueKind.String)
                return NormalizeProjectId(el.GetString());

            if (el.ValueKind == JsonValueKind.Object)
            {
                foreach (var propName in new[] { "id", "projectId", "name" })
                {
                    if (el.TryGetProperty(propName, out var sub) && sub.ValueKind == JsonValueKind.String)
                    {
                        var norm = NormalizeProjectId(sub.GetString());
                        if (!string.IsNullOrWhiteSpace(norm))
                            return norm;
                    }
                }
            }

            return null;
        }

        foreach (var key in new[] { "cloudaicompanionProject", "projectId", "project" })
        {
            if (root.TryGetProperty(key, out var el))
            {
                var found = ExtractFromElement(el);
                if (!string.IsNullOrWhiteSpace(found))
                    return found;
            }
        }

        if (root.TryGetProperty("response", out var resp) && resp.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in new[] { "cloudaicompanionProject", "projectId", "project" })
            {
                if (resp.TryGetProperty(key, out var el))
                {
                    var found = ExtractFromElement(el);
                    if (!string.IsNullOrWhiteSpace(found))
                        return found;
                }
            }
        }

        return null;
    }

    private static string? NormalizeProjectId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var trimmed = raw.Trim();
        return trimmed.StartsWith("projects/", StringComparison.OrdinalIgnoreCase)
            ? trimmed["projects/".Length..].Trim()
            : trimmed;
    }
}
