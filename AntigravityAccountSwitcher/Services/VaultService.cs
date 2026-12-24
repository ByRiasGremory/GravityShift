using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Windows DPAPI-encrypted local account vault and settings store (%LOCALAPPDATA%\GravityShift).
/// </summary>
public sealed class VaultService : IVaultService
{
    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("HBY-GravityShift-Vault-Entropy-2026-v1");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly string _rootDir;
    private readonly string _vaultFilePath;
    private readonly string _settingsFilePath;

    public VaultService()
    {
        _rootDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GravityShift");
        Directory.CreateDirectory(_rootDir);

        _vaultFilePath = Path.Combine(_rootDir, "vault.dat");
        _settingsFilePath = Path.Combine(_rootDir, "settings.json");
    }

    public async Task<IReadOnlyList<AccountProfile>> LoadAccountsAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            var list = await LoadAccountsUnsafeAsync(ct);
            var removedDemo = list.RemoveAll(a =>
                a.IsDemoPreview ||
                a.Email.EndsWith("@hby-lab.dev", StringComparison.OrdinalIgnoreCase));

            if (removedDemo > 0)
                await SaveAccountsUnsafeAsync(list, ct);

            foreach (var acc in list)
                QuotaService.RepairCachedSnapshot(acc.Quotas);

            return list;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAccountsAsync(IEnumerable<AccountProfile> accounts, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            await SaveAccountsUnsafeAsync(accounts.ToList(), ct);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task UpsertAccountAsync(AccountProfile account, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            var list = await LoadAccountsUnsafeAsync(ct);
            var existingIdx = list.FindIndex(a =>
                a.Id == account.Id ||
                (!string.IsNullOrWhiteSpace(account.Email) &&
                 string.Equals(a.Email, account.Email, StringComparison.OrdinalIgnoreCase)));

            if (existingIdx >= 0)
            {
                account.Id = list[existingIdx].Id;
                list[existingIdx] = account;
            }
            else
            {
                list.Add(account);
            }

            await SaveAccountsUnsafeAsync(list, ct);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task DeleteAccountAsync(Guid accountId, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            var list = await LoadAccountsUnsafeAsync(ct);
            list.RemoveAll(a => a.Id == accountId);
            await SaveAccountsUnsafeAsync(list, ct);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<AppSettings> LoadSettingsAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                var defaults = new AppSettings
                {
                    Language = SystemAppearanceDetector.DetectSystemLanguageCode(),
                    Theme = SystemAppearanceDetector.DetectSystemTheme()
                };
                AntigravityPathDetector.NormalizeAndHealPaths(defaults);
                var json = JsonSerializer.Serialize(defaults, JsonOptions);
                await File.WriteAllTextAsync(_settingsFilePath, json, ct);
                return defaults;
            }

            var raw = await File.ReadAllTextAsync(_settingsFilePath, ct);
            var settings = JsonSerializer.Deserialize<AppSettings>(raw, JsonOptions) ?? new AppSettings();
            if (AntigravityPathDetector.NormalizeAndHealPaths(settings))
            {
                var healedJson = JsonSerializer.Serialize(settings, JsonOptions);
                await File.WriteAllTextAsync(_settingsFilePath, healedJson, ct);
            }
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(_rootDir);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            await File.WriteAllTextAsync(_settingsFilePath, json, ct);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public string? TryReadLiveAntigravityUsername(string appDataPath)
    {
        try
        {
            var storagePath = Path.Combine(appDataPath, "app_storage.json");
            if (!File.Exists(storagePath))
                return null;

            using var doc = JsonDocument.Parse(File.ReadAllText(storagePath));
            if (doc.RootElement.TryGetProperty("agy.onboarding.lastLoginUsername", out var prop) &&
                prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString();
            }
        }
        catch
        {
            // Read-only inspection; fail gracefully if file is locked or missing
        }

        return null;
    }

    private async Task<List<AccountProfile>> LoadAccountsUnsafeAsync(CancellationToken ct)
    {
        if (!File.Exists(_vaultFilePath))
            return [];

        var encrypted = await File.ReadAllBytesAsync(_vaultFilePath, ct);
        if (encrypted.Length == 0)
            return [];

        try
        {
            var plainBytes = ProtectedData.Unprotect(encrypted, DpapiEntropy, DataProtectionScope.CurrentUser);
            var json = Encoding.UTF8.GetString(plainBytes);
            return JsonSerializer.Deserialize<List<AccountProfile>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private async Task SaveAccountsUnsafeAsync(List<AccountProfile> accounts, CancellationToken ct)
    {
        Directory.CreateDirectory(_rootDir);
        var json = JsonSerializer.Serialize(accounts, JsonOptions);
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var encrypted = ProtectedData.Protect(plainBytes, DpapiEntropy, DataProtectionScope.CurrentUser);

        var tempPath = _vaultFilePath + ".tmp";
        await File.WriteAllBytesAsync(tempPath, encrypted, ct);
        File.Move(tempPath, _vaultFilePath, overwrite: true);
    }
}
