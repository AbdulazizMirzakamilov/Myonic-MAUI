using Microsoft.Maui.Graphics;
using Myonic.Services;

namespace Myonic.Drawables;

internal static class ChartThemeColors
{
    public static readonly Color FallbackVoltDark = Color.FromArgb("#16C7C7");
    public static readonly Color FallbackVoltLight = Color.FromArgb("#06474A");
    public static readonly Color FallbackAccent = Color.FromArgb("#16C7C7");
    public static readonly Color FallbackWellDark = Color.FromArgb("#0B4A4D");
    public static readonly Color FallbackWellLight = Color.FromArgb("#E8FAF8");
    public static readonly Color FallbackBorderDark = Color.FromArgb("#165A5D");
    public static readonly Color FallbackBorderLight = Color.FromArgb("#E6ECEA");
    public static readonly Color FallbackMuted = Color.FromArgb("#849391");
    public static readonly Color FallbackTextDark = Color.FromArgb("#F2F7F6");
    public static readonly Color FallbackTextLight = Color.FromArgb("#102E2D");
    public static readonly Color FallbackSurfaceDark = Color.FromArgb("#073638");

    public static Color GetColor(string resourceKey, Color fallback)
    {
        if (Application.Current?.Resources.TryGetValue(resourceKey, out var value) == true && value is Color color)
            return color;

        return fallback;
    }

    public static bool IsDarkTheme
    {
        get
        {
            var themeService = IPlatformApplication.Current?.Services?.GetService<IThemeService>();
            if (themeService != null)
                return themeService.IsDark;

            var app = Application.Current;
            if (app == null) return false;
            if (app.UserAppTheme != AppTheme.Unspecified)
                return app.UserAppTheme == AppTheme.Dark;
            return app.RequestedTheme == AppTheme.Dark;
        }
    }
}
