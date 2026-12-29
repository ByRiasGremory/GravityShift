using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Built-in loopback OpenAI-compatible LLM Gateway for Antigravity:
/// - Stores user-defined OpenAI, Anthropic, DashScope (Qwen), OpenRouter, Ollama &amp; custom models DPAPI-encrypted.
/// - Runs a lightweight local HTTP server (http://127.0.0.1:24180/v1) that routes by custom alias/display name,
///   transparently translating OpenAI Chat Completions <-> Anthropic Messages API (both streaming SSE &amp; JSON)
///   and forwarding directly to OpenAI / DashScope / OpenRouter / Ollama endpoints.
/// - Safely writes/restores Antigravity's gateway block in %USERPROFILE%\.gemini\config\config.json with backup.
/// </summary>
public sealed class CustomGatewayService : ICustomGatewayService
{
    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("HBY-GravityShift-CustomGateway-Entropy-2026-v1");
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly HttpClient UpstreamHttp = new() { Timeout = TimeSpan.FromMinutes(5) };
    private static readonly HttpClient TestHttp = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly IActivityLogService _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly object _serverLock = new();
    private readonly string _configPath;
    private readonly string _backupDir;

    private HttpListener? _listener;
    private CancellationTokenSource? _serverCts;
    private CustomGatewayConfig _currentConfig = new();
    private bool _disposed;

    public event Action? StatusChanged;
    public bool IsProxyRunning { get; private set; }
    public CustomGatewayConfig CurrentConfig => _currentConfig;
    public string LocalEndpointUrl => $"http://127.0.0.1:{Math.Clamp(_currentConfig.ListenPort, 1024, 65535)}/v1";

    public CustomGatewayService(IActivityLogService logger)
    {
        _logger = logger;
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GravityShift");
        Directory.CreateDirectory(root);
        _configPath = Path.Combine(root, "custom_gateway.dat");
        _backupDir = Path.Combine(root, "Backups");
        Directory.CreateDirectory(_backupDir);
    }

