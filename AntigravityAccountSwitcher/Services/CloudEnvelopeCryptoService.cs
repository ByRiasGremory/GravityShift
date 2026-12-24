using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Implements RSA-OAEP-SHA256 + AES-256-GCM transport envelope encryption/decryption
/// matching GravityShiftCloud TransportEnvelopeService.php and ApiEnvelopeFilter.php 1:1.
/// </summary>
public sealed class CloudEnvelopeCryptoService : ICloudEnvelopeCryptoService
{
    private sealed record CachedHandshake(CloudHandshakeResponse Handshake, DateTimeOffset CachedAtUtc);

    private static readonly TimeSpan HandshakeCacheTtl = TimeSpan.FromMinutes(5);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly ConcurrentDictionary<string, CachedHandshake> _handshakeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _handshakeLock = new(1, 1);

    public string ValidateAndNormalizeBaseUrl(string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("Cloud server URL cannot be empty.");

        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("Cloud server URL is not a valid absolute URI.");

        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("Cloud server URL cannot contain embedded credentials.");

        var isLoopbackHost =
            string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(uri.Host, "::1", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(uri.Host, "[::1]", StringComparison.OrdinalIgnoreCase);

        if (isLoopbackHost)
        {
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Localhost cloud server URL must use http:// or https://.");
            }
        }
        else if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Remote GravityShift Cloud servers MUST use https://.");
        }

        var builder = new UriBuilder(uri)
        {
            Path = uri.AbsolutePath.TrimEnd('/'),
            Query = string.Empty,
            Fragment = string.Empty
        };

