using System.Web;
using AntigravityAccountSwitcher.Services.Interfaces;
using Microsoft.Win32;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Registers the user-scoped gravityshift:// URI protocol under HKCU\Software\Classes\gravityshift
/// (no administrator privileges required) and coordinates deep-link handoff across single-instance launches.
/// </summary>
public sealed class UriProtocolRegistrar : IUriProtocolRegistrar
{
    private const string ProtocolRootKey = @"Software\Classes\gravityshift";
    private readonly string _pendingUriPath;

    public UriProtocolRegistrar()
    {
        var rootDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GravityShift");
        Directory.CreateDirectory(rootDir);
        _pendingUriPath = Path.Combine(rootDir, "pending_uri.txt");
    }

    public void EnsureRegistered()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                exePath = Path.Combine(AppContext.BaseDirectory, "GravityShift.exe");

            if (!File.Exists(exePath))
                return;

            var expectedCommand = $"\"{exePath}\" \"%1\"";

            using var rootKey = Registry.CurrentUser.CreateSubKey(ProtocolRootKey, writable: true);
            if (rootKey is null)
                return;

            var currentDesc = rootKey.GetValue(null) as string;
            if (!string.Equals(currentDesc, "URL:GravityShift Protocol", StringComparison.Ordinal))
                rootKey.SetValue(null, "URL:GravityShift Protocol", RegistryValueKind.String);

            if (rootKey.GetValue("URL Protocol") is null)
                rootKey.SetValue("URL Protocol", string.Empty, RegistryValueKind.String);

            using (var iconKey = rootKey.CreateSubKey("DefaultIcon", writable: true))
            {
                iconKey?.SetValue(null, $"\"{exePath}\",0", RegistryValueKind.String);
            }

            using var cmdKey = rootKey.CreateSubKey(@"shell\open\command", writable: true);
            if (cmdKey is not null)
            {
                var currentCmd = cmdKey.GetValue(null) as string;
                if (!string.Equals(currentCmd, expectedCommand, StringComparison.OrdinalIgnoreCase))
                    cmdKey.SetValue(null, expectedCommand, RegistryValueKind.String);
            }
        }
        catch
        {
            // Registry protocol registration should never crash startup
        }
    }

    public bool TryParseCloudAuthUri(string? rawUri, out string? code, out string? serverUrl)
    {
        code = null;
        serverUrl = null;

        if (string.IsNullOrWhiteSpace(rawUri))
            return false;

        var trimmed = rawUri.Trim().Trim('"');
        if (!trimmed.StartsWith("gravityshift://", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            return false;

        var isAuthTarget =
            string.Equals(uri.Host, "auth", StringComparison.OrdinalIgnoreCase) ||
            uri.AbsolutePath.Contains("auth", StringComparison.OrdinalIgnoreCase);

        if (!isAuthTarget)
            return false;

        var query = HttpUtility.ParseQueryString(uri.Query);
        var rawCode = query["code"]?.Trim();
        if (string.IsNullOrWhiteSpace(rawCode) || rawCode.Length < 6 || rawCode.Length > 128)
            return false;

        foreach (var ch in rawCode)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '-' && ch != '_')
                return false;
        }

        var rawServer = query["server"]?.Trim();
        if (!string.IsNullOrWhiteSpace(rawServer))
        {
            if (!Uri.TryCreate(rawServer, UriKind.Absolute, out var parsedServer))
                return false;

            if (!string.IsNullOrEmpty(parsedServer.UserInfo))
                return false;

            var isLoopback =
                string.Equals(parsedServer.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(parsedServer.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(parsedServer.Host, "::1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(parsedServer.Host, "[::1]", StringComparison.OrdinalIgnoreCase);

            var schemeOk = isLoopback
                ? string.Equals(parsedServer.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(parsedServer.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                : string.Equals(parsedServer.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

            if (!schemeOk)
                return false;

            var cleanBuilder = new UriBuilder(parsedServer)
            {
                Path = parsedServer.AbsolutePath.TrimEnd('/'),
                Query = string.Empty,
                Fragment = string.Empty
            };
            serverUrl = cleanBuilder.Uri.ToString().TrimEnd('/');
        }

        code = rawCode;
        return true;
    }

    public void WritePendingUri(string rawUri)
    {
        try
        {
            var dir = Path.GetDirectoryName(_pendingUriPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(_pendingUriPath, rawUri.Trim());
        }
        catch
        {
            // Best-effort handoff
        }
    }

    public string? ConsumePendingUri()
    {
        try
        {
            if (!File.Exists(_pendingUriPath))
                return null;

            var uri = File.ReadAllText(_pendingUriPath).Trim();
            File.Delete(_pendingUriPath);
            return string.IsNullOrWhiteSpace(uri) ? null : uri;
        }
        catch
        {
            return null;
        }
    }
}
