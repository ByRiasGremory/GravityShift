using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using AntigravityAccountSwitcher.Core.Constants;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Implements Google OAuth 2.0 PKCE + localhost:51121 callback capture and refresh token import,
/// aligned with OZ-Gravity's OAuthEngine.
/// </summary>
public sealed class OAuthService : IOAuthService
{
    private sealed record PendingSession(
        string State,
        string Label,
        string CodeVerifier,
        bool UseConsumerScopes,
        string? ManualProjectId,
        DateTimeOffset CreatedAtUtc);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly ConcurrentDictionary<string, PendingSession> _pendingSessions = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _refreshLocks = new();
    private readonly IQuotaService _quotaService;
    private readonly IActivityLogService _logger;

    public OAuthService(IQuotaService quotaService, IActivityLogService logger)
    {
        _quotaService = quotaService;
        _logger = logger;
    }

    public OAuthSessionStart StartPkceSession(string label, bool useConsumerScopes, string? manualProjectId = null)
    {
        PruneExpiredSessions();

        var state = Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        var codeVerifier = Base64UrlEncode(RandomNumberGenerator.GetBytes(48));
        var codeChallenge = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));

        var cleanLabel = string.IsNullOrWhiteSpace(label) ? $"Node-{state[..6]}" : label.Trim();
        var projectOverride = string.IsNullOrWhiteSpace(manualProjectId)
            ? (useConsumerScopes ? AntigravityConstants.ConsumerFallbackProjectId : null)
            : manualProjectId.Trim();

        _pendingSessions[state] = new PendingSession(
            state,
            cleanLabel,
            codeVerifier,
            useConsumerScopes,
            projectOverride,
            DateTimeOffset.UtcNow);

        var query = new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = AntigravityConstants.ClientId,
            ["redirect_uri"] = AntigravityConstants.RedirectUri,
            ["scope"] = AntigravityConstants.GetScopeString(useConsumerScopes),
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["state"] = state,
            ["access_type"] = "offline",
            ["prompt"] = "consent select_account"
        };

        var queryString = string.Join("&", query.Select(kvp =>
            $"{Uri.EscapeDataString(kvp.Key)}={Uri.EscapeDataString(kvp.Value)}"));

        var authUrl = $"{AntigravityConstants.AuthorizeUrl}?{queryString}";

        return new OAuthSessionStart(
            state,
            authUrl,
            AntigravityConstants.RedirectUri,
            cleanLabel,
            useConsumerScopes,
            projectOverride);
    }

    public async Task<string> WaitForLoopbackCallbackAsync(string expectedState, CancellationToken ct)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 51121);
        listener.Start();

        using var reg = ct.Register(() =>
        {
            try { listener.Stop(); } catch { /* ignored */ }
        });

        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (SocketException) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }

            using (client)
            using (var stream = client.GetStream())
            using (var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true))
            {
                var requestLine = await reader.ReadLineAsync(ct);
                if (string.IsNullOrWhiteSpace(requestLine))
                    continue;

                // Drain headers
                string? headerLine;
                while (!string.IsNullOrEmpty(headerLine = await reader.ReadLineAsync(ct))) { }

                var parts = requestLine.Split(' ');
                var rawPath = parts.Length >= 2 ? parts[1] : "/";

                if (!rawPath.StartsWith("/callback", StringComparison.OrdinalIgnoreCase))
                {
                    await SendHtmlResponseAsync(stream, 404, "Not Found", "Invalid OAuth callback path.");
                    continue;
                }

                var fullUrl = $"http://127.0.0.1:51121{rawPath}";
                var uri = new Uri(fullUrl);
                var queryParams = HttpUtility.ParseQueryString(uri.Query);
                var error = queryParams["error"];
                var code = queryParams["code"];
                var state = queryParams["state"];

                if (!string.IsNullOrEmpty(error))
                {
                    await SendHtmlResponseAsync(
                        stream,
                        400,
                        "Authorization Denied",
                        $"Google OAuth returned error: {WebUtility.HtmlEncode(error)}");
                    throw new InvalidOperationException($"OAuth authorization failed: {error}");
                }

                if (string.IsNullOrWhiteSpace(code))
                {
                    await SendHtmlResponseAsync(stream, 400, "Missing Code", "Authorization code missing from callback.");
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(expectedState) &&
                    !string.Equals(expectedState, state, StringComparison.Ordinal))
                {
                    await SendHtmlResponseAsync(stream, 400, "State Mismatch", "OAuth state verification failed.");
                    continue;
                }

                await SendHtmlResponseAsync(
                    stream,
                    200,
                    "GravityShift Authorization Complete",
                    "Authentication succeeded. You may close this browser tab and return to the GravityShift Control Deck.");

                return fullUrl;
            }
        }

        throw new OperationCanceledException(ct);
    }

    public async Task<AccountProfile> CompleteOAuthExchangeAsync(
        string callbackUrlOrCode,
        string? expectedState = null,
        string? labelOverride = null,
        string? projectIdOverride = null,
        CancellationToken ct = default)
    {
        PruneExpiredSessions();

        var (code, state) = ExtractCodeAndState(callbackUrlOrCode, expectedState);
        if (string.IsNullOrWhiteSpace(code))
            throw new InvalidOperationException("Authorization code is missing from callback input.");

        PendingSession? pending = null;
        if (!string.IsNullOrWhiteSpace(state) && _pendingSessions.TryRemove(state, out var byState))
        {
            pending = byState;
        }
        else if (_pendingSessions.Count == 1)
        {
            var onlyKey = _pendingSessions.Keys.First();
            _pendingSessions.TryRemove(onlyKey, out pending);
        }

        if (pending is null)
            throw new InvalidOperationException("OAuth session state not found or expired (15m TTL). Start a new OAuth flow.");

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = AntigravityConstants.ClientId,
            ["client_secret"] = AntigravityConstants.ClientSecret,
            ["code"] = code,
            ["redirect_uri"] = AntigravityConstants.RedirectUri,
            ["code_verifier"] = pending.CodeVerifier
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, AntigravityConstants.TokenUrl)
        {
            Content = new FormUrlEncodedContent(form)
        };
        req.Headers.Accept.ParseAdd("application/json");

        using var res = await Http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);

        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var root = doc.RootElement;

        var accessToken = root.TryGetProperty("access_token", out var atEl) ? atEl.GetString() : null;
        if (!res.IsSuccessStatusCode || string.IsNullOrWhiteSpace(accessToken))
        {
            var errDesc = root.TryGetProperty("error_description", out var ed) ? ed.GetString()
                : root.TryGetProperty("error", out var err) ? err.GetString()
                : $"HTTP {(int)res.StatusCode}";
            throw new InvalidOperationException($"OAuth code exchange failed: {errDesc}");
        }

        var refreshToken = root.TryGetProperty("refresh_token", out var rtEl) ? rtEl.GetString() ?? string.Empty : string.Empty;
        var expiresIn = root.TryGetProperty("expires_in", out var expEl) && expEl.TryGetInt32(out var sec) ? sec : 3600;

        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new InvalidOperationException("Google did not return a refresh_token. Ensure consent is accepted.");

        var email = await FetchUserEmailAsync(accessToken, ct)
                    ?? $"node-{Guid.NewGuid().ToString("N")[..8]}@antigravity.local";

        var account = new AccountProfile
        {
            Label = !string.IsNullOrWhiteSpace(labelOverride) ? labelOverride.Trim() : email.Split('@')[0],
            Email = email.Trim().ToLowerInvariant(),
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            TokenExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(expiresIn),
            LastTokenRefreshAtUtc = DateTimeOffset.UtcNow,
            ProjectId = !string.IsNullOrWhiteSpace(projectIdOverride)
                ? projectIdOverride.Trim()
                : pending.ManualProjectId ?? string.Empty,
            UseConsumerScopes = pending.UseConsumerScopes,
            Status = AccountStatus.Standby
        };

        if (!string.IsNullOrWhiteSpace(pending.Label) && !pending.Label.StartsWith("Node-", StringComparison.Ordinal))
            account.Label = pending.Label;

        _logger.Log("TOKEN", "Google OAuth ile hesap eklendi ve token alındı.", account.Email, $"Geçerlilik: {expiresIn / 60} dk");

        try
        {
            await _quotaService.DiscoverProjectAndPlanAsync(account, accessToken, ct);
        }
        catch (Exception ex)
        {
            account.LastError = ex.Message;
            _logger.Log("ERROR", "Proje/Plan bilgisi alınamadı.", account.Email, ex.Message);
        }

        try
        {
            await _quotaService.SyncAccountQuotasAsync(account, ct);
        }
        catch (Exception ex)
        {
            account.LastError ??= ex.Message;
            _logger.Log("ERROR", "İlk kota senkronizasyonu başarısız.", account.Email, ex.Message);
        }

        return account;
    }

    public async Task<AccountProfile> ImportWithRefreshTokenAsync(
        string label,
        string refreshToken,
        string? manualProjectId = null,
        bool useConsumerScopes = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new ArgumentException("Refresh token cannot be empty.", nameof(refreshToken));

        var cleanRt = refreshToken.Trim();
        var (accessToken, newRefreshToken, expiresInSec) = await ExchangeRefreshTokenAsync(cleanRt, ct);

        var email = await FetchUserEmailAsync(accessToken, ct)
                    ?? $"imported-{Guid.NewGuid().ToString("N")[..6]}@antigravity.local";

        var cleanLabel = string.IsNullOrWhiteSpace(label) ? email.Split('@')[0] : label.Trim();

        var account = new AccountProfile
        {
            Label = cleanLabel,
            Email = email.Trim().ToLowerInvariant(),
            AccessToken = accessToken,
            RefreshToken = string.IsNullOrWhiteSpace(newRefreshToken) ? cleanRt : newRefreshToken,
            TokenExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(expiresInSec),
            LastTokenRefreshAtUtc = DateTimeOffset.UtcNow,
            ProjectId = manualProjectId?.Trim() ?? string.Empty,
            UseConsumerScopes = useConsumerScopes,
            Status = AccountStatus.Standby
        };

        _logger.Log("TOKEN", "Refresh Token doğrulandı ve hesap eklendi.", account.Email, $"Geçerlilik: {expiresInSec / 60} dk");

        try
        {
            await _quotaService.DiscoverProjectAndPlanAsync(account, accessToken, ct);
        }
        catch (Exception ex)
        {
            account.LastError = ex.Message;
            _logger.Log("ERROR", "Proje/Plan bilgisi alınamadı.", account.Email, ex.Message);
        }

        try
        {
            await _quotaService.SyncAccountQuotasAsync(account, ct);
        }
        catch (Exception ex)
        {
            account.LastError ??= ex.Message;
            _logger.Log("ERROR", "İlk kota senkronizasyonu başarısız.", account.Email, ex.Message);
        }

        return account;
    }

    public Task<string> EnsureValidAccessTokenAsync(AccountProfile account, CancellationToken ct = default) =>
        RefreshInternalAsync(account, forceRefresh: false, ct);

    public Task<string> ForceRefreshTokenAsync(AccountProfile account, CancellationToken ct = default) =>
        RefreshInternalAsync(account, forceRefresh: true, ct);

    private async Task<string> RefreshInternalAsync(AccountProfile account, bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh &&
            !string.IsNullOrWhiteSpace(account.AccessToken) &&
            account.TokenExpiresAtUtc - DateTimeOffset.UtcNow > TimeSpan.FromMinutes(20))
        {
            return account.AccessToken;
        }

        if (string.IsNullOrWhiteSpace(account.RefreshToken))
        {
            account.Status = AccountStatus.Expired;
            account.HealthCategory = AccountHealthCategory.AuthRejected;
            account.LastError = "Refresh token eksik — Yeniden Giriş (Re-Auth) gerekiyor.";
            _logger.Log("ERROR", "Refresh token bulunamadığı için oturum yenilenemedi.", account.Email);
            throw new InvalidOperationException($"Account \"{account.Label}\" has no refresh token.");
        }

        // Native-only imported profiles carry a Desktop App client (884354919052) refresh token that cannot be
        // exchanged with GravityShift's client ID (1071006060591) — never falsely mark them AuthError.
        if (!string.IsNullOrWhiteSpace(account.NativeDesktopRefreshToken) &&
            string.Equals(account.RefreshToken, account.NativeDesktopRefreshToken, StringComparison.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(account.AccessToken) &&
                account.TokenExpiresAtUtc > DateTimeOffset.UtcNow.AddMinutes(1))
            {
                return account.AccessToken;
            }
            throw new InvalidOperationException("Yerel masaüstü oturumu yalnızca Antigravity tarafından yenilenebilir — tam kontrol için 'Yeniden Giriş (Re-Auth)' yapın.");
        }

        var gate = _refreshLocks.GetOrAdd(account.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (!forceRefresh &&
                !string.IsNullOrWhiteSpace(account.AccessToken) &&
                account.TokenExpiresAtUtc - DateTimeOffset.UtcNow > TimeSpan.FromMinutes(20))
            {
                return account.AccessToken;
            }

            var (accessToken, rotatedRt, expiresInSec) = await ExchangeRefreshTokenAsync(account.RefreshToken, ct);
            account.AccessToken = accessToken;
            account.TokenExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(expiresInSec);
            account.LastTokenRefreshAtUtc = DateTimeOffset.UtcNow;
            if (!string.IsNullOrWhiteSpace(rotatedRt))
                account.RefreshToken = rotatedRt;

            if (account.Status is AccountStatus.AuthError or AccountStatus.Expired)
                account.Status = AccountStatus.Standby;

            if (account.HealthCategory is AccountHealthCategory.AuthRejected or AccountHealthCategory.NetworkTransient)
                account.HealthCategory = account.RequiresValidation ? AccountHealthCategory.ValidationRequired : AccountHealthCategory.Healthy;

            account.LastError = null;
            _logger.Log(
                "TOKEN",
                "Token canlı tutuldu ve başarıyla yenilendi.",
                account.Email,
                $"Yeni geçerlilik: {expiresInSec / 60} dk");
            return accessToken;
        }
        catch (HttpRequestException ex)
        {
            // Transient network failure — never falsely mark a healthy account as dead
            account.HealthCategory = AccountHealthCategory.NetworkTransient;
            account.LastError = $"Geçici ağ hatası: {ex.Message}";
            _logger.Log("ERROR", "Token yenileme sırasında geçici ağ hatası.", account.Email, ex.Message);
            throw;
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            account.HealthCategory = AccountHealthCategory.NetworkTransient;
            account.LastError = "Token yenileme zaman aşımına uğradı (geçici ağ hatası).";
            _logger.Log("ERROR", "Token yenileme zaman aşımı.", account.Email, ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            var msgLower = ex.Message.ToLowerInvariant();
            var isPermanentAuthFailure =
                msgLower.Contains("invalid_grant") ||
                msgLower.Contains("revoked") ||
                msgLower.Contains("expired") ||
                msgLower.Contains("unauthorized_client") ||
                msgLower.Contains("invalid_client") ||
                msgLower.Contains("http_400") ||
                msgLower.Contains("http_401") ||
                msgLower.Contains("deleted");

            if (isPermanentAuthFailure)
            {
                account.Status = AccountStatus.AuthError;
                account.HealthCategory = AccountHealthCategory.AuthRejected;
                account.AccessToken = string.Empty;
                account.TokenExpiresAtUtc = DateTimeOffset.MinValue;
            }
            else
            {
                account.HealthCategory = AccountHealthCategory.NetworkTransient;
            }

            account.LastError = ex.Message;
            _logger.Log("ERROR", isPermanentAuthFailure ? "Hesap oturumu öldü / iptal edildi (Re-Auth gerekli)." : "Token yenileme başarısız oldu.", account.Email, ex.Message);
            throw;
        }
        finally
        {
            gate.Release();
        }
    }

    public static void LaunchBrowser(string url)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = url,
            UseShellExecute = true
        });
    }

    public static async Task<string?> InspectAccessTokenClientIdAsync(string accessToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
            return null;

        try
        {
            var url = $"https://oauth2.googleapis.com/tokeninfo?access_token={Uri.EscapeDataString(accessToken)}";
            using var res = await Http.GetAsync(url, ct);
            if (!res.IsSuccessStatusCode)
                return null;

            var json = await res.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("azp", out var azpEl) && azpEl.ValueKind == JsonValueKind.String)
                return azpEl.GetString();

            if (doc.RootElement.TryGetProperty("aud", out var audEl) && audEl.ValueKind == JsonValueKind.String)
                return audEl.GetString();
        }
        catch
        {
            // Non-fatal inspection helper
        }

        return null;
    }

    /// <summary>
    /// Verifies whether the Google OAuth access_token includes the Antigravity desktop 'aicode' scope.
    /// Returns true on transient network errors so offline environments are not false-blocked.
    /// </summary>
    public static async Task<bool> InspectAccessTokenHasAiCodeScopeAsync(string? accessToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
            return false;

        try
        {
            using var res = await Http.GetAsync(
                $"https://oauth2.googleapis.com/tokeninfo?access_token={Uri.EscapeDataString(accessToken)}",
                ct);
            if (!res.IsSuccessStatusCode)
                return true;

            var json = await res.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("scope", out var scopeEl) && scopeEl.ValueKind == JsonValueKind.String)
            {
                var scopes = scopeEl.GetString() ?? string.Empty;
                return scopes.Contains("googleapis.com/auth/aicode", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch
        {
            return true;
        }

        return true;
    }

    private static async Task<(string AccessToken, string? RefreshToken, int ExpiresInSec)> ExchangeRefreshTokenAsync(
        string refreshToken,
        CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = AntigravityConstants.ClientId,
            ["client_secret"] = AntigravityConstants.ClientSecret,
            ["refresh_token"] = refreshToken
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, AntigravityConstants.TokenUrl)
        {
            Content = new FormUrlEncodedContent(form)
        };
        req.Headers.Accept.ParseAdd("application/json");

        using var res = await Http.SendAsync(req, ct);
        var raw = await res.Content.ReadAsStringAsync(ct);

        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw);
        var root = doc.RootElement;

        var accessToken = root.TryGetProperty("access_token", out var atEl) ? atEl.GetString() : null;
        if (!res.IsSuccessStatusCode || string.IsNullOrWhiteSpace(accessToken))
        {
            var err = root.TryGetProperty("error", out var eEl) ? eEl.GetString() : $"http_{(int)res.StatusCode}";
            var desc = root.TryGetProperty("error_description", out var dEl) ? dEl.GetString() : err;
            throw new InvalidOperationException($"OAuth refresh failed ({err}): {desc}");
        }

        var rotatedRt = root.TryGetProperty("refresh_token", out var rtEl) ? rtEl.GetString() : null;
        var expiresIn = root.TryGetProperty("expires_in", out var expEl) && expEl.TryGetInt32(out var sec) ? sec : 3600;
        return (accessToken, rotatedRt, expiresIn);
    }

    private static async Task<string?> FetchUserEmailAsync(string accessToken, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, AntigravityConstants.UserInfoUrl);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Accept.ParseAdd("application/json");

        using var res = await Http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
            return null;

        var json = await res.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("email", out var emailEl) ? emailEl.GetString() : null;
    }

    private static (string Code, string? State) ExtractCodeAndState(string input, string? explicitState)
    {
        var trimmed = input.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("code=", StringComparison.Ordinal))
        {
            var urlText = trimmed.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? trimmed
                : $"http://127.0.0.1:51121/callback?{trimmed.TrimStart('?')}";

            if (Uri.TryCreate(urlText, UriKind.Absolute, out var uri))
            {
                var q = HttpUtility.ParseQueryString(uri.Query);
                return (q["code"] ?? string.Empty, explicitState ?? q["state"]);
            }
        }

        return (trimmed, explicitState);
    }

    private static async Task SendHtmlResponseAsync(NetworkStream stream, int statusCode, string title, string message)
    {
        var statusText = statusCode == 200 ? "OK" : "Bad Request";
        var html = $$"""
            <!DOCTYPE html>
            <html>
            <head>
              <meta charset="utf-8" />
              <title>{{title}}</title>
              <style>
                body { background:#0B0F19; color:#F8FAFC; font-family:'Segoe UI',sans-serif; display:flex; align-items:center; justify-content:center; height:100vh; margin:0; }
                .card { background:#111827; border:1px solid #263554; border-radius:16px; padding:36px 42px; max-width:460px; text-align:center; box-shadow:0 20px 50px rgba(0,0,0,0.5); }
                h1 { font-size:20px; color:#00F0FF; margin:0 0 12px 0; }
                p { font-size:14px; color:#94A3B8; line-height:1.5; margin:0 0 18px 0; }
                .badge { display:inline-block; padding:4px 10px; border-radius:999px; background:rgba(139,92,246,0.2); border:1px solid #8B5CF6; color:#C4B5FD; font-size:11px; letter-spacing:0.08em; }
              </style>
            </head>
            <body>
              <div class="card">
                <div class="badge">HBY SOFTWARE // GRAVITYSHIFT</div>
                <h1 style="margin-top:16px;">{{title}}</h1>
                <p>{{message}}</p>
              </div>
            </body>
            </html>
            """;

        var bodyBytes = Encoding.UTF8.GetBytes(html);
        var headers = $"HTTP/1.1 {statusCode} {statusText}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(headers);

        await stream.WriteAsync(headerBytes);
        await stream.WriteAsync(bodyBytes);
        await stream.FlushAsync();
    }

    private void PruneExpiredSessions()
    {
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-15);
        foreach (var kvp in _pendingSessions)
        {
            if (kvp.Value.CreatedAtUtc < cutoff)
                _pendingSessions.TryRemove(kvp.Key, out _);
        }
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}
