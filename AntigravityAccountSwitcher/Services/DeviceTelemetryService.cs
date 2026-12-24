using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;
using Microsoft.Win32;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Collects non-sensitive hardware/OS telemetry and current Antigravity session state
/// for device registration and heartbeat sync.
/// </summary>
public sealed class DeviceTelemetryService : IDeviceTelemetryService
{
    private readonly IInjectionService _injectionService;
    private string? _cachedFingerprintHash;

    public DeviceTelemetryService(IInjectionService injectionService)
    {
        _injectionService = injectionService;
    }

    public DeviceTelemetryPayload BuildTelemetryPayload(AppSettings settings)
    {
        var deviceName = !string.IsNullOrWhiteSpace(settings.CloudCustomDeviceName)
            ? settings.CloudCustomDeviceName.Trim()
            : Environment.MachineName;

        if (deviceName.Length > 120)
            deviceName = deviceName[..120];

        var osVersion = BuildOsVersionString();
        var cpuSummary = ReadCpuSummary();
        var ramGb = ReadTotalRamGb();
        var appVersion = ReadAppVersion();

        var liveSession = _injectionService.DetectLiveDesktopSession(settings);

        return new DeviceTelemetryPayload
        {
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? "Windows PC" : deviceName,
            OsVersion = osVersion,
            CpuSummary = cpuSummary,
            RamGb = ramGb,
            AppVersion = appVersion,
            MachineFingerprintHash = GetMachineFingerprintHash(),
            AntigravityRunning = liveSession.IsAntigravityRunning,
            AntigravityActiveEmail = string.IsNullOrWhiteSpace(liveSession.ActiveEmail)
                ? null
                : liveSession.ActiveEmail
        };
    }

    public string GetMachineFingerprintHash()
    {
        if (!string.IsNullOrWhiteSpace(_cachedFingerprintHash))
            return _cachedFingerprintHash;

        var machineGuid = ReadRegistryString(
            Registry.LocalMachine,
            @"SOFTWARE\Microsoft\Cryptography",
            "MachineGuid");

        var cpu = ReadCpuSummary();
        var raw = $"{Environment.MachineName}|{Environment.UserName}|{Environment.OSVersion.VersionString}|{cpu}|{machineGuid}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        _cachedFingerprintHash = Convert.ToHexString(hash).ToLowerInvariant();
        return _cachedFingerprintHash;
    }

    private static string BuildOsVersionString()
    {
        try
        {
            var desc = RuntimeInformation.OSDescription.Trim();
            var build = Environment.OSVersion.Version.Build;
            var str = build > 0 && !desc.Contains(build.ToString(), StringComparison.Ordinal)
                ? $"{desc} (Build {build})"
                : desc;

            return str.Length > 80 ? str[..80] : str;
        }
        catch
        {
            return "Windows";
        }
    }

    private static string ReadCpuSummary()
    {
        var cpu = ReadRegistryString(
            Registry.LocalMachine,
            @"HARDWARE\DESCRIPTION\System\CentralProcessor\0",
            "ProcessorNameString");

        if (string.IsNullOrWhiteSpace(cpu))
            cpu = $"{RuntimeInformation.ProcessArchitecture} ({Environment.ProcessorCount} cores)";

        cpu = string.Join(' ', cpu.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return cpu.Length > 120 ? cpu[..120] : cpu;
    }

    private static int ReadTotalRamGb()
    {
        try
        {
            var bytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (bytes <= 0)
                return 0;

            return (int)Math.Max(1, Math.Round(bytes / (1024.0 * 1024.0 * 1024.0)));
        }
        catch
        {
            return 0;
        }
    }

    private static string ReadAppVersion()
    {
        try
        {
            var ver = Assembly.GetExecutingAssembly().GetName().Version;
            if (ver is null)
                return "1.0.0";
            return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
        }
        catch
        {
            return "1.0.0";
        }
    }

    private static string ReadRegistryString(RegistryKey root, string subKeyPath, string valueName)
    {
        try
        {
            using var key = root.OpenSubKey(subKeyPath, writable: false);
            return (key?.GetValue(valueName) as string)?.Trim() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
