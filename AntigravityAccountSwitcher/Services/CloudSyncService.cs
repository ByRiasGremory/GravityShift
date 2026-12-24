using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Offline-first delta sync engine for GravityShift Cloud.
/// Preserves device-local credentials (CapturedCredentialBlobBase64, CredentialScopeId,
/// LastInjectedAtUtc), local Active status, and respects CloudSyncMode.LocalOnly strictly.
/// </summary>
public sealed class CloudSyncService : ICloudSyncService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IVaultService _vaultService;
    private readonly ICloudAuthService _cloudAuth;
    private readonly IActivityLogService _logger;
    private readonly ILocalizationService _loc;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly object _tombstoneLock = new();
    private readonly object _debounceLock = new();
    private readonly ConcurrentQueue<CloudVaultSyncEvent> _pendingEvents = new();
    private readonly HashSet<string> _sentEventKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _tombstonesPath;

    private AppSettings _settingsSnapshot = new();
    private CancellationTokenSource? _debounceCts;

    public event Action? SyncStatusChanged;
    public event Action<CloudSyncResult>? AccountsUpdated;
    public event Action<string>? RemoteWipeExecuted;
    public event Action<string>? SessionRevokedDetected;

    public bool IsSyncing { get; private set; }
    public bool IsOnline { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset? LastSyncAtUtc => _cloudAuth.CurrentSession?.LastSyncAtUtc;
    public int UnreadNotificationsCount => _cloudAuth.CurrentSession?.UnreadNotificationsCount ?? 0;

    public CloudSyncService(
        IVaultService vaultService,
        ICloudAuthService cloudAuth,
        IActivityLogService logger,
        ILocalizationService loc)
    {
        _vaultService = vaultService;
        _cloudAuth = cloudAuth;
        _logger = logger;
        _loc = loc;

        var rootDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GravityShift");
        Directory.CreateDirectory(rootDir);
        _tombstonesPath = Path.Combine(rootDir, "cloud_tombstones.json");

        _cloudAuth.SessionChanged += _ => SyncStatusChanged?.Invoke();
        _cloudAuth.SessionInvalidated += msg =>
        {
            IsOnline = false;
            LastError = msg;
            SyncStatusChanged?.Invoke();
            SessionRevokedDetected?.Invoke(msg);
        };
        _cloudAuth.RemoteWipeDetected += msg =>
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    IsOnline = false;
                    await _vaultService.SaveAccountsAsync([]);
                    await ClearTombstonesAsync();
                    var wipeMsg = _loc.Get("CloudRemoteWipeMsg");
                    LastError = wipeMsg;
                    SyncStatusChanged?.Invoke();
                    RemoteWipeExecuted?.Invoke(wipeMsg);
                }
                catch { /* best effort wipe */ }
            });
        };
    }

    public void UpdateSettingsSnapshot(AppSettings settings)
    {
        _settingsSnapshot = settings;
        SyncStatusChanged?.Invoke();
    }

    public void TrackDeletion(AccountProfile account)
    {
        if (account.IsDemoPreview)
            return;

        lock (_tombstoneLock)
        {
            var list = LoadTombstonesUnsafe();
            list.RemoveAll(t =>
                t.Id == account.Id ||
                (!string.IsNullOrWhiteSpace(account.Email) &&
                 !string.IsNullOrWhiteSpace(t.Email) &&
                 string.Equals(t.Email, account.Email.Trim(), StringComparison.OrdinalIgnoreCase)));
            list.Add(new CloudTombstoneEntry
            {
                Id = account.Id,
                Email = account.Email?.Trim() ?? string.Empty,
                BaseVersion = account.CloudVersion,
                DeletedAtUtc = DateTimeOffset.UtcNow
            });
            SaveTombstonesUnsafe(list);
        }
    }

    public void ClearPendingTombstoneForAccount(AccountProfile account)
    {
        if (account.IsDemoPreview)
            return;

        lock (_tombstoneLock)
        {
            var list = LoadTombstonesUnsafe();
            if (list.Count == 0)
                return;

            var removed = list.RemoveAll(t =>
                t.Id == account.Id ||
                (!string.IsNullOrWhiteSpace(account.Email) &&
                 !string.IsNullOrWhiteSpace(t.Email) &&
                 string.Equals(t.Email, account.Email.Trim(), StringComparison.OrdinalIgnoreCase)));

            if (removed > 0)
                SaveTombstonesUnsafe(list);
        }
    }

    public void QueueSyncEvent(string type, string title, string body, string channel = "in_app")
    {
        if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body))
            return;

        var dedupeKey = $"{type}:{title}";
        lock (_sentEventKeys)
        {
            if (!_sentEventKeys.Add(dedupeKey))
                return;
        }

        _pendingEvents.Enqueue(new CloudVaultSyncEvent
        {
            Type = type.Trim(),
            Title = title.Trim(),
            Body = body.Trim(),
            Channel = channel
        });
    }

    public void ScheduleDebouncedSync()
    {
        if (_settingsSnapshot.SyncMode == CloudSyncMode.LocalOnly || !_cloudAuth.HasActiveSession)
            return;

        CancellationTokenSource cts;
        lock (_debounceLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            cts = _debounceCts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), cts.Token);
                await SyncNowAsync(_settingsSnapshot, cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Debounced by a newer edit
            }
            catch
            {
                // Errors are recorded in LastError
            }
        });
    }

    public async Task<CloudSyncResult> SyncNowAsync(AppSettings settings, CancellationToken ct = default)
    {
        _settingsSnapshot = settings;
        if (settings.SyncMode == CloudSyncMode.LocalOnly || !_cloudAuth.HasActiveSession)
        {
            return new CloudSyncResult
            {
                Success = false,
                Message = _loc.Get("CloudLocalModeDesc")
            };
        }

        await _syncLock.WaitAsync(ct);
        IsSyncing = true;
        LastError = null;
        SyncStatusChanged?.Invoke();

        try
        {
            var session = _cloudAuth.CurrentSession ?? await _cloudAuth.LoadSessionAsync(ct);
            if (session is null)
            {
                return new CloudSyncResult { Success = false, Message = "No active cloud session." };
            }

            var accounts = (await _vaultService.LoadAccountsAsync(ct)).ToList();
            List<CloudTombstoneEntry> tombstones;
            lock (_tombstoneLock)
            {
                tombstones = LoadTombstonesUnsafe();
            }

            var dirtyAccounts = accounts
                .Where(a => !a.IsDemoPreview && (a.IsDirtyForSync || a.CloudVersion == 0))
                .ToList();

            if (tombstones.Count > 0 && dirtyAccounts.Count > 0)
            {
                var dirtyIds = dirtyAccounts.Select(a => a.Id).ToHashSet();
                var dirtyEmails = dirtyAccounts
                    .Select(a => a.Email?.Trim())
                    .Where(e => !string.IsNullOrWhiteSpace(e))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var pruned = tombstones.RemoveAll(t =>
                    dirtyIds.Contains(t.Id) ||
                    (!string.IsNullOrWhiteSpace(t.Email) && dirtyEmails.Contains(t.Email.Trim())));

                if (pruned > 0)
                {
                    lock (_tombstoneLock)
                    {
                        var persisted = LoadTombstonesUnsafe();
                        persisted.RemoveAll(t =>
                            dirtyIds.Contains(t.Id) ||
                            (!string.IsNullOrWhiteSpace(t.Email) && dirtyEmails.Contains(t.Email.Trim())));
                        SaveTombstonesUnsafe(persisted);
                    }
                }
            }

            var eventsToSend = new List<CloudVaultSyncEvent>();
            while (eventsToSend.Count < 10 && _pendingEvents.TryDequeue(out var ev))
                eventsToSend.Add(ev);

            var request = new CloudVaultSyncRequest
            {
                SinceCursor = session.LastSyncCursorUtc,
                Upserts = dirtyAccounts.Select(a => ToCloudPayload(a, force: false)).ToList(),
                Deletions = tombstones.Select(t => new CloudVaultSyncDeletion
                {
                    Id = t.Id,
                    BaseVersion = t.BaseVersion > 0 ? t.BaseVersion : null
                }).ToList(),
                Events = eventsToSend
            };

            var res = await _cloudAuth.SendAuthenticatedRequestAsync(HttpMethod.Post, "/api/v1/vault/sync", request, ct);
            if (res.StatusCode == HttpStatusCode.Unauthorized)
            {
                IsOnline = false;
                LastError = "Session revoked or expired.";
                return new CloudSyncResult { Success = false, SessionRevoked = true, Message = LastError };
            }

            if ((int)res.StatusCode >= 400)
            {
                IsOnline = false;
                LastError = ExtractError(res.JsonBody, $"Sync failed (HTTP {(int)res.StatusCode})");
                return new CloudSyncResult { Success = false, Message = LastError };
            }

            var dto = JsonSerializer.Deserialize<CloudVaultSyncResponse>(res.JsonBody, JsonOptions);
            if (dto is null || !dto.Ok)
            {
                IsOnline = false;
                LastError = "Invalid sync response.";
                return new CloudSyncResult { Success = false, Message = LastError };
            }

            var changedLocally = false;
            var idRemapped = false;
            var restoredEmails = new List<string>();

            // 1. Mark applied upserts with new CloudVersion (and canonical UUID remap if server restored/merged)
            foreach (var applied in dto.AppliedUpserts)
            {
                var lookupId = (applied.ClientId is { } cid && cid != Guid.Empty) ? cid : applied.Id;
                var acc = accounts.FirstOrDefault(a => a.Id == lookupId)
                          ?? (applied.Id != Guid.Empty ? accounts.FirstOrDefault(a => a.Id == applied.Id) : null);
                if (acc is null)
                    continue;

                if (applied.Id != Guid.Empty && acc.Id != applied.Id)
                {
                    accounts.RemoveAll(other => !ReferenceEquals(other, acc) && other.Id == applied.Id);
                    acc.Id = applied.Id;
                    idRemapped = true;
                }

                acc.CloudVersion = applied.Version;
                acc.LastSyncAtUtc = applied.UpdatedAtUtc ?? DateTimeOffset.UtcNow;
                acc.IsDirtyForSync = false;
                changedLocally = true;

                if (applied.Restored && !string.IsNullOrWhiteSpace(acc.Email))
                    restoredEmails.Add(acc.Email);
            }

            if (restoredEmails.Count > 0)
            {
                _logger.Log(
                    "CLOUD",
                    _loc.Get("CloudAccountRestoredLog"),
                    string.Join(", ", restoredEmails));
            }

            // 2. Remove sent tombstones (except ones in conflict)
            var conflictIds = dto.Conflicts
                .Select(c => Guid.TryParse(c.Id, out var g) ? g : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .ToHashSet();

            if (tombstones.Count > 0)
            {
                lock (_tombstoneLock)
                {
                    var currentTombstones = LoadTombstonesUnsafe();
                    var sentIds = tombstones.Select(t => t.Id).Where(id => !conflictIds.Contains(id)).ToHashSet();
                    currentTombstones.RemoveAll(t => sentIds.Contains(t.Id));
                    SaveTombstonesUnsafe(currentTombstones);
                }
            }

            // 3. Apply remote deletions (match by ID or fallback email)
            var deletedCount = 0;
            var deletedEmails = new List<string>();
            foreach (var remDel in dto.RemoteDeletions)
            {
                var matches = accounts.Where(a =>
                    a.Id == remDel.Id ||
                    (!string.IsNullOrWhiteSpace(remDel.Email) &&
                     string.Equals(a.Email, remDel.Email.Trim(), StringComparison.OrdinalIgnoreCase)))
                    .ToList();

                foreach (var m in matches)
                {
                    if (!string.IsNullOrWhiteSpace(m.Email))
                        deletedEmails.Add(m.Email);
                    accounts.Remove(m);
                    deletedCount++;
                    changedLocally = true;
                }
            }

            // 4. Apply remote changes using smart merge
            var downloadedCount = 0;
            var updatedEmails = new List<string>();
            foreach (var remote in dto.RemoteChanges)
            {
                var local = FindMatchingLocalAccount(accounts, remote);
                if (local is not null)
                {
                    MergeRemoteIntoLocal(local, remote);
                    if (!string.IsNullOrWhiteSpace(local.Email))
                        updatedEmails.Add(local.Email);
                    changedLocally = true;
                }
                else
                {
                    accounts.Add(CreateLocalFromCloud(remote));
                    if (!string.IsNullOrWhiteSpace(remote.Email))
                        updatedEmails.Add(remote.Email);
                    downloadedCount++;
                    changedLocally = true;
                }
            }

            // 5. Resolve conflicts using smart merge
            var conflictCount = 0;
            foreach (var conflict in dto.Conflicts)
            {
                if (conflict.ServerRecord is null)
                    continue;

                conflictCount++;
                var local = FindMatchingLocalAccount(accounts, conflict.ServerRecord);
                if (local is not null)
                {
                    MergeRemoteIntoLocal(local, conflict.ServerRecord, markDirtyIfLocalWon: true);
                    changedLocally = true;
                }
            }

            if (changedLocally)
                await _vaultService.SaveAccountsAsync(accounts, ct);

            session.LastSyncCursorUtc = dto.ServerCursor ?? session.LastSyncCursorUtc;
            session.VaultRevision = dto.VaultRevision ?? session.VaultRevision;
            session.LastSyncAtUtc = DateTimeOffset.UtcNow;
            await _cloudAuth.SaveSessionAsync(session, ct);

            IsOnline = true;
            LastError = null;

            var result = new CloudSyncResult
            {
                Success = true,
                UpsertedCount = dto.AppliedUpserts.Count,
                DownloadedCount = dto.RemoteChanges.Count,
                DeletedCount = deletedCount,
                ConflictCount = conflictCount,
                SyncedAtUtc = session.LastSyncAtUtc,
                DeletedEmails = deletedEmails,
                UpdatedEmails = updatedEmails,
                Message = _loc.Format("CloudSyncSuccess", dto.AppliedUpserts.Count, dto.RemoteChanges.Count)
            };

            if (changedLocally && (idRemapped || dto.RemoteChanges.Count > 0 || deletedCount > 0 || conflictCount > 0))
                AccountsUpdated?.Invoke(result);

            if (dto.AppliedUpserts.Count > 0 || dto.RemoteChanges.Count > 0 || deletedCount > 0)
            {
                _logger.Log(
                    "CLOUD",
                    "Bulut senkronizasyonu tamamlandı.",
                    session.UserEmail,
                    $"Gönderilen: {dto.AppliedUpserts.Count} | Alınan: {dto.RemoteChanges.Count} | Silinen: {deletedCount}");
            }

            return result;
        }
        catch (Exception ex)
        {
            IsOnline = false;
            LastError = ex.Message;
            _logger.Log("ERROR", "Bulut senkronizasyonu başarısız.", _cloudAuth.CurrentSession?.UserEmail, ex.Message);
            return new CloudSyncResult { Success = false, Message = ex.Message };
        }
        finally
        {
            IsSyncing = false;
            SyncStatusChanged?.Invoke();
            _syncLock.Release();
        }
    }

    public async Task<CloudSyncResult> PerformInitialSyncAsync(
        AppSettings settings,
        CloudMergeStrategy strategy,
        CancellationToken ct = default)
    {
        _settingsSnapshot = settings;
        if (settings.SyncMode == CloudSyncMode.LocalOnly || !_cloudAuth.HasActiveSession)
            return new CloudSyncResult { Success = false, Message = "Cloud sync is disabled." };

        await _syncLock.WaitAsync(ct);
        IsSyncing = true;
        LastError = null;
        SyncStatusChanged?.Invoke();

        try
        {
            var session = _cloudAuth.CurrentSession ?? await _cloudAuth.LoadSessionAsync(ct);
            if (session is null)
                return new CloudSyncResult { Success = false, Message = "No active cloud session." };

            var res = await _cloudAuth.SendAuthenticatedRequestAsync(HttpMethod.Get, "/api/v1/vault/accounts", null, ct);
            if ((int)res.StatusCode >= 400)
            {
                IsOnline = false;
                LastError = ExtractError(res.JsonBody, $"Initial sync failed (HTTP {(int)res.StatusCode})");
                return new CloudSyncResult { Success = false, Message = LastError };
            }

            var cloudDto = JsonSerializer.Deserialize<CloudVaultAccountsResponse>(res.JsonBody, JsonOptions);
            var cloudAccounts = cloudDto?.Accounts ?? [];
            var localAccounts = (await _vaultService.LoadAccountsAsync(ct)).ToList();

            if (strategy == CloudMergeStrategy.DownloadCloudOnly)
            {
                var nextList = new List<AccountProfile>();
                foreach (var remote in cloudAccounts)
                {
                    var localMatch = FindMatchingLocalAccount(localAccounts, remote);
                    var created = CreateLocalFromCloud(remote);
                    if (localMatch is not null)
                    {
                        // Keep local-only desktop artifacts for matching account
                        created.CapturedCredentialBlobBase64 = localMatch.CapturedCredentialBlobBase64;
                        created.CredentialScopeId = localMatch.CredentialScopeId;
                        created.LastInjectedAtUtc = localMatch.LastInjectedAtUtc;
                        if (localMatch.Status == AccountStatus.Active)
                            created.Status = AccountStatus.Active;
                    }
                    nextList.Add(created);
                }

                await ClearTombstonesInternalAsync();
                await _vaultService.SaveAccountsAsync(nextList, ct);
                session.LastSyncCursorUtc = cloudDto?.ServerCursor;
                session.VaultRevision = cloudDto?.VaultRevision;
                session.LastSyncAtUtc = DateTimeOffset.UtcNow;
                await _cloudAuth.SaveSessionAsync(session, ct);
                IsOnline = true;

                var result = new CloudSyncResult
                {
                    Success = true,
                    DownloadedCount = nextList.Count,
                    SyncedAtUtc = session.LastSyncAtUtc,
                    Message = _loc.Format("CloudSyncSuccess", 0, nextList.Count)
                };
                AccountsUpdated?.Invoke(result);
                return result;
            }

            if (strategy == CloudMergeStrategy.UploadLocalOnly)
            {
                // Delete cloud accounts that are not in local vault
                lock (_tombstoneLock)
                {
                    var tombstones = new List<CloudTombstoneEntry>();
                    foreach (var remote in cloudAccounts)
                    {
                        var match = FindMatchingLocalAccount(localAccounts, remote);
                        if (match is null)
                        {
                            tombstones.Add(new CloudTombstoneEntry
                            {
                                Id = remote.Id,
                                BaseVersion = remote.Version,
                                DeletedAtUtc = DateTimeOffset.UtcNow
                            });
                        }
                        else
                        {
                            match.Id = remote.Id;
                            match.CloudVersion = remote.Version;
                        }
                    }
                    SaveTombstonesUnsafe(tombstones);
                }

                foreach (var acc in localAccounts)
                    acc.IsDirtyForSync = true;

                await _vaultService.SaveAccountsAsync(localAccounts, ct);
                session.LastSyncCursorUtc = null;
                await _cloudAuth.SaveSessionAsync(session, ct);
            }
            else // CloudMergeStrategy.Merge
            {
                foreach (var remote in cloudAccounts)
                {
                    var local = FindMatchingLocalAccount(localAccounts, remote);
                    if (local is not null)
                    {
                        MergeRemoteIntoLocal(local, remote, markDirtyIfLocalWon: true);
                    }
                    else
                    {
                        localAccounts.Add(CreateLocalFromCloud(remote));
                    }
                }

                foreach (var acc in localAccounts.Where(a => a.CloudVersion == 0))
                    acc.IsDirtyForSync = true;

                await _vaultService.SaveAccountsAsync(localAccounts, ct);
                session.LastSyncCursorUtc = cloudDto?.ServerCursor;
                await _cloudAuth.SaveSessionAsync(session, ct);
            }
        }
        catch (Exception ex)
        {
            IsOnline = false;
            LastError = ex.Message;
            return new CloudSyncResult { Success = false, Message = ex.Message };
        }
        finally
        {
            IsSyncing = false;
            SyncStatusChanged?.Invoke();
            _syncLock.Release();
        }

        // Push local changes/tombstones up now
        var syncResult = await SyncNowAsync(settings, ct);
        AccountsUpdated?.Invoke(syncResult);
        return syncResult;
    }

    public async Task<CloudHeartbeatOutcome> HandleHeartbeatAsync(AppSettings settings, CancellationToken ct = default)
    {
        _settingsSnapshot = settings;
        if (settings.SyncMode == CloudSyncMode.LocalOnly || !_cloudAuth.HasActiveSession)
            return new CloudHeartbeatOutcome { Success = false };

        var hadSessionBefore = _cloudAuth.HasActiveSession;
        var outcome = await _cloudAuth.SendHeartbeatAsync(settings, ct);
        if (outcome.RemoteWipe)
        {
            IsOnline = false;
            if (_cloudAuth.HasActiveSession)
            {
                await _cloudAuth.LogoutAsync(clearLocalVault: true, _vaultService, ct);
                await ClearTombstonesAsync(ct);
                var msg = _loc.Get("CloudRemoteWipeMsg");
                LastError = msg;
                SyncStatusChanged?.Invoke();
                RemoteWipeExecuted?.Invoke(msg);
            }
            return outcome;
        }

        if (outcome.Revoked)
        {
            IsOnline = false;
            if (_cloudAuth.HasActiveSession || !hadSessionBefore)
            {
                await _cloudAuth.LogoutAsync(clearLocalVault: false, _vaultService, ct);
                var msg = _loc.Get("CloudSessionRevokedMsg");
                LastError = msg;
                SyncStatusChanged?.Invoke();
                SessionRevokedDetected?.Invoke(msg);
            }
            return outcome;
        }

        IsOnline = outcome.Success;
        if (!outcome.Success && !string.IsNullOrWhiteSpace(outcome.ErrorMessage))
            LastError = outcome.ErrorMessage;
        else if (outcome.Success)
            LastError = null;

        SyncStatusChanged?.Invoke();
        return outcome;
    }

    public Task ClearTombstonesAsync(CancellationToken ct = default)
    {
        lock (_tombstoneLock)
        {
            if (File.Exists(_tombstonesPath))
                File.Delete(_tombstonesPath);
        }
        return Task.CompletedTask;
    }

    private Task ClearTombstonesInternalAsync() => ClearTombstonesAsync();

    /// <summary>
    /// Converts a local AccountProfile into a portable CloudAccountPayload.
    /// NEVER sends CapturedCredentialBlobBase64, CredentialScopeId, LastInjectedAtUtc, or local Active status.
    /// </summary>
    private static CloudAccountPayload ToCloudPayload(AccountProfile account, bool force)
    {
        var portableStatus = account.Status == AccountStatus.Active
            ? nameof(AccountStatus.Standby)
            : account.Status.ToString();

        return new CloudAccountPayload
        {
            Id = account.Id,
            BaseVersion = account.CloudVersion,
            Force = force,
            Email = account.Email,
            Label = account.Label,
            GroupName = account.GroupName,
            TierId = account.TierId,
            TierName = account.TierName,
            PlanKind = account.PlanKind.ToString(),
            IsPaidTierFlag = account.IsPaidTierFlag,
            ProjectId = account.ProjectId,
            Status = portableStatus,
            PriorityTier = account.PriorityTier,
            UseConsumerScopes = account.UseConsumerScopes,
            RequiresValidation = account.RequiresValidation,
            ValidationUrl = account.ValidationUrl,
            AccessToken = string.IsNullOrWhiteSpace(account.AccessToken) ? null : account.AccessToken,
            RefreshToken = string.IsNullOrWhiteSpace(account.RefreshToken) ? null : account.RefreshToken,
            NativeDesktopAccessToken = string.IsNullOrWhiteSpace(account.NativeDesktopAccessToken) ? null : account.NativeDesktopAccessToken,
            NativeDesktopRefreshToken = string.IsNullOrWhiteSpace(account.NativeDesktopRefreshToken) ? null : account.NativeDesktopRefreshToken,
            TokenExpiresAtUtc = account.TokenExpiresAtUtc == DateTimeOffset.MinValue ? null : account.TokenExpiresAtUtc,
            NativeDesktopTokenExpiresAtUtc = account.NativeDesktopTokenExpiresAtUtc,
            LastTokenRefreshAtUtc = account.LastTokenRefreshAtUtc,
            LastSyncAtUtc = account.LastSyncAtUtc,
            Quotas = account.Quotas
        };
    }

    private static AccountProfile CreateLocalFromCloud(CloudAccountPayload remote)
    {
        var acc = new AccountProfile
        {
            Id = remote.Id != Guid.Empty ? remote.Id : Guid.NewGuid(),
            Email = remote.Email,
            Label = string.IsNullOrWhiteSpace(remote.Label) ? remote.Email.Split('@')[0] : remote.Label,
            GroupName = remote.GroupName ?? string.Empty,
            TierId = remote.TierId ?? string.Empty,
            TierName = string.IsNullOrWhiteSpace(remote.TierName) ? "Standard" : remote.TierName,
            IsPaidTierFlag = remote.IsPaidTierFlag,
            ProjectId = remote.ProjectId ?? string.Empty,
            Status = ParsePortableStatus(remote.Status),
            PriorityTier = remote.PriorityTier,
            UseConsumerScopes = remote.UseConsumerScopes,
            RequiresValidation = remote.RequiresValidation,
            ValidationUrl = remote.ValidationUrl,
            AccessToken = remote.AccessToken ?? string.Empty,
            RefreshToken = remote.RefreshToken ?? string.Empty,
            NativeDesktopAccessToken = remote.NativeDesktopAccessToken,
            NativeDesktopRefreshToken = remote.NativeDesktopRefreshToken,
            TokenExpiresAtUtc = remote.TokenExpiresAtUtc ?? DateTimeOffset.MinValue,
            NativeDesktopTokenExpiresAtUtc = remote.NativeDesktopTokenExpiresAtUtc,
            LastTokenRefreshAtUtc = remote.LastTokenRefreshAtUtc,
            LastSyncAtUtc = remote.LastSyncAtUtc,
            CreatedAtUtc = remote.CreatedAtUtc ?? DateTimeOffset.UtcNow,
            CloudVersion = remote.Version,
            LastModifiedAtUtc = remote.UpdatedAtUtc ?? DateTimeOffset.UtcNow,
            IsDirtyForSync = false,
            Quotas = remote.Quotas ?? new AccountQuotaSnapshot()
        };

        QuotaService.RepairCachedSnapshot(acc.Quotas);
        return acc;
    }

    /// <summary>
    /// Smart conflict merge:
    /// - Fresher OAuth / Native tokens ALWAYS win (newer LastTokenRefreshAtUtc / TokenExpiresAtUtc).
    /// - Metadata (Label, GroupName, PriorityTier, etc.) uses newer LastModifiedAtUtc vs remote UpdatedAtUtc.
    /// - Local-only fields (CapturedCredentialBlobBase64, CredentialScopeId, LastInjectedAtUtc) and local Status==Active are NEVER overwritten.
    /// </summary>
    private static void MergeRemoteIntoLocal(
        AccountProfile local,
        CloudAccountPayload remote,
        bool markDirtyIfLocalWon = false)
    {
        var localWonAny = false;

        // Adopt cloud UUID if matched by email across devices
        if (remote.Id != Guid.Empty && local.Id != remote.Id)
            local.Id = remote.Id;

        local.CloudVersion = Math.Max(local.CloudVersion, remote.Version);

        // 1. OAuth Tokens: compare refresh/expiry freshness
        var localOAuthStamp = local.LastTokenRefreshAtUtc ?? local.TokenExpiresAtUtc;
        var remoteOAuthStamp = remote.LastTokenRefreshAtUtc ?? remote.TokenExpiresAtUtc ?? DateTimeOffset.MinValue;
        var remoteHasTokens = !string.IsNullOrWhiteSpace(remote.RefreshToken) || !string.IsNullOrWhiteSpace(remote.AccessToken);
        var localHasTokens = !string.IsNullOrWhiteSpace(local.RefreshToken) || !string.IsNullOrWhiteSpace(local.AccessToken);

        if (remoteHasTokens && (!localHasTokens || remoteOAuthStamp >= localOAuthStamp))
        {
            if (!string.IsNullOrWhiteSpace(remote.AccessToken))
                local.AccessToken = remote.AccessToken;
            if (!string.IsNullOrWhiteSpace(remote.RefreshToken))
                local.RefreshToken = remote.RefreshToken;
            if (remote.TokenExpiresAtUtc.HasValue)
                local.TokenExpiresAtUtc = remote.TokenExpiresAtUtc.Value;
            if (remote.LastTokenRefreshAtUtc.HasValue)
                local.LastTokenRefreshAtUtc = remote.LastTokenRefreshAtUtc;
        }
        else if (localHasTokens && localOAuthStamp > remoteOAuthStamp)
        {
            localWonAny = true;
        }

        // 2. Native Desktop Tokens: compare freshness
        var localNativeStamp = local.NativeDesktopTokenExpiresAtUtc ?? DateTimeOffset.MinValue;
        var remoteNativeStamp = remote.NativeDesktopTokenExpiresAtUtc ?? DateTimeOffset.MinValue;
        var remoteHasNative = !string.IsNullOrWhiteSpace(remote.NativeDesktopRefreshToken);
        var localHasNative = !string.IsNullOrWhiteSpace(local.NativeDesktopRefreshToken);

        if (remoteHasNative && (!localHasNative || remoteNativeStamp >= localNativeStamp))
        {
            local.NativeDesktopRefreshToken = remote.NativeDesktopRefreshToken;
            if (!string.IsNullOrWhiteSpace(remote.NativeDesktopAccessToken))
                local.NativeDesktopAccessToken = remote.NativeDesktopAccessToken;
            if (remote.NativeDesktopTokenExpiresAtUtc.HasValue)
                local.NativeDesktopTokenExpiresAtUtc = remote.NativeDesktopTokenExpiresAtUtc;
        }
        else if (localHasNative && localNativeStamp > remoteNativeStamp)
        {
            localWonAny = true;
        }

        // 3. Metadata: newer LastModifiedAtUtc vs remote UpdatedAtUtc
        var remoteMetaStamp = remote.UpdatedAtUtc ?? remote.LastSyncAtUtc ?? DateTimeOffset.MinValue;
        if (!local.IsDirtyForSync || remoteMetaStamp >= local.LastModifiedAtUtc)
        {
            if (!string.IsNullOrWhiteSpace(remote.Label))
                local.Label = remote.Label;
            local.GroupName = remote.GroupName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(remote.TierId))
                local.TierId = remote.TierId;
            if (!string.IsNullOrWhiteSpace(remote.TierName))
                local.TierName = remote.TierName;
            local.IsPaidTierFlag = remote.IsPaidTierFlag;
            if (!string.IsNullOrWhiteSpace(remote.ProjectId))
                local.ProjectId = remote.ProjectId;
            local.PriorityTier = remote.PriorityTier;
            local.UseConsumerScopes = remote.UseConsumerScopes;
            local.RequiresValidation = remote.RequiresValidation;
            local.ValidationUrl = remote.ValidationUrl;
            local.LastModifiedAtUtc = remoteMetaStamp > local.LastModifiedAtUtc ? remoteMetaStamp : local.LastModifiedAtUtc;
        }
        else
        {
            localWonAny = true;
        }

        // 4. Quotas: newer SyncedAtUtc wins
        var localQuotaStamp = local.Quotas.SyncedAtUtc ?? DateTimeOffset.MinValue;
        var remoteQuotaStamp = remote.Quotas?.SyncedAtUtc ?? DateTimeOffset.MinValue;
        if (remote.Quotas is not null && remoteQuotaStamp >= localQuotaStamp)
        {
            local.Quotas = remote.Quotas;
            QuotaService.RepairCachedSnapshot(local.Quotas);
        }
        else if (local.Quotas.SyncedAtUtc.HasValue && localQuotaStamp > remoteQuotaStamp)
        {
            localWonAny = true;
        }

        // 5. Status: NEVER overwrite local Active status
        if (local.Status != AccountStatus.Active)
            local.Status = ParsePortableStatus(remote.Status);

        if (remote.LastSyncAtUtc.HasValue && (!local.LastSyncAtUtc.HasValue || remote.LastSyncAtUtc > local.LastSyncAtUtc))
            local.LastSyncAtUtc = remote.LastSyncAtUtc;

        local.IsDirtyForSync = markDirtyIfLocalWon && localWonAny;
    }

    private static AccountProfile? FindMatchingLocalAccount(List<AccountProfile> accounts, CloudAccountPayload remote) =>
        accounts.FirstOrDefault(a =>
            (remote.Id != Guid.Empty && a.Id == remote.Id) ||
            (!string.IsNullOrWhiteSpace(remote.Email) &&
             string.Equals(a.Email, remote.Email, StringComparison.OrdinalIgnoreCase)));

    private static AccountStatus ParsePortableStatus(string? rawStatus)
    {
        if (Enum.TryParse<AccountStatus>(rawStatus, ignoreCase: true, out var parsed) &&
            parsed != AccountStatus.Active)
        {
            return parsed;
        }
        return AccountStatus.Standby;
    }

    private List<CloudTombstoneEntry> LoadTombstonesUnsafe()
    {
        try
        {
            if (!File.Exists(_tombstonesPath))
                return [];

            var json = File.ReadAllText(_tombstonesPath);
            return JsonSerializer.Deserialize<List<CloudTombstoneEntry>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private void SaveTombstonesUnsafe(List<CloudTombstoneEntry> list)
    {
        try
        {
            var dir = Path.GetDirectoryName(_tombstonesPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(list, JsonOptions);
            File.WriteAllText(_tombstonesPath, json);
        }
        catch
        {
            // Best-effort tombstone persistence
        }
    }

    private static string ExtractError(string jsonBody, string fallback)
    {
        try
        {
            var err = JsonSerializer.Deserialize<CloudApiErrorResponse>(jsonBody, JsonOptions);
            return string.IsNullOrWhiteSpace(err?.Message) ? fallback : err.Message;
        }
        catch
        {
            return fallback;
        }
    }
}
