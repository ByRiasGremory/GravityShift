namespace AntigravityAccountSwitcher.Core.Models;

/// <summary>
/// Outer unencrypted JSON envelope for portable password-encrypted GravityShift backups (.gsbackup).
/// Contains only non-sensitive metadata and cryptographic parameters required for PBKDF2-SHA256 + AES-256-GCM decryption.
/// </summary>
public sealed class EncryptedBackupEnvelope
{
    public string Format { get; set; } = "gravityshift-encrypted-backup";
    public int Version { get; set; } = 1;
    public string Kdf { get; set; } = "PBKDF2-SHA256";
    public int Iterations { get; set; } = 600_000;
    public string Cipher { get; set; } = "AES-256-GCM";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string AppVersion { get; set; } = "1.0.0";
    public int AccountCount { get; set; }
    public bool IncludesSettings { get; set; }
    public string SaltBase64 { get; set; } = string.Empty;
    public string NonceBase64 { get; set; } = string.Empty;
    public string TagBase64 { get; set; } = string.Empty;
    public string CiphertextBase64 { get; set; } = string.Empty;
}

/// <summary>
/// Decrypted inner payload inside an encrypted GravityShift backup.
/// </summary>
public sealed class BackupPayload
{
    public List<AccountProfile> Accounts { get; set; } = [];
    public AppSettings? Settings { get; set; }
    public DateTimeOffset ExportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public enum BackupRestoreMode
{
    MergeAccounts,
    ReplaceAll
}

public sealed record BackupRestoreResult(
    int TotalAccountsAfter,
    int AddedCount,
    int UpdatedCount,
    bool SettingsRestored,
    DateTimeOffset BackupCreatedAtUtc);