        return builder.Uri.ToString().TrimEnd('/');
    }

    public async Task<CloudConnectionTestResult> TestConnectionAsync(string baseUrl, CancellationToken ct = default)
    {
        try
        {
            var normalized = ValidateAndNormalizeBaseUrl(baseUrl);
            var sw = Stopwatch.StartNew();

            using var healthRes = await Http.GetAsync($"{normalized}/api/v1/health", ct);
            var healthJson = await healthRes.Content.ReadAsStringAsync(ct);
            var health = JsonSerializer.Deserialize<CloudHealthResponse>(healthJson, JsonOptions);

            if (!healthRes.IsSuccessStatusCode || health is null || !health.Ok)
            {
                return new CloudConnectionTestResult
                {
                    Success = false,
                    Message = $"Health check failed (HTTP {(int)healthRes.StatusCode})."
                };
            }

            var handshake = await GetHandshakeAsync(normalized, forceRefresh: true, ct);
            sw.Stop();

            return new CloudConnectionTestResult
            {
                Success = true,
                Message = $"OK ({health.Version ?? "1.0.0"} • {handshake.Algorithm})",
                ServerVersion = health.Version ?? "1.0.0",
                Algorithm = handshake.Algorithm,
                LatencyMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1)
            };
        }
        catch (Exception ex)
        {
            return new CloudConnectionTestResult
            {
                Success = false,
                Message = ex.Message
            };
        }
    }

    public async Task<CloudHandshakeResponse> GetHandshakeAsync(string baseUrl, bool forceRefresh = false, CancellationToken ct = default)
    {
        var normalized = ValidateAndNormalizeBaseUrl(baseUrl);

        if (!forceRefresh &&
            _handshakeCache.TryGetValue(normalized, out var cached) &&
            DateTimeOffset.UtcNow - cached.CachedAtUtc < HandshakeCacheTtl)
        {
            return cached.Handshake;
        }

        await _handshakeLock.WaitAsync(ct);
        try
        {
            if (!forceRefresh &&
                _handshakeCache.TryGetValue(normalized, out cached) &&
                DateTimeOffset.UtcNow - cached.CachedAtUtc < HandshakeCacheTtl)
            {
                return cached.Handshake;
            }

            using var res = await Http.GetAsync($"{normalized}/api/v1/handshake", ct);
            var body = await res.Content.ReadAsStringAsync(ct);

            if (!res.IsSuccessStatusCode)
                throw new InvalidOperationException($"Handshake failed (HTTP {(int)res.StatusCode}).");

            var handshake = JsonSerializer.Deserialize<CloudHandshakeResponse>(body, JsonOptions);
            if (handshake is null || !handshake.Ok || string.IsNullOrWhiteSpace(handshake.PublicKeyPem))
                throw new InvalidOperationException("Handshake response did not contain a valid RSA public key.");

            // Validate PEM early
            using var rsa = RSA.Create();
            rsa.ImportFromPem(handshake.PublicKeyPem);

            _handshakeCache[normalized] = new CachedHandshake(handshake, DateTimeOffset.UtcNow);
            return handshake;
        }
        finally
        {
            _handshakeLock.Release();
        }
    }

    public async Task<EnvelopedHttpResult> SendEncryptedRequestAsync(
        string baseUrl,
        HttpMethod method,
        string relativePath,
        object? payload = null,
        string? bearerToken = null,
        CancellationToken ct = default)
    {
        var normalized = ValidateAndNormalizeBaseUrl(baseUrl);
        var path = relativePath.StartsWith('/') ? relativePath : "/" + relativePath;
        var plaintextJson = payload is null
            ? "{}"
            : JsonSerializer.Serialize(payload, JsonOptions);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var forceRefresh = attempt > 0;
            var handshake = await GetHandshakeAsync(normalized, forceRefresh, ct);

            var aesKey = RandomNumberGenerator.GetBytes(32);
            try
            {
                var requestId = Guid.NewGuid().ToString("N"); // 32 hex chars matching ^[A-Za-z0-9_-]{12,128}$
                var envelopeJson = EncryptEnvelope(handshake.PublicKeyPem, aesKey, requestId, plaintextJson);

                using var req = new HttpRequestMessage(method, $"{normalized}{path}");
                req.Headers.TryAddWithoutValidation("X-GS-Encrypted", "1");

                if (!string.IsNullOrWhiteSpace(bearerToken))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

                if (method == HttpMethod.Get || method == HttpMethod.Delete)
                {
                    var b64Envelope = Convert.ToBase64String(Encoding.UTF8.GetBytes(envelopeJson));
                    req.Headers.TryAddWithoutValidation("X-GS-Envelope", b64Envelope);
                }
                else
                {
                    req.Content = new StringContent(envelopeJson, Encoding.UTF8, "application/json");
                }

                using var res = await Http.SendAsync(req, ct);
                var rawBody = await res.Content.ReadAsStringAsync(ct);

                var isEncryptedResponse =
                    res.Headers.TryGetValues("X-GS-Encrypted", out var encValues) &&
                    encValues.Any(v => string.Equals(v.Trim(), "1", StringComparison.Ordinal));

                var finalJson = isEncryptedResponse
                    ? DecryptResponseEnvelope(rawBody, aesKey, requestId)
                    : rawBody;

                if (attempt == 0 && res.StatusCode == HttpStatusCode.BadRequest && !isEncryptedResponse)
                {
                    try
                    {
                        var err = JsonSerializer.Deserialize<CloudApiErrorResponse>(finalJson, JsonOptions);
                        if (string.Equals(err?.Error, "invalid_encrypted_envelope", StringComparison.OrdinalIgnoreCase))
                        {
                            _handshakeCache.TryRemove(normalized, out _);
                            continue;
                        }
                    }
                    catch { /* return original 400 body */ }
                }

                return new EnvelopedHttpResult(res.StatusCode, finalJson, isEncryptedResponse);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(aesKey);
            }
        }

        throw new InvalidOperationException("Failed to send encrypted transport envelope after retry.");
    }

    private static string EncryptEnvelope(string publicKeyPem, byte[] aesKey, string requestId, string plaintextJson)
    {
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var plainBytes = Encoding.UTF8.GetBytes(plaintextJson);
        var cipherBytes = new byte[plainBytes.Length];
        var aadBytes = Encoding.UTF8.GetBytes($"{ts}:{requestId}");

        using (var aesGcm = new AesGcm(aesKey, 16))
        {
            aesGcm.Encrypt(nonce, plainBytes, cipherBytes, tag, aadBytes);
        }

        byte[] encryptedAesKey;
        using (var rsa = RSA.Create())
        {
            rsa.ImportFromPem(publicKeyPem);
            encryptedAesKey = rsa.Encrypt(aesKey, RSAEncryptionPadding.OaepSHA256);
        }

        var envelope = new TransportEnvelopeRequest
        {
            EncryptedKey = Convert.ToBase64String(encryptedAesKey),
            Nonce = Convert.ToBase64String(nonce),
            Tag = Convert.ToBase64String(tag),
            Timestamp = ts,
            RequestId = requestId,
            Ciphertext = Convert.ToBase64String(cipherBytes)
        };

        return JsonSerializer.Serialize(envelope, JsonOptions);
    }

    private static string DecryptResponseEnvelope(string rawBody, byte[] aesKey, string expectedRequestId)
    {
        var env = JsonSerializer.Deserialize<TransportEnvelopeResponse>(rawBody, JsonOptions)
            ?? throw new CryptographicException("Encrypted response envelope is empty or invalid.");

        if (!string.Equals(env.RequestId, expectedRequestId, StringComparison.Ordinal))
            throw new CryptographicException("Encrypted response request_id mismatch.");

        var nonce = Convert.FromBase64String(env.Nonce);
        var tag = Convert.FromBase64String(env.Tag);
        var ciphertext = Convert.FromBase64String(env.Ciphertext);

        if (nonce.Length != 12 || tag.Length != 16)
            throw new CryptographicException("Invalid AES-GCM nonce or tag length in response.");

        var aadBytes = Encoding.UTF8.GetBytes($"resp:{env.RequestId}:{env.Timestamp}");
        var plainBytes = new byte[ciphertext.Length];

        using var aesGcm = new AesGcm(aesKey, 16);
        aesGcm.Decrypt(nonce, ciphertext, tag, plainBytes, aadBytes);

        return Encoding.UTF8.GetString(plainBytes);
    }
}
