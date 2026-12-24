using AntigravityAccountSwitcher.Services.Interfaces;
using Microsoft.UI.Xaml;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Manages runtime Dark / Light theme transitions on the root XAML element.
/// </summary>
public sealed class ThemeService : IThemeService
{
    public ElementTheme CurrentTheme { get; private set; } = ElementTheme.Dark;

    public bool IsDarkTheme => CurrentTheme != ElementTheme.Light;

    public void Initialize(FrameworkElement rootElement, string themeName) =>
        SetTheme(rootElement, themeName);

    public void SetTheme(FrameworkElement rootElement, string themeName)
    {
        CurrentTheme = string.Equals(themeName, "Light", StringComparison.OrdinalIgnoreCase)
            ? ElementTheme.Light
            : ElementTheme.Dark;

        rootElement.RequestedTheme = CurrentTheme;
    }
}
