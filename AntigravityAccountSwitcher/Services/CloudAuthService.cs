using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Manages GravityShift Cloud authentication, DPAPI-encrypted session persistence (%LOCALAPPDATA%\GravityShift\cloud_session.dat),
/// automatic single-flight JWT access token refresh, and device/notification API calls.
/// </summary>
public sealed class CloudAuthService : ICloudAuthService
{
    private static readonly byte[] SessionEntropy = Encoding.UTF8.GetBytes("HBY-GravityShift-CloudSession-Entropy-2026-v1");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly ICloudEnvelopeCryptoService _crypto;
    private readonly IDeviceTelemetryService _telemetry;
    private readonly IActivityLogService _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly string _sessionFilePath;
    private readonly string _tombstonesPath;

    private CloudSessionState? _currentSession;
    private int _consecutiveRefreshConflicts;

    public event Action<CloudSessionState?>? SessionChanged;
    public event Action<string>? SessionInvalidated;
    public event Action<string>? RemoteWipeDetected;

    public CloudSessionState? CurrentSession => _currentSession;
    public bool HasActiveSession => _currentSession is not null && !string.IsNullOrWhiteSpace(_currentSession.RefreshToken);

    public CloudAuthService(
        ICloudEnvelopeCryptoService crypto,
        IDeviceTelemetryService telemetry,
        IActivityLogService logger)
    {
        _crypto = crypto;
        _telemetry = telemetry;
        _logger = logger;

        var rootDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GravityShift");
        Directory.CreateDirectory(rootDir);

        _sessionFilePath = Path.Combine(rootDir, "cloud_session.dat");
        _tombstonesPath = Path.Combine(rootDir, "cloud_tombstones.json");
    }

    public async Task<CloudSessionState?> LoadSessionAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            if (!File.Exists(_sessionFilePath))
            {
                _currentSession = null;
                return null;
            }

            var encrypted = await File.ReadAllBytesAsync(_sessionFilePath, ct);
            if (encrypted.Length == 0)
            {
                _currentSession = null;
                return null;
            }

