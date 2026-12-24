using System.Text;
using System.Text.Json;
using AntigravityAccountSwitcher.Core.Models;
using Microsoft.Data.Sqlite;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Manages safe, transactional read/write access to VS Code-based Antigravity IDE's globalStorage\state.vscdb.
/// Uses pure C# protobuf wire encoding/decoding (zero external protobuf dependencies) and explicit
/// SQLite WAL truncation + pool clearing so no file locks remain after injection.
/// </summary>
public sealed class AntigravityIdeStateDbService
{
    public const string KeyUssOAuthToken = "antigravityUnifiedStateSync.oauthToken";
    public const string KeyUssUserStatus = "antigravityUnifiedStateSync.userStatus";
    public const string KeyAgentManagerInitState = "jetskiStateSync.agentManagerInitState";
    public const string KeyAuthStatus = "antigravityAuthStatus";
    public const string KeyOnboarding = "antigravityOnboarding";
    public const string SentinelOAuthKey = "oauthTokenInfoSentinelKey";

    /// <summary>
    /// Strictly read-only extraction of the active account email from ItemTable['antigravityAuthStatus'].
    /// Never throws; returns null if the DB is absent, locked, or has no email.
    /// </summary>
    public string? TryReadActiveIdeEmail(string? stateDbPath)
    {
        if (string.IsNullOrWhiteSpace(stateDbPath) || !File.Exists(stateDbPath))
            return null;

        try
        {
            var connStr = new SqliteConnectionStringBuilder
            {
                DataSource = stateDbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();

            using var conn = new SqliteConnection(connStr);
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM ItemTable WHERE key = @key LIMIT 1;";
            cmd.Parameters.AddWithValue("@key", KeyAuthStatus);

            var raw = cmd.ExecuteScalar();
            var json = ReadScalarAsString(raw);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("email", out var emailEl) &&
                emailEl.ValueKind == JsonValueKind.String)
            {
                var email = emailEl.GetString()?.Trim();
                return string.IsNullOrWhiteSpace(email) ? null : email;
            }
        }
        catch
        {
            // Strictly non-throwing read-only inspection
        }

        return null;
    }

