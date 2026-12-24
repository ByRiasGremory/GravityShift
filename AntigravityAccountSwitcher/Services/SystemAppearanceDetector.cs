using System.Globalization;
using Microsoft.Win32;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Detects the OS UI language and Windows app theme on first launch.
/// </summary>
public static class SystemAppearanceDetector
{
    private const string PersonalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";

    /// <summary>
    /// Maps the current Windows UI culture (or current culture fallback) to one of the 8 supported language codes.
    /// Defaults to "en-US" when the system language is unsupported or unavailable.
    /// </summary>
    public static string DetectSystemLanguageCode()
    {
        var cultureName = CultureInfo.CurrentUICulture.Name;
        if (string.IsNullOrWhiteSpace(cultureName))
            cultureName = CultureInfo.CurrentCulture.Name;

        if (string.IsNullOrWhiteSpace(cultureName))
            return "en-US";

        var primary = cultureName
            .Trim()
            .Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()
            ?.ToLowerInvariant();

        return primary switch
        {
            "tr" => "tr-TR",
            "en" => "en-US",
            "de" => "de-DE",
            "ru" => "ru-RU",
            "zh" => "zh-CN",
            "es" => "es-ES",
            "fr" => "fr-FR",
            "ja" => "ja-JP",
            _ => "en-US"
        };
    }

    /// <summary>
    /// Reads Windows HKCU AppsUseLightTheme preference ("Light" for 1, "Dark" for 0 or on error).
    /// </summary>
    public static string DetectSystemTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeSubKey, writable: false);
            var rawValue = key?.GetValue(AppsUseLightThemeValue);
            if (rawValue is int intValue)
            {
                if (intValue == 1)
                    return "Light";
                if (intValue == 0)
                    return "Dark";
            }
        }
        catch
        {
            // Fall back safely to Dark theme if registry access fails.
        }

        return "Dark";
    }
}