            var plainBytes = ProtectedData.Unprotect(encrypted, SessionEntropy, DataProtectionScope.CurrentUser);
            var json = Encoding.UTF8.GetString(plainBytes);
            _currentSession = JsonSerializer.Deserialize<CloudSessionState>(json, JsonOptions);
            return _currentSession;
        }
        catch
        {
            _currentSession = null;
            return null;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveSessionAsync(CloudSessionState session, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            var dir = Path.GetDirectoryName(_sessionFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var plainBytes = JsonSerializer.SerializeToUtf8Bytes(session, JsonOptions);
            var encrypted = ProtectedData.Protect(plainBytes, SessionEntropy, DataProtectionScope.CurrentUser);
            var tmp = _sessionFilePath + ".tmp";
            await File.WriteAllBytesAsync(tmp, encrypted, ct);
            File.Move(tmp, _sessionFilePath, overwrite: true);

            _currentSession = session;
        }
        finally
        {
            _ioLock.Release();
        }

        SessionChanged?.Invoke(session);
    }

    private async Task ClearSessionFileAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            _currentSession = null;
            if (File.Exists(_sessionFilePath))
                File.Delete(_sessionFilePath);
        }
        catch
        {
            _currentSession = null;
        }
        finally
        {
            _ioLock.Release();
        }

        SessionChanged?.Invoke(null);
    }

    public Task<CloudConnectionTestResult> TestConnectionAsync(string baseUrl, CancellationToken ct = default) =>
        _crypto.TestConnectionAsync(baseUrl, ct);

    public async Task<CloudAuthOperationResult> RegisterAsync(
        string baseUrl,
        string email,
        string password,
        string? displayName,
        CancellationToken ct = default)
    {
        try
        {
            var normalizedUrl = _crypto.ValidateAndNormalizeBaseUrl(baseUrl);
            var req = new CloudRegisterRequest
            {
                Email = email.Trim(),
                Password = password,
                DisplayName = string.IsNullOrWhiteSpace(displayName)
                    ? email.Trim().Split('@')[0]
                    : displayName.Trim()
            };

            var res = await _crypto.SendEncryptedRequestAsync(normalizedUrl, HttpMethod.Post, "/api/v1/auth/register", req, null, ct);
            if ((int)res.StatusCode >= 400)
                return ParseErrorResult(res.JsonBody);

            var dto = JsonSerializer.Deserialize<CloudRegisterResponse>(res.JsonBody, JsonOptions);
            return new CloudAuthOperationResult
            {
                Success = dto?.Ok == true,
                RequiresVerification = dto?.RequiresVerification ?? true,
                Email = dto?.Email ?? email.Trim(),
                Message = dto?.Message ?? "Verification code sent."
            };
        }
        catch (Exception ex)
        {
            return new CloudAuthOperationResult { Success = false, Message = ex.Message };
        }
    }

    public async Task<CloudAuthOperationResult> VerifyEmailAsync(
        string baseUrl,
        string email,
        string code,
        AppSettings settings,
        CancellationToken ct = default)
    {
        try
        {
            var normalizedUrl = _crypto.ValidateAndNormalizeBaseUrl(baseUrl);
            var telemetry = _telemetry.BuildTelemetryPayload(settings);
            var req = new CloudVerifyEmailRequest
            {
                Email = email.Trim(),
                Code = code.Trim(),
                DeviceName = telemetry.DeviceName,
                OsVersion = telemetry.OsVersion,
                CpuSummary = telemetry.CpuSummary,
                RamGb = telemetry.RamGb,
                AppVersion = telemetry.AppVersion,
                MachineFingerprintHash = telemetry.MachineFingerprintHash
            };

            var res = await _crypto.SendEncryptedRequestAsync(normalizedUrl, HttpMethod.Post, "/api/v1/auth/verify-email", req, null, ct);
            if ((int)res.StatusCode >= 400)
                return ParseErrorResult(res.JsonBody);

            return await HandleAuthSessionResponseAsync(normalizedUrl, res.JsonBody, settings, ct);
        }
        catch (Exception ex)
        {
            return new CloudAuthOperationResult { Success = false, Message = ex.Message };
        }
    }

    public async Task<CloudAuthOperationResult> ResendVerificationAsync(string baseUrl, string email, CancellationToken ct = default)
    {
        try
        {
            var normalizedUrl = _crypto.ValidateAndNormalizeBaseUrl(baseUrl);
            var req = new CloudResendVerificationRequest { Email = email.Trim() };
            var res = await _crypto.SendEncryptedRequestAsync(normalizedUrl, HttpMethod.Post, "/api/v1/auth/resend-verification", req, null, ct);
            if ((int)res.StatusCode >= 400)
                return ParseErrorResult(res.JsonBody);

            var dto = JsonSerializer.Deserialize<CloudMessageResponse>(res.JsonBody, JsonOptions);
            return new CloudAuthOperationResult
            {
                Success = dto?.Ok == true,
                Message = dto?.Message ?? "Verification code resent."
            };
        }
        catch (Exception ex)
        {
            return new CloudAuthOperationResult { Success = false, Message = ex.Message };
        }
    }

    public async Task<CloudAuthOperationResult> LoginAsync(
        string baseUrl,
        string email,
        string password,
        AppSettings settings,
        CancellationToken ct = default)
    {
        try
        {
            var normalizedUrl = _crypto.ValidateAndNormalizeBaseUrl(baseUrl);
            var telemetry = _telemetry.BuildTelemetryPayload(settings);
            var req = new CloudLoginRequest
            {
                Email = email.Trim(),
                Password = password,
                DeviceName = telemetry.DeviceName,
                OsVersion = telemetry.OsVersion,
                CpuSummary = telemetry.CpuSummary,
                RamGb = telemetry.RamGb,
                AppVersion = telemetry.AppVersion,
                MachineFingerprintHash = telemetry.MachineFingerprintHash
            };

            var res = await _crypto.SendEncryptedRequestAsync(normalizedUrl, HttpMethod.Post, "/api/v1/auth/login", req, null, ct);
            if ((int)res.StatusCode >= 400)
                return ParseErrorResult(res.JsonBody);

            return await HandleAuthSessionResponseAsync(normalizedUrl, res.JsonBody, settings, ct);
        }
        catch (Exception ex)
        {
            return new CloudAuthOperationResult { Success = false, Message = ex.Message };
        }
    }

    public async Task<CloudAuthOperationResult> ExchangeWebCodeAsync(
        string baseUrl,
        string code,
        AppSettings settings,
        CancellationToken ct = default)
    {
        try
        {
            var normalizedUrl = _crypto.ValidateAndNormalizeBaseUrl(baseUrl);
            var telemetry = _telemetry.BuildTelemetryPayload(settings);
            var req = new CloudExchangeWebCodeRequest
            {
                Code = code.Trim(),
                DeviceName = telemetry.DeviceName,
                OsVersion = telemetry.OsVersion,
                CpuSummary = telemetry.CpuSummary,
                RamGb = telemetry.RamGb,
                AppVersion = telemetry.AppVersion,
                MachineFingerprintHash = telemetry.MachineFingerprintHash
            };

            var res = await _crypto.SendEncryptedRequestAsync(normalizedUrl, HttpMethod.Post, "/api/v1/auth/exchange-web-code", req, null, ct);
            if ((int)res.StatusCode >= 400)
                return ParseErrorResult(res.JsonBody);

            return await HandleAuthSessionResponseAsync(normalizedUrl, res.JsonBody, settings, ct);
        }
        catch (Exception ex)
        {
            return new CloudAuthOperationResult { Success = false, Message = ex.Message };
        }
    }

    public CloudOAuthSessionStart StartOAuthPkceSession(string baseUrl, AppSettings settings)
    {
        const string redirectUri = "http://127.0.0.1:51122/cloud-callback";
        const string clientId = "gravityshift-desktop";

        var normalizedUrl = _crypto.ValidateAndNormalizeBaseUrl(baseUrl);
        var state = Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        var codeVerifier = Base64UrlEncode(RandomNumberGenerator.GetBytes(48));
        var codeChallenge = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
        var telemetry = _telemetry.BuildTelemetryPayload(settings);

        var query = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["redirect_uri"] = redirectUri,
            ["device_name"] = telemetry.DeviceName,
            ["os_version"] = telemetry.OsVersion,
            ["cpu_summary"] = telemetry.CpuSummary,
            ["ram_gb"] = telemetry.RamGb.ToString(CultureInfo.InvariantCulture)
        };

        var queryString = string.Join("&", query.Select(kvp =>
            $"{Uri.EscapeDataString(kvp.Key)}={Uri.EscapeDataString(kvp.Value)}"));

        var authUrl = $"{normalizedUrl}/oauth/authorize?{queryString}";
        return new CloudOAuthSessionStart(state, codeVerifier, codeChallenge, authUrl, redirectUri, normalizedUrl);
    }

    public async Task<string> WaitForCloudLoopbackCallbackAsync(string expectedState, CancellationToken ct = default)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 51122);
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

                string? headerLine;
                while (!string.IsNullOrEmpty(headerLine = await reader.ReadLineAsync(ct))) { }

                var parts = requestLine.Split(' ');
                var rawPath = parts.Length >= 2 ? parts[1] : "/";

                if (!rawPath.StartsWith("/cloud-callback", StringComparison.OrdinalIgnoreCase))
                {
                    await SendHtmlResponseAsync(stream, 404, "Not Found", "Invalid GravityShift Cloud OAuth callback path.", isSuccess: false);
                    continue;
                }

                var fullUrl = $"http://127.0.0.1:51122{rawPath}";
                var uri = new Uri(fullUrl);
                var queryParams = HttpUtility.ParseQueryString(uri.Query);
                var error = queryParams["error"];
                var errorDesc = queryParams["error_description"];
                var code = queryParams["code"];
                var state = queryParams["state"];

                if (!string.IsNullOrEmpty(error))
                {
                    var safeMsg = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(errorDesc) ? error : errorDesc);
                    await SendHtmlResponseAsync(
                        stream,
                        400,
                        "Authorization Denied",
                        $"GravityShift Cloud authorization failed: {safeMsg}",
                        isSuccess: false);
                    throw new InvalidOperationException($"Cloud OAuth failed: {errorDesc ?? error}");
                }

                if (string.IsNullOrWhiteSpace(code))
                {
                    await SendHtmlResponseAsync(
                        stream,
                        400,
                        "Missing Authorization Code",
                        "Authorization code is missing from the callback request.",
                        isSuccess: false);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(expectedState) &&
                    !string.Equals(expectedState, state, StringComparison.Ordinal))
                {
                    await SendHtmlResponseAsync(
                        stream,
                        400,
                        "State Verification Failed",
                        "OAuth state mismatch. Please start the connection again from GravityShift Desktop.",
                        isSuccess: false);
                    continue;
                }

                await SendHtmlResponseAsync(
                    stream,
                    200,
                    "GravityShift Cloud Connected",
                    "This PC has been authorized. You can close this browser tab and return to GravityShift Desktop.",
                    isSuccess: true);

                return code.Trim();
            }
        }

        throw new OperationCanceledException(ct);
    }

    public async Task<CloudAuthOperationResult> CompleteOAuthPkceExchangeAsync(
        string baseUrl,
        string code,
        string codeVerifier,
        AppSettings settings,
        CancellationToken ct = default)
    {
        try
        {
            var normalizedUrl = _crypto.ValidateAndNormalizeBaseUrl(baseUrl);
            var telemetry = _telemetry.BuildTelemetryPayload(settings);
            var req = new CloudOAuthExchangeRequest
            {
                ClientId = "gravityshift-desktop",
                Code = code.Trim(),
                CodeVerifier = codeVerifier,
                RedirectUri = "http://127.0.0.1:51122/cloud-callback",
                DeviceName = telemetry.DeviceName,
                OsVersion = telemetry.OsVersion,
                CpuSummary = telemetry.CpuSummary,
                RamGb = telemetry.RamGb,
                AppVersion = telemetry.AppVersion,
                MachineFingerprintHash = telemetry.MachineFingerprintHash
            };

            var res = await _crypto.SendEncryptedRequestAsync(normalizedUrl, HttpMethod.Post, "/api/v1/auth/oauth-exchange", req, null, ct);
            if ((int)res.StatusCode >= 400)
                return ParseErrorResult(res.JsonBody);

            return await HandleAuthSessionResponseAsync(normalizedUrl, res.JsonBody, settings, ct);
        }
        catch (Exception ex)
        {
            return new CloudAuthOperationResult { Success = false, Message = ex.Message };
        }
    }

    public async Task<CloudAuthOperationResult> ForgotPasswordAsync(string baseUrl, string email, CancellationToken ct = default)
    {
        try
        {
            var normalizedUrl = _crypto.ValidateAndNormalizeBaseUrl(baseUrl);
            var req = new CloudForgotPasswordRequest { Email = email.Trim() };
            var res = await _crypto.SendEncryptedRequestAsync(normalizedUrl, HttpMethod.Post, "/api/v1/auth/forgot-password", req, null, ct);
            if ((int)res.StatusCode >= 400)
                return ParseErrorResult(res.JsonBody);

            var dto = JsonSerializer.Deserialize<CloudMessageResponse>(res.JsonBody, JsonOptions);
            return new CloudAuthOperationResult
            {
                Success = dto?.Ok == true,
                Message = dto?.Message ?? "Reset code sent."
            };
        }
        catch (Exception ex)
        {
            return new CloudAuthOperationResult { Success = false, Message = ex.Message };
        }
    }

    public async Task<CloudAuthOperationResult> ResetPasswordAsync(
        string baseUrl,
        string email,
        string code,
        string newPassword,
        CancellationToken ct = default)
    {
        try
        {
            var normalizedUrl = _crypto.ValidateAndNormalizeBaseUrl(baseUrl);
            var req = new CloudResetPasswordRequest
            {
                Email = email.Trim(),
                Code = code.Trim(),
                NewPassword = newPassword
            };

            var res = await _crypto.SendEncryptedRequestAsync(normalizedUrl, HttpMethod.Post, "/api/v1/auth/reset-password", req, null, ct);
            if ((int)res.StatusCode >= 400)
                return ParseErrorResult(res.JsonBody);

            var dto = JsonSerializer.Deserialize<CloudMessageResponse>(res.JsonBody, JsonOptions);
            return new CloudAuthOperationResult
            {
                Success = dto?.Ok == true,
                Message = dto?.Message ?? "Password updated."
            };
        }
        catch (Exception ex)
        {
            return new CloudAuthOperationResult { Success = false, Message = ex.Message };
        }
    }

    public async Task LogoutAsync(bool clearLocalVault, IVaultService vaultService, CancellationToken ct = default)
    {
        var session = _currentSession;
        if (session is not null && !string.IsNullOrWhiteSpace(session.RefreshToken))
        {
            try
            {
                await SendAuthenticatedRequestAsync(
                    HttpMethod.Post,
                    "/api/v1/auth/logout",
                    new { },
                    ct);
            }
            catch
            {
                // Best effort; always allow local logout even if offline
            }
        }

        await ClearSessionFileAsync(ct);

        if (clearLocalVault)
        {
            await vaultService.SaveAccountsAsync([], ct);
            try
            {
                if (File.Exists(_tombstonesPath))
                    File.Delete(_tombstonesPath);
            }
            catch { /* ignored */ }

            _logger.Log("CLOUD", "Bulut oturumu kapatıldı ve yerel hesap kasası temizlendi.");
        }
        else
        {
            _logger.Log("CLOUD", "Bulut oturumu kapatıldı (yerel hesaplar korundu).");
        }
    }

    public async Task<EnvelopedHttpResult> SendAuthenticatedRequestAsync(
        HttpMethod method,
        string relativePath,
        object? payload = null,
        CancellationToken ct = default)
    {
        var session = _currentSession ?? await LoadSessionAsync(ct)
            ?? throw new InvalidOperationException("No active GravityShift Cloud session.");

        if (session.AccessTokenExpiresAtUtc <= DateTimeOffset.UtcNow.AddSeconds(30))
        {
            var refreshOutcome = await TryRefreshTokenCoreAsync(session.AccessToken, ct);
            if (refreshOutcome == RefreshOutcome.PermanentlyRevoked)
                throw new UnauthorizedAccessException("Cloud session expired or revoked.");
            if (refreshOutcome == RefreshOutcome.TransientFailure)
                throw new HttpRequestException("Temporary network or server error while refreshing Cloud session.");

            session = _currentSession!;
        }

        var usedToken = session.AccessToken;
        var res = await _crypto.SendEncryptedRequestAsync(
            session.ServerBaseUrl,
            method,
            relativePath,
            payload,
            usedToken,
            ct);

        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            var refreshOutcome = await TryRefreshTokenCoreAsync(usedToken, ct);
            if (refreshOutcome == RefreshOutcome.TransientFailure)
                throw new HttpRequestException("Temporary network or server error while refreshing Cloud session.");
            if (refreshOutcome != RefreshOutcome.Succeeded)
                return res;

            var updated = _currentSession!;
            res = await _crypto.SendEncryptedRequestAsync(
                updated.ServerBaseUrl,
                method,
                relativePath,
                payload,
                updated.AccessToken,
                ct);
        }

        return res;
    }

    public async Task<IReadOnlyList<CloudDeviceInfo>> GetDevicesAsync(CancellationToken ct = default)
    {
        var res = await SendAuthenticatedRequestAsync(HttpMethod.Get, "/api/v1/devices", null, ct);
        if ((int)res.StatusCode >= 400)
            throw new InvalidOperationException(ExtractErrorMessage(res.JsonBody, $"HTTP {(int)res.StatusCode}"));

        var dto = JsonSerializer.Deserialize<CloudDevicesListResponse>(res.JsonBody, JsonOptions);
        return dto?.Devices ?? [];
    }

    public async Task<bool> RevokeDeviceAsync(string deviceId, bool remoteWipe = false, CancellationToken ct = default)
    {
        var res = await SendAuthenticatedRequestAsync(
            HttpMethod.Delete,
            $"/api/v1/devices/{Uri.EscapeDataString(deviceId)}",
            new CloudRevokeDeviceRequest { RemoteWipe = remoteWipe },
            ct);

        if ((int)res.StatusCode >= 400)
            throw new InvalidOperationException(ExtractErrorMessage(res.JsonBody, $"HTTP {(int)res.StatusCode}"));

        var dto = JsonSerializer.Deserialize<CloudRevokeDeviceResponse>(res.JsonBody, JsonOptions);
        return dto?.Ok == true;
    }

    public async Task<CloudHeartbeatOutcome> SendHeartbeatAsync(AppSettings settings, CancellationToken ct = default)
    {
        try
        {
            var telemetry = _telemetry.BuildTelemetryPayload(settings);
            var res = await SendAuthenticatedRequestAsync(
                HttpMethod.Post,
                "/api/v1/devices/heartbeat",
                telemetry,
                ct);

            if (res.StatusCode == HttpStatusCode.Unauthorized)
            {
                var errDto = TryParseApiError(res.JsonBody);
                var isWipe = errDto?.RemoteWipe == true ||
                             string.Equals(errDto?.Error, "remote_wipe_required", StringComparison.OrdinalIgnoreCase);
                return new CloudHeartbeatOutcome
                {
                    Success = false,
                    Revoked = true,
                    RemoteWipe = isWipe,
                    ErrorMessage = ExtractErrorMessage(res.JsonBody, "Session revoked or expired.")
                };
            }

            if ((int)res.StatusCode >= 400)
            {
                return new CloudHeartbeatOutcome
                {
                    Success = false,
                    ErrorMessage = ExtractErrorMessage(res.JsonBody, $"HTTP {(int)res.StatusCode}")
                };
            }

            var dto = JsonSerializer.Deserialize<CloudHeartbeatResponse>(res.JsonBody, JsonOptions);
            if (dto is null)
                return new CloudHeartbeatOutcome { Success = false, ErrorMessage = "Invalid heartbeat response." };

            if (_currentSession is not null)
            {
                _currentSession.UnreadNotificationsCount = dto.UnreadNotifications;
                await SaveSessionAsync(_currentSession, ct);
            }

            return new CloudHeartbeatOutcome
            {
                Success = dto.Ok,
                Revoked = dto.Revoked,
                RemoteWipe = dto.RemoteWipe,
                UnreadNotifications = dto.UnreadNotifications,
                VaultRevision = dto.VaultRevision
            };
        }
        catch (UnauthorizedAccessException ex)
        {
            return new CloudHeartbeatOutcome
            {
                Success = false,
                Revoked = true,
                ErrorMessage = ex.Message
            };
        }
        catch (Exception ex)
        {
            return new CloudHeartbeatOutcome
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    public async Task<(int UnreadCount, IReadOnlyList<CloudNotificationItem> Items)> GetNotificationsAsync(
        bool unreadOnly = false,
        int limit = 50,
        CancellationToken ct = default)
    {
        var req = new CloudNotificationsRequest { UnreadOnly = unreadOnly, Limit = limit };
        var res = await SendAuthenticatedRequestAsync(HttpMethod.Get, "/api/v1/notifications", req, ct);
        if ((int)res.StatusCode >= 400)
            throw new InvalidOperationException(ExtractErrorMessage(res.JsonBody, $"HTTP {(int)res.StatusCode}"));

        var dto = JsonSerializer.Deserialize<CloudNotificationsResponse>(res.JsonBody, JsonOptions);
        var unread = dto?.UnreadCount ?? 0;

        if (_currentSession is not null)
        {
            _currentSession.UnreadNotificationsCount = unread;
            await SaveSessionAsync(_currentSession, ct);
        }

        return (unread, dto?.Notifications ?? []);
    }

    public async Task<int> MarkNotificationsReadAsync(bool all, IReadOnlyList<long>? ids = null, CancellationToken ct = default)
    {
        var req = new CloudMarkReadRequest
        {
            All = all,
            Ids = ids?.ToList()
        };

        var res = await SendAuthenticatedRequestAsync(HttpMethod.Post, "/api/v1/notifications/read", req, ct);
        if ((int)res.StatusCode >= 400)
            throw new InvalidOperationException(ExtractErrorMessage(res.JsonBody, $"HTTP {(int)res.StatusCode}"));

        var dto = JsonSerializer.Deserialize<CloudMarkReadResponse>(res.JsonBody, JsonOptions);
        var unread = dto?.UnreadCount ?? 0;

        if (_currentSession is not null)
        {
            _currentSession.UnreadNotificationsCount = unread;
            await SaveSessionAsync(_currentSession, ct);
        }

        return unread;
    }

    private enum RefreshOutcome
    {
        Succeeded,
        TransientFailure,
        PermanentlyRevoked
    }

    private static bool IsPermanentRevocationError(HttpStatusCode statusCode, string? errorCode)
    {
        if (statusCode != HttpStatusCode.Unauthorized)
            return false;

        if (string.IsNullOrWhiteSpace(errorCode))
            return false;

        return errorCode.Equals("remote_wipe_required", StringComparison.OrdinalIgnoreCase)
            || errorCode.Equals("session_revoked", StringComparison.OrdinalIgnoreCase)
            || errorCode.Equals("invalid_refresh_token", StringComparison.OrdinalIgnoreCase)
            || errorCode.Equals("refresh_token_expired", StringComparison.OrdinalIgnoreCase)
            || errorCode.Equals("refresh_token_reused", StringComparison.OrdinalIgnoreCase)
            || errorCode.Equals("unauthorized", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<RefreshOutcome> TryRefreshTokenCoreAsync(string failedAccessToken, CancellationToken ct)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            var session = _currentSession;
            if (session is null || string.IsNullOrWhiteSpace(session.RefreshToken))
                return RefreshOutcome.PermanentlyRevoked;

            // Another caller already rotated the token while we waited on _refreshLock
            if (!string.Equals(session.AccessToken, failedAccessToken, StringComparison.Ordinal) &&
                session.AccessTokenExpiresAtUtc > DateTimeOffset.UtcNow.AddSeconds(30))
            {
                return RefreshOutcome.Succeeded;
            }

            var res = await _crypto.SendEncryptedRequestAsync(
                session.ServerBaseUrl,
                HttpMethod.Post,
                "/api/v1/auth/refresh",
                new CloudRefreshRequest { RefreshToken = session.RefreshToken },
                null,
                ct);

            if ((int)res.StatusCode >= 400)
            {
                var errDto = TryParseApiError(res.JsonBody);
                var errMsg = ExtractErrorMessage(res.JsonBody, $"HTTP {(int)res.StatusCode}");

                // Only terminate local session on explicit HTTP 401 revocation/expiry errors,
                // OR if HTTP 409 refresh_conflict repeats 3+ times in a row (permanent token desync).
                var isRepeatedConflict = res.StatusCode == HttpStatusCode.Conflict &&
                                         Interlocked.Increment(ref _consecutiveRefreshConflicts) >= 3;

                if (IsPermanentRevocationError(res.StatusCode, errDto?.Error) || isRepeatedConflict)
                {
                    Interlocked.Exchange(ref _consecutiveRefreshConflicts, 0);
                    var isWipe = errDto?.RemoteWipe == true ||
                                 string.Equals(errDto?.Error, "remote_wipe_required", StringComparison.OrdinalIgnoreCase);
                    var reason = isRepeatedConflict
                        ? "Bulut oturum anahtarı sunucuyla eşleşmiyor — lütfen tek tıkla yeniden bağlanın."
                        : (isWipe ? "Uzaktan kasa temizleme (Remote Wipe) komutu alındı." : "Bulut oturumu sunucu tarafından sonlandırıldı.");
                    _logger.Log("CLOUD", reason, session.UserEmail, errMsg);
                    await ClearSessionFileAsync(ct);
                    if (isWipe)
                        RemoteWipeDetected?.Invoke(errMsg);
                    else
                        SessionInvalidated?.Invoke(reason);
                    return RefreshOutcome.PermanentlyRevoked;
                }

                _logger.Log("CLOUD", $"Bulut token yenileme geçici hata aldı (oturum korundu, tekrar denenecek): HTTP {(int)res.StatusCode}", session.UserEmail, errMsg);
                return RefreshOutcome.TransientFailure;
            }

            Interlocked.Exchange(ref _consecutiveRefreshConflicts, 0);

            var dto = JsonSerializer.Deserialize<CloudRefreshResponse>(res.JsonBody, JsonOptions);
            if (dto is null || !dto.Ok || string.IsNullOrWhiteSpace(dto.AccessToken))
            {
                _logger.Log("CLOUD", "Bulut token yenileme yanıtı geçici olarak okunamadı (oturum korundu).", session.UserEmail);
                return RefreshOutcome.TransientFailure;
            }

            session.AccessToken = dto.AccessToken;
            if (!string.IsNullOrWhiteSpace(dto.RefreshToken))
                session.RefreshToken = dto.RefreshToken;
            session.AccessTokenExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, dto.ExpiresIn));
            if (!string.IsNullOrWhiteSpace(dto.DeviceId))
                session.DeviceId = dto.DeviceId;

            await SaveSessionAsync(session, ct);
            return RefreshOutcome.Succeeded;
        }
        catch (Exception ex)
        {
            _logger.Log("CLOUD", "Bulut token yenilemede geçici ağ/bağlantı hatası (oturum korundu).", _currentSession?.UserEmail, ex.Message);
            return RefreshOutcome.TransientFailure;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<CloudAuthOperationResult> HandleAuthSessionResponseAsync(
        string baseUrl,
        string jsonBody,
        AppSettings settings,
        CancellationToken ct)
    {
        var dto = JsonSerializer.Deserialize<CloudAuthSessionResponse>(jsonBody, JsonOptions);
        if (dto is null || !dto.Ok || string.IsNullOrWhiteSpace(dto.AccessToken))
            return ParseErrorResult(jsonBody);

        string? preferredTheme = null;
        var prefs = dto.User?.Preferences ?? dto.Preferences;
        if (prefs is not null &&
            prefs.TryGetValue("theme", out var themeEl) &&
            themeEl.ValueKind == JsonValueKind.String)
        {
            preferredTheme = themeEl.GetString();
        }

        var session = new CloudSessionState
        {
            ServerBaseUrl = baseUrl,
            UserId = dto.User?.Id ?? string.Empty,
            UserEmail = dto.User?.Email ?? string.Empty,
            DisplayName = dto.User?.DisplayName ?? string.Empty,
            Role = dto.User?.Role ?? "user",
            DeviceId = dto.DeviceId,
            AccessToken = dto.AccessToken,
            RefreshToken = dto.RefreshToken,
            AccessTokenExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, dto.ExpiresIn)),
            PreferredTheme = preferredTheme
        };

        settings.CloudDeviceId = dto.DeviceId;
        settings.CloudBaseUrl = baseUrl;
        var approvedDeviceName = string.IsNullOrWhiteSpace(dto.DeviceName) ? null : dto.DeviceName.Trim();
        if (!string.IsNullOrWhiteSpace(approvedDeviceName))
            settings.CloudCustomDeviceName = approvedDeviceName;

        await SaveSessionAsync(session, ct);
        _logger.Log("CLOUD", "GravityShift Cloud oturumu açıldı.", session.UserEmail, $"Sunucu: {baseUrl}");

        return new CloudAuthOperationResult
        {
            Success = true,
            Email = session.UserEmail,
            IsNewDevice = dto.IsNewDevice,
            ApprovedDeviceName = approvedDeviceName,
            Session = session,
            Message = "Authenticated"
        };
    }

    private static async Task SendHtmlResponseAsync(
        NetworkStream stream,
        int statusCode,
        string title,
        string message,
        bool isSuccess)
    {
        var statusText = statusCode == 200 ? "OK" : statusCode == 404 ? "Not Found" : "Bad Request";
        var accent = isSuccess ? "#10B981" : "#EF4444";
        var titleColor = isSuccess ? "#22D3EE" : "#FCA5A5";
        var html = $$"""
            <!DOCTYPE html>
            <html>
            <head>
              <meta charset="utf-8" />
              <title>{{WebUtility.HtmlEncode(title)}}</title>
              <style>
                body { background:#090D16; color:#F8FAFC; font-family:'Segoe UI',system-ui,sans-serif; display:flex; align-items:center; justify-content:center; height:100vh; margin:0; }
                .card { background:linear-gradient(160deg,#111827,#0F172A); border:1px solid #263554; border-radius:18px; padding:38px 44px; max-width:460px; text-align:center; box-shadow:0 24px 60px rgba(0,0,0,0.55); }
                .badge { display:inline-block; padding:5px 12px; border-radius:999px; background:rgba(6,182,212,0.14); border:1px solid rgba(34,211,238,0.45); color:#67E8F9; font-size:11px; font-weight:700; letter-spacing:0.08em; }
                .dot { width:44px; height:44px; border-radius:22px; background:rgba(16,185,129,0.14); border:1px solid {{accent}}; color:{{accent}}; display:flex; align-items:center; justify-content:center; margin:18px auto 14px auto; font-size:20px; font-weight:700; }
                h1 { font-size:21px; color:{{titleColor}}; margin:0 0 10px 0; }
                p { font-size:14px; color:#94A3B8; line-height:1.55; margin:0; }
              </style>
            </head>
            <body>
              <div class="card">
                <div class="badge">HBY SOFTWARE // GRAVITYSHIFT CLOUD</div>
                <div class="dot">{{(isSuccess ? "✓" : "!")}}</div>
                <h1>{{WebUtility.HtmlEncode(title)}}</h1>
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

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static CloudAuthOperationResult ParseErrorResult(string jsonBody)
    {
        try
        {
            var err = JsonSerializer.Deserialize<CloudApiErrorResponse>(jsonBody, JsonOptions);
            return new CloudAuthOperationResult
            {
                Success = false,
                RequiresVerification = err?.RequiresVerification == true ||
                                       string.Equals(err?.Error, "email_not_verified", StringComparison.OrdinalIgnoreCase),
                Email = err?.Email ?? string.Empty,
                ErrorCode = err?.Error ?? "request_failed",
                Message = err?.Message ?? "Cloud request failed."
            };
        }
        catch
        {
            return new CloudAuthOperationResult
            {
                Success = false,
                ErrorCode = "invalid_response",
                Message = "Unexpected response from GravityShift Cloud server."
            };
        }
    }

    private static CloudApiErrorResponse? TryParseApiError(string jsonBody)
    {
        try
        {
            return JsonSerializer.Deserialize<CloudApiErrorResponse>(jsonBody, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static string ExtractErrorMessage(string jsonBody, string fallback)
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