    public async Task<CustomGatewayConfig> LoadConfigAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            if (File.Exists(_configPath))
            {
                var encrypted = await File.ReadAllBytesAsync(_configPath, ct);
                if (encrypted.Length > 0)
                {
                    var plain = ProtectedData.Unprotect(encrypted, DpapiEntropy, DataProtectionScope.CurrentUser);
                    var loaded = JsonSerializer.Deserialize<CustomGatewayConfig>(plain, JsonOptions);
                    if (loaded is not null)
                        _currentConfig = loaded;
                }
            }
        }
        catch
        {
            _currentConfig = new CustomGatewayConfig();
        }
        finally
        {
            _ioLock.Release();
        }

        if (string.IsNullOrWhiteSpace(_currentConfig.LocalAuthToken))
        {
            _currentConfig.LocalAuthToken = "gs-gw-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            await SaveConfigAsync(_currentConfig, ct);
        }

        if (_currentConfig.ListenPort is < 1024 or > 65535)
            _currentConfig.ListenPort = 24180;

        return _currentConfig;
    }

    public async Task SaveConfigAsync(CustomGatewayConfig config, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            if (string.IsNullOrWhiteSpace(config.LocalAuthToken))
                config.LocalAuthToken = "gs-gw-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            if (config.ListenPort is < 1024 or > 65535)
                config.ListenPort = 24180;

            var plain = JsonSerializer.SerializeToUtf8Bytes(config, JsonOptions);
            var encrypted = ProtectedData.Protect(plain, DpapiEntropy, DataProtectionScope.CurrentUser);
            var tmp = _configPath + ".tmp";
            await File.WriteAllBytesAsync(tmp, encrypted, ct);
            File.Move(tmp, _configPath, overwrite: true);
            _currentConfig = config;
        }
        finally
        {
            _ioLock.Release();
        }

        StatusChanged?.Invoke();
    }

    public Task<bool> StartProxyAsync(CancellationToken ct = default)
    {
        if (_disposed)
            return Task.FromResult(false);

        lock (_serverLock)
        {
            if (IsProxyRunning && _listener is { IsListening: true })
                return Task.FromResult(true);

            StopProxyInternal();

            try
            {
                var port = Math.Clamp(_currentConfig.ListenPort, 1024, 65535);
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                listener.Start();

                _listener = listener;
                _serverCts = new CancellationTokenSource();
                IsProxyRunning = true;
                _ = Task.Run(() => AcceptLoopAsync(listener, _serverCts.Token));
                _logger.Log("GATEWAY", $"Yerel 3. Parti Model Gateway başlatıldı: http://127.0.0.1:{port}/v1");
            }
            catch (Exception ex)
            {
                IsProxyRunning = false;
                _logger.Log("ERROR", "Yerel Model Gateway başlatılamadı.", null, ex.Message);
                StatusChanged?.Invoke();
                return Task.FromResult(false);
            }
        }

        StatusChanged?.Invoke();
        return Task.FromResult(true);
    }

    public void StopProxy()
    {
        lock (_serverLock)
        {
            StopProxyInternal();
        }
        StatusChanged?.Invoke();
    }

    private void StopProxyInternal()
    {
        IsProxyRunning = false;
        try { _serverCts?.Cancel(); } catch { /* ignore */ }
        try { _listener?.Stop(); } catch { /* ignore */ }
        try { _listener?.Close(); } catch { /* ignore */ }
        try { _serverCts?.Dispose(); } catch { /* ignore */ }
        _listener = null;
        _serverCts = null;
    }

    public async Task ApplyToAntigravityConfigAsync(bool enableGateway, CancellationToken ct = default)
    {
        var geminiConfigDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini",
            "config");
        Directory.CreateDirectory(geminiConfigDir);
        var configFile = Path.Combine(geminiConfigDir, "config.json");

        // Preserve a one-time backup of original config.json before first edit
        var backupFile = Path.Combine(_backupDir, "antigravity_gateway_config.orig.json");
        if (File.Exists(configFile) && !File.Exists(backupFile))
        {
            try { File.Copy(configFile, backupFile, overwrite: false); } catch { /* non-fatal */ }
        }

        JsonObject rootObj;
        if (File.Exists(configFile))
        {
            var raw = await File.ReadAllTextAsync(configFile, ct);
            rootObj = JsonNode.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw) as JsonObject ?? new JsonObject();
        }
        else
        {
            rootObj = new JsonObject();
        }

        if (enableGateway)
        {
            var enabledModels = _currentConfig.Models.Where(m => m.IsEnabled).ToList();
            if (enabledModels.Count == 0)
                throw new InvalidOperationException("Gateway modunu etkinleştirmek için en az bir aktif 3. parti model ekleyin.");

            if (!IsProxyRunning)
            {
                var started = await StartProxyAsync(ct);
                if (!started)
                    throw new InvalidOperationException($"Yerel Gateway portu ({_currentConfig.ListenPort}) dinlenemedi.");
            }

            var defaultAlias = !string.IsNullOrWhiteSpace(_currentConfig.DefaultModelAlias) &&
                               enabledModels.Any(m => string.Equals(m.AliasModelId, _currentConfig.DefaultModelAlias, StringComparison.OrdinalIgnoreCase))
                ? _currentConfig.DefaultModelAlias
                : enabledModels[0].AliasModelId;

            rootObj["gateway"] = new JsonObject
            {
                ["enabled"] = true,
                ["url"] = LocalEndpointUrl,
                ["apiKey"] = _currentConfig.LocalAuthToken,
                ["wireProtocol"] = "openai"
            };

            var modelListArray = new JsonArray();
            foreach (var m in enabledModels)
            {
                modelListArray.Add(new JsonObject
                {
                    ["id"] = m.AliasModelId,
                    ["modelId"] = m.AliasModelId,
                    ["displayName"] = m.DisplayName,
                    ["provider"] = "openai",
                    ["capabilities"] = new JsonArray("text")
                });
            }

            rootObj["models"] = new JsonObject
            {
                ["defaultModelId"] = defaultAlias,
                ["list"] = modelListArray
            };

            _currentConfig.IsGatewayEnabled = true;
            _logger.Log("GATEWAY", $"Antigravity 3. Parti Gateway modu aktifleştirildi ({enabledModels.Count} model).", null, LocalEndpointUrl);
        }
        else
        {
            if (rootObj["gateway"] is JsonObject gwObj)
                gwObj["enabled"] = false;
            else
                rootObj["gateway"] = new JsonObject { ["enabled"] = false };

            _currentConfig.IsGatewayEnabled = false;
            _logger.Log("GATEWAY", "Antigravity Gateway modu kapatıldı — yerel Google Antigravity moduna dönüldü.");
        }

        var updatedJson = rootObj.ToJsonString(JsonOptions);
        var tmp = configFile + ".tmp";
        await File.WriteAllTextAsync(tmp, updatedJson, Utf8NoBom, ct);
        File.Move(tmp, configFile, overwrite: true);

        await SaveConfigAsync(_currentConfig, ct);
    }

    public async Task<GatewayTestResult> TestModelConnectionAsync(CustomModelEntry entry, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            if (string.IsNullOrWhiteSpace(entry.BaseUrl) || string.IsNullOrWhiteSpace(entry.UpstreamModelId))
                return new GatewayTestResult { Success = false, Message = "Base URL ve Model ID zorunludur." };

            if (entry.ProviderKind == CustomProviderKind.Anthropic)
            {
                var url = BuildEndpointUrl(entry.BaseUrl, "/messages");
                var body = new
                {
                    model = entry.UpstreamModelId.Trim(),
                    max_tokens = 8,
                    messages = new[] { new { role = "user", content = "Reply with OK." } }
                };

                using var req = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
                };
                if (!string.IsNullOrWhiteSpace(entry.ApiKey))
                    req.Headers.TryAddWithoutValidation("x-api-key", entry.ApiKey.Trim());
                req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");

                using var res = await TestHttp.SendAsync(req, ct);
                sw.Stop();
                var text = await res.Content.ReadAsStringAsync(ct);
                if (res.IsSuccessStatusCode)
                    return new GatewayTestResult { Success = true, LatencyMs = sw.ElapsedMilliseconds, Message = $"Bağlantı başarılı ({sw.ElapsedMilliseconds} ms)" };

                return new GatewayTestResult { Success = false, LatencyMs = sw.ElapsedMilliseconds, Message = $"HTTP {(int)res.StatusCode}: {TrimError(text)}" };
            }
            else
            {
                var url = BuildEndpointUrl(entry.BaseUrl, "/chat/completions");
                var body = new
                {
                    model = entry.UpstreamModelId.Trim(),
                    max_tokens = 8,
                    messages = new[] { new { role = "user", content = "Reply with OK." } }
                };

                using var req = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
                };
                if (!string.IsNullOrWhiteSpace(entry.ApiKey))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", entry.ApiKey.Trim());
                if (entry.ProviderKind == CustomProviderKind.OpenRouter)
                {
                    req.Headers.TryAddWithoutValidation("HTTP-Referer", "https://gravity-shift.que.ink");
                    req.Headers.TryAddWithoutValidation("X-Title", "GravityShift");
                }

                using var res = await TestHttp.SendAsync(req, ct);
                sw.Stop();
                var text = await res.Content.ReadAsStringAsync(ct);
                if (res.IsSuccessStatusCode)
                    return new GatewayTestResult { Success = true, LatencyMs = sw.ElapsedMilliseconds, Message = $"Bağlantı başarılı ({sw.ElapsedMilliseconds} ms)" };

                return new GatewayTestResult { Success = false, LatencyMs = sw.ElapsedMilliseconds, Message = $"HTTP {(int)res.StatusCode}: {TrimError(text)}" };
            }
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new GatewayTestResult { Success = false, LatencyMs = sw.ElapsedMilliseconds, Message = ex.Message };
        }
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().WaitAsync(ct);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleRequestAsync(ctx, ct), ct);
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        res.Headers["Access-Control-Allow-Origin"] = "*";
        res.Headers["Access-Control-Allow-Headers"] = "Authorization, Content-Type, x-api-key, x-goog-api-key";
        res.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";

        try
        {
            if (req.HttpMethod.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                res.StatusCode = 204;
                res.Close();
                return;
            }

            var path = (req.Url?.AbsolutePath ?? "/").TrimEnd('/');
            if (path.Equals("/health", StringComparison.OrdinalIgnoreCase) || path.Equals("/v1/health", StringComparison.OrdinalIgnoreCase))
            {
                await WriteJsonAsync(res, 200, new
                {
                    ok = true,
                    service = "GravityShift Local LLM Gateway",
                    models = _currentConfig.Models.Count(m => m.IsEnabled)
                });
                return;
            }

            if (req.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
                (path.Equals("/v1/models", StringComparison.OrdinalIgnoreCase) || path.Equals("/models", StringComparison.OrdinalIgnoreCase)))
            {
                var data = _currentConfig.Models
                    .Where(m => m.IsEnabled)
                    .Select(m => new
                    {
                        id = m.AliasModelId,
                        @object = "model",
                        created = m.CreatedAtUtc.ToUnixTimeSeconds(),
                        owned_by = m.ProviderKind.ToString().ToLowerInvariant(),
                        display_name = m.DisplayName
                    })
                    .ToArray();

                await WriteJsonAsync(res, 200, new { @object = "list", data });
                return;
            }

            if (req.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase) &&
                (path.Equals("/v1/chat/completions", StringComparison.OrdinalIgnoreCase) || path.Equals("/chat/completions", StringComparison.OrdinalIgnoreCase)))
            {
                await HandleChatCompletionsAsync(req, res, ct);
                return;
            }

            await WriteJsonAsync(res, 404, new { error = new { message = $"Unknown gateway route: {path}", type = "not_found" } });
        }
        catch (Exception ex)
        {
            try
            {
                await WriteJsonAsync(res, 502, new { error = new { message = ex.Message, type = "gateway_error" } });
            }
            catch { /* response already started */ }
        }
    }

    private async Task HandleChatCompletionsAsync(HttpListenerRequest req, HttpListenerResponse res, CancellationToken ct)
    {
        using var reader = new StreamReader(req.InputStream, Encoding.UTF8);
        var rawBody = await reader.ReadToEndAsync(ct);
        var bodyNode = JsonNode.Parse(string.IsNullOrWhiteSpace(rawBody) ? "{}" : rawBody) as JsonObject
            ?? throw new InvalidOperationException("Invalid JSON request body.");

        var requestedModel = bodyNode["model"]?.GetValue<string>()?.Trim() ?? string.Empty;
        var entry = ResolveModelEntry(requestedModel)
            ?? throw new InvalidOperationException($"Model '{requestedModel}' GravityShift Gateway listesinde bulunamadı.");

        var isStream = bodyNode["stream"]?.GetValue<bool>() == true;

        if (entry.ProviderKind == CustomProviderKind.Anthropic)
        {
            await ProxyAnthropicAsync(entry, bodyNode, isStream, res, ct);
        }
        else
        {
            await ProxyOpenAiCompatibleAsync(entry, bodyNode, isStream, res, ct);
        }
    }

    private CustomModelEntry? ResolveModelEntry(string requestedModel)
    {
        var enabled = _currentConfig.Models.Where(m => m.IsEnabled).ToList();
        if (enabled.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(requestedModel))
        {
            var clean = requestedModel.StartsWith("openai/", StringComparison.OrdinalIgnoreCase)
                ? requestedModel["openai/".Length..]
                : requestedModel;

            var match = enabled.FirstOrDefault(m =>
                string.Equals(m.AliasModelId, clean, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.DisplayName, clean, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.UpstreamModelId, clean, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
                return match;
        }

        return enabled.FirstOrDefault(m => string.Equals(m.AliasModelId, _currentConfig.DefaultModelAlias, StringComparison.OrdinalIgnoreCase))
               ?? enabled[0];
    }

    private static async Task ProxyOpenAiCompatibleAsync(
        CustomModelEntry entry,
        JsonObject bodyNode,
        bool isStream,
        HttpListenerResponse res,
        CancellationToken ct)
    {
        bodyNode["model"] = entry.UpstreamModelId.Trim();
        var url = BuildEndpointUrl(entry.BaseUrl, "/chat/completions");

        using var upstreamReq = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(bodyNode.ToJsonString(JsonOptions), Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(entry.ApiKey))
            upstreamReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", entry.ApiKey.Trim());

        if (entry.ProviderKind == CustomProviderKind.OpenRouter)
        {
            upstreamReq.Headers.TryAddWithoutValidation("HTTP-Referer", "https://gravity-shift.que.ink");
            upstreamReq.Headers.TryAddWithoutValidation("X-Title", "GravityShift");
        }

        var completionMode = isStream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
        using var upstreamRes = await UpstreamHttp.SendAsync(upstreamReq, completionMode, ct);

        res.StatusCode = (int)upstreamRes.StatusCode;
        res.ContentType = upstreamRes.Content.Headers.ContentType?.ToString()
                          ?? (isStream ? "text/event-stream; charset=utf-8" : "application/json; charset=utf-8");

        await using var src = await upstreamRes.Content.ReadAsStreamAsync(ct);
        await src.CopyToAsync(res.OutputStream, ct);
        await res.OutputStream.FlushAsync(ct);
        res.Close();
    }

    private static async Task ProxyAnthropicAsync(
        CustomModelEntry entry,
        JsonObject openAiBody,
        bool isStream,
        HttpListenerResponse res,
        CancellationToken ct)
    {
        // Translate OpenAI Chat Completions request -> Anthropic Messages API
        var systemParts = new List<string>();
        var anthropicMessages = new JsonArray();

        if (openAiBody["messages"] is JsonArray msgs)
        {
            foreach (var item in msgs)
            {
                if (item is not JsonObject msgObj) continue;
                var role = msgObj["role"]?.GetValue<string>()?.ToLowerInvariant() ?? "user";
                var contentText = ExtractTextContent(msgObj["content"]);

                if (role == "system" || role == "developer")
                {
                    if (!string.IsNullOrWhiteSpace(contentText))
                        systemParts.Add(contentText);
                    continue;
                }

                var mappedRole = role == "assistant" ? "assistant" : "user";
                anthropicMessages.Add(new JsonObject
                {
                    ["role"] = mappedRole,
                    ["content"] = contentText
                });
            }
        }

        var maxTokens = openAiBody["max_tokens"]?.GetValue<int?>()
                        ?? openAiBody["max_completion_tokens"]?.GetValue<int?>()
                        ?? 4096;

        var anthropicReqBody = new JsonObject
        {
            ["model"] = entry.UpstreamModelId.Trim(),
            ["max_tokens"] = maxTokens,
            ["messages"] = anthropicMessages,
            ["stream"] = isStream
        };

        if (systemParts.Count > 0)
            anthropicReqBody["system"] = string.Join("\n\n", systemParts);

        if (openAiBody["temperature"] is JsonValue tempVal)
            anthropicReqBody["temperature"] = tempVal.DeepClone();

        var url = BuildEndpointUrl(entry.BaseUrl, "/messages");
        using var upstreamReq = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(anthropicReqBody.ToJsonString(JsonOptions), Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(entry.ApiKey))
            upstreamReq.Headers.TryAddWithoutValidation("x-api-key", entry.ApiKey.Trim());
        upstreamReq.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");

        var completionMode = isStream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
        using var upstreamRes = await UpstreamHttp.SendAsync(upstreamReq, completionMode, ct);

        if (!upstreamRes.IsSuccessStatusCode)
        {
            var errBody = await upstreamRes.Content.ReadAsStringAsync(ct);
            await WriteJsonAsync(res, (int)upstreamRes.StatusCode, new
            {
                error = new { message = TrimError(errBody), type = "anthropic_upstream_error" }
            });
            return;
        }

        var completionId = $"chatcmpl-{Guid.NewGuid():N}";
        var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (!isStream)
        {
            var rawJson = await upstreamRes.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            var sb = new StringBuilder();
            if (root.TryGetProperty("content", out var contentArr) && contentArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var block in contentArr.EnumerateArray())
                {
                    if (block.TryGetProperty("type", out var t) && t.GetString() == "text" &&
                        block.TryGetProperty("text", out var txt))
                    {
                        sb.Append(txt.GetString());
                    }
                }
            }

            var inTok = root.TryGetProperty("usage", out var u) && u.TryGetProperty("input_tokens", out var it) ? it.GetInt32() : 0;
            var outTok = root.TryGetProperty("usage", out var u2) && u2.TryGetProperty("output_tokens", out var ot) ? ot.GetInt32() : 0;

            await WriteJsonAsync(res, 200, new
            {
                id = completionId,
                @object = "chat.completion",
                created,
                model = entry.AliasModelId,
                choices = new[]
                {
                    new
                    {
                        index = 0,
                        message = new { role = "assistant", content = sb.ToString() },
                        finish_reason = "stop"
                    }
                },
                usage = new
                {
                    prompt_tokens = inTok,
                    completion_tokens = outTok,
                    total_tokens = inTok + outTok
                }
            });
            return;
        }

        // Streaming SSE translation: Anthropic SSE -> OpenAI chat.completion.chunk SSE
        res.StatusCode = 200;
        res.ContentType = "text/event-stream; charset=utf-8";
        res.SendChunked = true;

        await using var stream = await upstreamRes.Content.ReadAsStreamAsync(ct);
        using var sr = new StreamReader(stream, Encoding.UTF8);

        while (!ct.IsCancellationRequested)
        {
            var line = await sr.ReadLineAsync(ct);
            if (line is null)
                break;

            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                continue;

            var payloadStr = line[5..].Trim();
            if (string.IsNullOrWhiteSpace(payloadStr) || payloadStr == "[DONE]")
                continue;

            try
            {
                using var evDoc = JsonDocument.Parse(payloadStr);
                var evRoot = evDoc.RootElement;
                var evType = evRoot.TryGetProperty("type", out var tp) ? tp.GetString() : null;

                if (evType == "content_block_delta" &&
                    evRoot.TryGetProperty("delta", out var delta) &&
                    delta.TryGetProperty("text", out var deltaText))
                {
                    var chunkObj = new
                    {
                        id = completionId,
                        @object = "chat.completion.chunk",
                        created,
                        model = entry.AliasModelId,
                        choices = new[]
                        {
                            new
                            {
                                index = 0,
                                delta = new { content = deltaText.GetString() },
                                finish_reason = (string?)null
                            }
                        }
                    };
                    var sse = $"data: {JsonSerializer.Serialize(chunkObj)}\n\n";
                    var bytes = Encoding.UTF8.GetBytes(sse);
                    await res.OutputStream.WriteAsync(bytes, ct);
                    await res.OutputStream.FlushAsync(ct);
                }
                else if (evType == "message_stop")
                {
                    var stopObj = new
                    {
                        id = completionId,
                        @object = "chat.completion.chunk",
                        created,
                        model = entry.AliasModelId,
                        choices = new[]
                        {
                            new
                            {
                                index = 0,
                                delta = new { },
                                finish_reason = "stop"
                            }
                        }
                    };
                    var sse = $"data: {JsonSerializer.Serialize(stopObj)}\n\ndata: [DONE]\n\n";
                    var bytes = Encoding.UTF8.GetBytes(sse);
                    await res.OutputStream.WriteAsync(bytes, ct);
                    await res.OutputStream.FlushAsync(ct);
                }
            }
            catch { /* ignore malformed SSE keepalive frames */ }
        }

        res.Close();
    }

    private static string ExtractTextContent(JsonNode? contentNode)
    {
        if (contentNode is null)
            return string.Empty;
        if (contentNode is JsonValue val && val.TryGetValue<string>(out var s))
            return s;
        if (contentNode is JsonArray arr)
        {
            var sb = new StringBuilder();
            foreach (var part in arr)
            {
                if (part is JsonObject pObj && pObj["text"] is JsonValue tv && tv.TryGetValue<string>(out var ps))
                    sb.AppendLine(ps);
            }
            return sb.ToString().Trim();
        }
        return contentNode.ToJsonString();
    }

    private static string BuildEndpointUrl(string baseUrl, string suffix)
    {
        var clean = baseUrl.Trim().TrimEnd('/');
        if (clean.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            return clean;
        return clean + suffix;
    }

    private static string TrimError(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "Unknown upstream error";
        var single = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return single.Length > 220 ? single[..220] + "…" : single;
    }

    private static async Task WriteJsonAsync(HttpListenerResponse res, int statusCode, object payload)
    {
        res.StatusCode = statusCode;
        res.ContentType = "application/json; charset=utf-8";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        res.ContentLength64 = bytes.Length;
        await res.OutputStream.WriteAsync(bytes);
        await res.OutputStream.FlushAsync();
        res.Close();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        StopProxy();
    }
}
