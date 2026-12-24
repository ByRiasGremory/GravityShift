using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Portable password-encrypted backup and restore service using PBKDF2-SHA256 (600,000 iterations)
/// and AES-256-GCM authenticated encryption (.gsbackup format).
/// </summary>
public sealed class EncryptedBackupService : IEncryptedBackupService
{
    private const string ExpectedFormat = "gravityshift-encrypted-backup";
    private const int CurrentVersion = 1;
    private const string ExpectedKdf = "PBKDF2-SHA256";
    private const string ExpectedCipher = "AES-256-GCM";
    private const int DefaultIterations = 600_000;
    private const int MinAcceptedIterations = 100_000;
    private const int MaxAcceptedIterations = 5_000_000;
    private const int SaltLengthBytes = 32;
    private const int NonceLengthBytes = 12;
    private const int TagLengthBytes = 16;
    private const int KeyLengthBytes = 32;
    private const int MinPasswordLength = 8;

    private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("gravityshift-encrypted-backup:v1");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IActivityLogService _logger;

    public EncryptedBackupService(IActivityLogService logger)
    {
        _logger = logger;
    }

    public async Task ExportEncryptedBackupAsync(
        string filePath,
        string password,
        IReadOnlyList<AccountProfile> accounts,
        AppSettings settings,
        bool includeSettings = true,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Backup file path is required.", nameof(filePath));

        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
            throw new ArgumentException($"Password must be at least {MinPasswordLength} characters.", nameof(password));

        var now = DateTimeOffset.UtcNow;
        var payload = new BackupPayload
        {
            Accounts = accounts.ToList(),
            Settings = includeSettings ? settings : null,
            ExportedAtUtc = now
        };

        byte[] salt = RandomNumberGenerator.GetBytes(SaltLengthBytes);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceLengthBytes);
        byte[] tag = new byte[TagLengthBytes];
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt, DefaultIterations, HashAlgorithmName.SHA256, KeyLengthBytes);
        byte[] plainBytes = JsonSerializer.SerializeToUtf8Bytes(payload, CompactJsonOptions);
        byte[] cipherBytes = new byte[plainBytes.Length];

        try
        {
            using var aesGcm = new AesGcm(key, TagLengthBytes);
            aesGcm.Encrypt(nonce, plainBytes, cipherBytes, tag, AssociatedData);

            var envelope = new EncryptedBackupEnvelope
            {
                Format = ExpectedFormat,
                Version = CurrentVersion,
                Kdf = ExpectedKdf,
                Iterations = DefaultIterations,
                Cipher = ExpectedCipher,
                CreatedAtUtc = now,
                AppVersion = "1.0.0",
                AccountCount = payload.Accounts.Count,
                IncludesSettings = includeSettings,
                SaltBase64 = Convert.ToBase64String(salt),
                NonceBase64 = Convert.ToBase64String(nonce),
                TagBase64 = Convert.ToBase64String(tag),
                CiphertextBase64 = Convert.ToBase64String(cipherBytes)
            };

            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var envelopeJson = JsonSerializer.Serialize(envelope, JsonOptions);
            var tempPath = filePath + ".tmp";
            await File.WriteAllTextAsync(tempPath, envelopeJson, Encoding.UTF8, ct);
            File.Move(tempPath, filePath, overwrite: true);

            _logger.Log(
                "BACKUP",
                "Şifreli yedek oluşturuldu.",
                null,
                $"Hesap: {payload.Accounts.Count} | Ayarlar: {(includeSettings ? "Dahil" : "Hariç")} | AES-256-GCM");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    public async Task<EncryptedBackupEnvelope> InspectBackupMetadataAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new FileNotFoundException("Backup file was not found.", filePath);

        var raw = await File.ReadAllTextAsync(filePath, Encoding.UTF8, ct);
        EncryptedBackupEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<EncryptedBackupEnvelope>(raw, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Backup file is not a valid GravityShift encrypted backup.", ex);
        }

        ValidateEnvelope(envelope);
        return envelope!;
    }

    public async Task<BackupPayload> ImportEncryptedBackupAsync(string filePath, string password, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("Password is required.", nameof(password));

        var envelope = await InspectBackupMetadataAsync(filePath, ct);

        byte[] salt;
        byte[] nonce;
        byte[] tag;
        byte[] cipherBytes;
        try
        {
            salt = Convert.FromBase64String(envelope.SaltBase64);
            nonce = Convert.FromBase64String(envelope.NonceBase64);
            tag = Convert.FromBase64String(envelope.TagBase64);
            cipherBytes = Convert.FromBase64String(envelope.CiphertextBase64);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("Backup cryptographic fields are corrupted.", ex);
        }

        if (salt.Length < 16 || nonce.Length != NonceLengthBytes || tag.Length != TagLengthBytes)
            throw new InvalidDataException("Backup cryptographic parameters are invalid.");

        byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt, envelope.Iterations, HashAlgorithmName.SHA256, KeyLengthBytes);
        byte[] plainBytes = new byte[cipherBytes.Length];

        try
        {
            using var aesGcm = new AesGcm(key, TagLengthBytes);
            aesGcm.Decrypt(nonce, cipherBytes, tag, plainBytes, AssociatedData);

            var payload = JsonSerializer.Deserialize<BackupPayload>(plainBytes, CompactJsonOptions)
                ?? throw new InvalidDataException("Decrypted backup payload is empty or invalid.");

            payload.Accounts ??= [];
            _logger.Log(
                "BACKUP",
                "Şifreli yedek başarıyla çözüldü.",
                null,
                $"Hesap: {payload.Accounts.Count} | Ayarlar: {(payload.Settings is not null ? "Dahil" : "Hariç")}");

            return payload;
        }
        catch (AuthenticationTagMismatchException ex)
        {
            _logger.Log("ERROR", "Şifreli yedek geri yükleme başarısız (hatalı parola veya bozuk dosya).");
            throw new CryptographicException("Invalid password or corrupted backup file.", ex);
        }
        catch (CryptographicException ex)
        {
            _logger.Log("ERROR", "Şifreli yedek çözülemedi.");
            throw new CryptographicException("Invalid password or corrupted backup file.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    private static void ValidateEnvelope(EncryptedBackupEnvelope? envelope)
    {
        if (envelope is null ||
            !string.Equals(envelope.Format, ExpectedFormat, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Selected file is not a valid GravityShift encrypted backup (.gsbackup).");
        }

        if (envelope.Version != CurrentVersion)
            throw new InvalidDataException($"Unsupported backup format version: {envelope.Version}.");

        if (!string.Equals(envelope.Kdf, ExpectedKdf, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(envelope.Cipher, ExpectedCipher, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Unsupported backup encryption algorithm.");
        }

        if (envelope.Iterations is < MinAcceptedIterations or > MaxAcceptedIterations)
            throw new InvalidDataException("Backup KDF iteration count is outside allowed bounds.");

        if (string.IsNullOrWhiteSpace(envelope.SaltBase64) ||
            string.IsNullOrWhiteSpace(envelope.NonceBase64) ||
            string.IsNullOrWhiteSpace(envelope.TagBase64) ||
            string.IsNullOrWhiteSpace(envelope.CiphertextBase64))
        {
            throw new InvalidDataException("Backup file is missing required encrypted data.");
        }
    }
}