    /// <summary>
    /// Verifies that the target state.vscdb file exists and contains the expected VS Code ItemTable schema.
    /// </summary>
    public bool ValidateItemTableSchema(string? stateDbPath)
    {
        if (string.IsNullOrWhiteSpace(stateDbPath) || !File.Exists(stateDbPath))
            return false;

        try
        {
            var connStr = new SqliteConnectionStringBuilder
            {
                DataSource = stateDbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();

            using var conn = new SqliteConnection(connStr);
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'ItemTable' LIMIT 1;";
            var result = cmd.ExecuteScalar() as string;
            return string.Equals(result, "ItemTable", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Creates a valid VS Code ItemTable SQLite database for Dry-Run sandbox testing when Antigravity IDE is not installed.
    /// </summary>
    public async Task EnsureSandboxStateDbExistsAsync(string stateDbPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDbPath);
        ct.ThrowIfCancellationRequested();

        var dir = Path.GetDirectoryName(stateDbPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var connStr = new SqliteConnectionStringBuilder
        {
            DataSource = stateDbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();

        SqliteConnection? conn = null;
        try
        {
            conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct);

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE IF NOT EXISTS ItemTable (key TEXT UNIQUE ON CONFLICT REPLACE, value BLOB);";
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            if (conn is not null)
            {
                try { await conn.CloseAsync(); } catch { /* ignore */ }
                try { SqliteConnection.ClearPool(conn); } catch { /* ignore */ }
                await conn.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// Atomically injects OAuth credentials and session metadata into Antigravity IDE's state.vscdb
    /// within a single BEGIN IMMEDIATE transaction, followed by WAL truncation and connection pool cleanup.
    /// </summary>
    public async Task InjectAccountToStateDbAsync(
        string stateDbPath,
        AccountProfile account,
        string effectiveAccessToken,
        string effectiveRefreshToken,
        DateTimeOffset effectiveExpiryUtc,
        bool isAccountChanged,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDbPath);
        ArgumentNullException.ThrowIfNull(account);
        ct.ThrowIfCancellationRequested();

        if (!File.Exists(stateDbPath))
            throw new FileNotFoundException($"Antigravity IDE state.vscdb not found: {stateDbPath}", stateDbPath);

        if (string.IsNullOrWhiteSpace(effectiveAccessToken))
            throw new InvalidOperationException("Cannot inject an empty access token into Antigravity IDE state.vscdb.");

        var oauthTokenInfoBytes = ProtobufWireHelper.BuildOAuthTokenInfoBytes(
            effectiveAccessToken,
            effectiveRefreshToken ?? string.Empty,
            effectiveExpiryUtc);

        var ussTopicBase64 = ProtobufWireHelper.BuildUssOAuthTopicBase64(oauthTokenInfoBytes);

        var displayName = string.IsNullOrWhiteSpace(account.Label)
            ? (account.Email.Contains('@') ? account.Email.Split('@')[0] : account.Email)
            : account.Label.Trim();

        var authStatusJson = JsonSerializer.Serialize(new
        {
            name = displayName,
            email = account.Email.Trim(),
            apiKey = effectiveAccessToken
        });

        var connStr = new SqliteConnectionStringBuilder
        {
            DataSource = stateDbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
            DefaultTimeout = 10
        }.ToString();

        SqliteConnection? conn = null;
        try
        {
            conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct);

            var inTx = false;
            try
            {
                await ExecuteNonQueryAsync(conn, "BEGIN IMMEDIATE;", ct);
                inTx = true;

                // 1. Write USS OAuth topic wrapper
                await UpsertItemAsync(conn, KeyUssOAuthToken, ussTopicBase64, ct);

                // 2. Patch jetskiStateSync.agentManagerInitState Field #6 if present (preserving all other fields)
                var existingInitStateBase64 = await TryReadItemAsync(conn, KeyAgentManagerInitState, ct);
                if (!string.IsNullOrWhiteSpace(existingInitStateBase64))
                {
                    var trimmed = existingInitStateBase64.Trim();
                    byte[] existingBytes;
                    try
                    {
                        existingBytes = Convert.FromBase64String(trimmed);
                    }
                    catch (FormatException)
                    {
                        existingBytes = [];
                    }

                    if (existingBytes.Length > 0)
                    {
                        var patchedBytes = ProtobufWireHelper.PatchAgentManagerInitStateField6(
                            existingBytes,
                            oauthTokenInfoBytes);
                        await UpsertItemAsync(
                            conn,
                            KeyAgentManagerInitState,
                            Convert.ToBase64String(patchedBytes),
                            ct);
                    }
                }

                // 3. Write antigravityAuthStatus JSON
                await UpsertItemAsync(conn, KeyAuthStatus, authStatusJson, ct);

                // 4. Ensure onboarding flag is marked complete
                await UpsertItemAsync(conn, KeyOnboarding, "true", ct);

                // 5. Clear stale cached userStatus when switching to a different account
                if (isAccountChanged)
                {
                    using var delCmd = conn.CreateCommand();
                    delCmd.CommandText = "DELETE FROM ItemTable WHERE key = @key;";
                    delCmd.Parameters.AddWithValue("@key", KeyUssUserStatus);
                    await delCmd.ExecuteNonQueryAsync(ct);
                }

                await ExecuteNonQueryAsync(conn, "COMMIT;", ct);
                inTx = false;
            }
            catch
            {
                if (inTx)
                {
                    try { await ExecuteNonQueryAsync(conn, "ROLLBACK;", CancellationToken.None); }
                    catch { /* preserve original exception */ }
                }
                throw;
            }

            // 6. Flush & truncate WAL so all changes are consolidated into state.vscdb before IDE relaunch
            try
            {
                await ExecuteNonQueryAsync(conn, "PRAGMA wal_checkpoint(TRUNCATE);", ct);
            }
            catch
            {
                // Non-fatal if DB is in DELETE journal mode
            }
        }
        finally
        {
            if (conn is not null)
            {
                try { await conn.CloseAsync(); } catch { /* ignore */ }
                try { SqliteConnection.ClearPool(conn); } catch { /* ignore */ }
                await conn.DisposeAsync();
            }
        }
    }

    private static async Task ExecuteNonQueryAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task UpsertItemAsync(SqliteConnection conn, string key, string value, CancellationToken ct)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO ItemTable (key, value) VALUES (@key, @val);";
        cmd.Parameters.AddWithValue("@key", key);
        cmd.Parameters.AddWithValue("@val", value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<string?> TryReadItemAsync(SqliteConnection conn, string key, CancellationToken ct)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM ItemTable WHERE key = @key LIMIT 1;";
        cmd.Parameters.AddWithValue("@key", key);
        var raw = await cmd.ExecuteScalarAsync(ct);
        return ReadScalarAsString(raw);
    }

    private static string? ReadScalarAsString(object? raw) => raw switch
    {
        null or DBNull => null,
        string s => s,
        byte[] b => Encoding.UTF8.GetString(b),
        _ => raw.ToString()
    };

    /// <summary>
    /// Minimal, zero-dependency Protobuf wire-format helper for Antigravity IDE OAuthTokenInfo,
    /// UnifiedStateSync TopicWrapper, and AgentManagerInitState field #6 patching.
    /// </summary>
    public static class ProtobufWireHelper
    {
        private const int WireTypeVarint = 0;
        private const int WireTypeFixed64 = 1;
        private const int WireTypeLengthDelimited = 2;
        private const int WireTypeStartGroup = 3;
        private const int WireTypeEndGroup = 4;
        private const int WireTypeFixed32 = 5;

        /// <summary>
        /// Encodes OAuthTokenInfo:
        ///   field 1 (string): access_token
        ///   field 2 (string): "Bearer"
        ///   field 3 (string): refresh_token
        ///   field 4 (Timestamp): { field 1 (int64 varint): unixSeconds }
        /// </summary>
        public static byte[] BuildOAuthTokenInfoBytes(
            string accessToken,
            string refreshToken,
            DateTimeOffset expiryUtc)
        {
            using var tsStream = new MemoryStream();
            var unixSeconds = Math.Max(0L, expiryUtc.ToUniversalTime().ToUnixTimeSeconds());
            WriteTag(tsStream, 1, WireTypeVarint);
            WriteVarint(tsStream, (ulong)unixSeconds);

            using var ms = new MemoryStream();
            if (!string.IsNullOrEmpty(accessToken))
                WriteString(ms, 1, accessToken);
            WriteString(ms, 2, "Bearer");
            if (!string.IsNullOrEmpty(refreshToken))
                WriteString(ms, 3, refreshToken);
            WriteLengthDelimited(ms, 4, tsStream.ToArray());
            return ms.ToArray();
        }

        /// <summary>
        /// Encodes UnifiedStateSync TopicWrapper:
        ///   field 1 (Entry): {
        ///       field 1 (string): "oauthTokenInfoSentinelKey",
        ///       field 2 (ValueBox): { field 1 (string): Base64(OAuthTokenInfo) }
        ///   }
        /// Returns Base64(TopicWrapper).
        /// </summary>
        public static string BuildUssOAuthTopicBase64(byte[] oauthTokenInfoBytes)
        {
            using var valueBox = new MemoryStream();
            WriteString(valueBox, 1, Convert.ToBase64String(oauthTokenInfoBytes));

            using var entry = new MemoryStream();
            WriteString(entry, 1, SentinelOAuthKey);
            WriteLengthDelimited(entry, 2, valueBox.ToArray());

            using var wrapper = new MemoryStream();
            WriteLengthDelimited(wrapper, 1, entry.ToArray());

            return Convert.ToBase64String(wrapper.ToArray());
        }

        /// <summary>
        /// Strips any existing Field #6 entries from a serialized AgentManagerInitState message
        /// while preserving all other fields byte-for-byte, then appends the new Field #6 (OAuthTokenInfo).
        /// </summary>
        public static byte[] PatchAgentManagerInitStateField6(
            byte[] existingBytes,
            byte[] newOAuthTokenInfoBytes)
        {
            using var output = new MemoryStream(existingBytes.Length + newOAuthTokenInfoBytes.Length + 16);
            var span = existingBytes.AsSpan();
            var offset = 0;

            while (offset < span.Length)
            {
                var fieldStart = offset;
                if (!TryReadVarint(span, ref offset, out var tag))
                    break;

                var fieldNumber = (int)(tag >> 3);
                var wireType = (int)(tag & 0x7);

                if (fieldNumber <= 0)
                    break;

                if (!TrySkipFieldValue(span, wireType, ref offset))
                    break;

                if (fieldNumber != 6)
                    output.Write(span.Slice(fieldStart, offset - fieldStart));
            }

            WriteLengthDelimited(output, 6, newOAuthTokenInfoBytes);
            return output.ToArray();
        }

        public static void WriteTag(Stream stream, int fieldNumber, int wireType)
        {
            var tag = ((ulong)(uint)fieldNumber << 3) | (uint)(wireType & 0x7);
            WriteVarint(stream, tag);
        }

        public static void WriteVarint(Stream stream, ulong value)
        {
            while (value >= 0x80)
            {
                stream.WriteByte((byte)((value & 0x7F) | 0x80));
                value >>= 7;
            }
            stream.WriteByte((byte)value);
        }

        public static void WriteLengthDelimited(Stream stream, int fieldNumber, ReadOnlySpan<byte> payload)
        {
            WriteTag(stream, fieldNumber, WireTypeLengthDelimited);
            WriteVarint(stream, (ulong)payload.Length);
            stream.Write(payload);
        }

        public static void WriteString(Stream stream, int fieldNumber, string value)
        {
            var utf8 = Encoding.UTF8.GetBytes(value);
            WriteLengthDelimited(stream, fieldNumber, utf8);
        }

        public static bool TryReadVarint(ReadOnlySpan<byte> data, ref int offset, out ulong value)
        {
            value = 0;
            var shift = 0;

            while (offset < data.Length && shift < 64)
            {
                var b = data[offset++];
                value |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                    return true;
                shift += 7;
            }

            return false;
        }

        private static bool TrySkipFieldValue(ReadOnlySpan<byte> data, int wireType, ref int offset)
        {
            switch (wireType)
            {
                case WireTypeVarint:
                    return TryReadVarint(data, ref offset, out _);

                case WireTypeFixed64:
                    if (offset + 8 > data.Length)
                        return false;
                    offset += 8;
                    return true;

                case WireTypeLengthDelimited:
                    if (!TryReadVarint(data, ref offset, out var len))
                        return false;
                    if (len > (ulong)(data.Length - offset))
                        return false;
                    offset += (int)len;
                    return true;

                case WireTypeStartGroup:
                    // Deprecated protobuf group wire type: skip until matching end-group tag
                    var depth = 1;
                    while (depth > 0 && offset < data.Length)
                    {
                        if (!TryReadVarint(data, ref offset, out var innerTag))
                            return false;
                        var innerWire = (int)(innerTag & 0x7);
                        if (innerWire == WireTypeStartGroup)
                            depth++;
                        else if (innerWire == WireTypeEndGroup)
                            depth--;
                        else if (!TrySkipFieldValue(data, innerWire, ref offset))
                            return false;
                    }
                    return depth == 0;

                case WireTypeEndGroup:
                    return true;

                case WireTypeFixed32:
                    if (offset + 4 > data.Length)
                        return false;
                    offset += 4;
                    return true;

                default:
                    return false;
            }
        }
    }
}
