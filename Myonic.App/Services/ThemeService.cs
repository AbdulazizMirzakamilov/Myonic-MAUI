using Microsoft.Maui.Controls;

namespace Myonic.Services;

public class ThemeService : IThemeService
{
    private const string ThemePreferenceKey = "app_theme_mode_v2";

    public AppThemeMode CurrentThemeMode { get; private set; } = AppThemeMode.Light;
    public bool IsDark { get; private set; }
    public event Action<bool>? ThemeChanged;

    public void Initialize()
    {
        var saved = Preferences.Get(ThemePreferenceKey, (int)AppThemeMode.Light);
        CurrentThemeMode = Enum.IsDefined(typeof(AppThemeMode), saved)
            ? (AppThemeMode)saved
            : AppThemeMode.Light;

        var app = Application.Current;
        if (app != null)
        {
            app.RequestedThemeChanged += (s, e) =>
            {
                if (CurrentThemeMode == AppThemeMode.System)
                {
                    ApplyTheme(AppThemeMode.System);
                }
            };
        }

        ApplyTheme(CurrentThemeMode);
    }

    public void SetThemeMode(AppThemeMode mode)
    {
        CurrentThemeMode = mode;
        Preferences.Set(ThemePreferenceKey, (int)mode);
        ApplyTheme(mode);
    }

    private void ApplyTheme(AppThemeMode mode)
    {
        var app = Application.Current;
        if (app == null) return;

        bool dark;
        if (mode == AppThemeMode.System)
        {
            app.UserAppTheme = AppTheme.Unspecified;
            dark = app.RequestedTheme == AppTheme.Dark;
        }
        else
        {
            dark = mode == AppThemeMode.Dark;
            app.UserAppTheme = dark ? AppTheme.Dark : AppTheme.Light;
        }

        IsDark = dark;

        var res = app.Resources;
        if (dark)
        {
            // Dark Teal Companion Palette (harmonized with DDX teal identity)
            res["KineticCanvas"] = Color.FromArgb("#042325");
            res["KineticSurface"] = Color.FromArgb("#073638");
            res["KineticWell"] = Color.FromArgb("#0B4A4D");
            res["KineticSurfaceHigh"] = Color.FromArgb("#105B5E");
            res["KineticBorder"] = Color.FromArgb("#165A5D");
            res["KineticBorderSubtle"] = Color.FromArgb("#114B4E");

            res["KineticVolt"] = Color.FromArgb("#16C7C7");
            res["KineticVoltMuted"] = Color.FromArgb("#10A3A3");
            res["KineticVoltText"] = Color.FromArgb("#042325");
            res["KineticPrimaryLight"] = Color.FromArgb("#0B4A4D");
            res["KineticAccent"] = Color.FromArgb("#16C7C7");
            res["KineticAccentLight"] = Color.FromArgb("#0B4A4D");

            res["KineticEmerald"] = Color.FromArgb("#27AE80");
            res["KineticIceBlue"] = Color.FromArgb("#16C7C7");
            res["KineticWarning"] = Color.FromArgb("#FF8A32");
            res["KineticCrimson"] = Color.FromArgb("#E65B5B");

            res["KineticText"] = Color.FromArgb("#F2F7F6");
            res["KineticTextSecondary"] = Color.FromArgb("#B5C8C6");
            res["KineticTextMuted"] = Color.FromArgb("#849391");
        }
        else
        {
            // Light DDX Fitness Palette (Primary Theme)
            res["KineticCanvas"] = Color.FromArgb("#F6F7F6");
            res["KineticSurface"] = Color.FromArgb("#FFFFFF");
            res["KineticWell"] = Color.FromArgb("#E8FAF8");
            res["KineticSurfaceHigh"] = Color.FromArgb("#DDF5F2");
            res["KineticBorder"] = Color.FromArgb("#E6ECEA");
            res["KineticBorderSubtle"] = Color.FromArgb("#E6ECEA");

            res["KineticVolt"] = Color.FromArgb("#06474A");
            res["KineticVoltMuted"] = Color.FromArgb("#073638");
            res["KineticVoltText"] = Color.FromArgb("#FFFFFF");
            res["KineticPrimaryLight"] = Color.FromArgb("#DDF5F2");
            res["KineticAccent"] = Color.FromArgb("#16C7C7");
            res["KineticAccentLight"] = Color.FromArgb("#E8FAF8");

            res["KineticEmerald"] = Color.FromArgb("#27AE80");
            res["KineticIceBlue"] = Color.FromArgb("#0A8789");
            res["KineticWarning"] = Color.FromArgb("#FF8A32");
            res["KineticCrimson"] = Color.FromArgb("#E65B5B");

            res["KineticText"] = Color.FromArgb("#102E2D");
            res["KineticTextSecondary"] = Color.FromArgb("#5E706E");
            res["KineticTextMuted"] = Color.FromArgb("#849391");
        }

        // Update Brushes
        res["KineticCanvasBrush"] = new SolidColorBrush((Color)res["KineticCanvas"]);
        res["KineticSurfaceBrush"] = new SolidColorBrush((Color)res["KineticSurface"]);
        res["KineticWellBrush"] = new SolidColorBrush((Color)res["KineticWell"]);
        res["KineticSurfaceHighBrush"] = new SolidColorBrush((Color)res["KineticSurfaceHigh"]);
        res["KineticPrimaryLightBrush"] = new SolidColorBrush((Color)res["KineticPrimaryLight"]);
        res["KineticBorderBrush"] = new SolidColorBrush((Color)res["KineticBorder"]);
        res["KineticBorderSubtleBrush"] = new SolidColorBrush((Color)res["KineticBorderSubtle"]);
        res["KineticVoltBrush"] = new SolidColorBrush((Color)res["KineticVolt"]);
        res["KineticVoltMutedBrush"] = new SolidColorBrush((Color)res["KineticVoltMuted"]);
        res["KineticAccentBrush"] = new SolidColorBrush((Color)res["KineticAccent"]);
        res["KineticAccentLightBrush"] = new SolidColorBrush((Color)res["KineticAccentLight"]);
        res["KineticEmeraldBrush"] = new SolidColorBrush((Color)res["KineticEmerald"]);
        res["KineticIceBlueBrush"] = new SolidColorBrush((Color)res["KineticIceBlue"]);
        res["KineticWarningBrush"] = new SolidColorBrush((Color)res["KineticWarning"]);
        res["KineticCrimsonBrush"] = new SolidColorBrush((Color)res["KineticCrimson"]);
        res["KineticTextBrush"] = new SolidColorBrush((Color)res["KineticText"]);
        res["KineticTextSecondaryBrush"] = new SolidColorBrush((Color)res["KineticTextSecondary"]);
        res["KineticTextMutedBrush"] = new SolidColorBrush((Color)res["KineticTextMuted"]);

#if ANDROID
        UpdateAndroidSystemBars(dark);
#elif WINDOWS
        UpdateWindowsTitleBar(dark);
#endif

        ThemeChanged?.Invoke(dark);
    }

#if ANDROID
    private static void UpdateAndroidSystemBars(bool isDark)
    {
        try
        {
            var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
            if (activity == null) return;

            activity.RunOnUiThread(() =>
            {
                try
                {
                    var window = activity.Window;
                    if (window == null) return;

                    window.AddFlags(Android.Views.WindowManagerFlags.DrawsSystemBarBackgrounds);
                    window.ClearFlags(Android.Views.WindowManagerFlags.TranslucentStatus);

                    var barColor = isDark
                        ? Android.Graphics.Color.ParseColor("#042325")
                        : Android.Graphics.Color.ParseColor("#F6F7F6");

#pragma warning disable CA1422
                    window.SetStatusBarColor(barColor);
                    window.SetNavigationBarColor(barColor);
#pragma warning restore CA1422

                    var insetsController = AndroidX.Core.View.WindowCompat.GetInsetsController(window, window.DecorView);
                    if (insetsController != null)
                    {
                        insetsController.AppearanceLightStatusBars = !isDark;
                        insetsController.AppearanceLightNavigationBars = !isDark;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[ThemeService] Android insets update error: {ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ThemeService] Android system bars update error: {ex.Message}");
        }
    }
#endif

#if WINDOWS
    private static void UpdateWindowsTitleBar(bool isDark)
    {
        try
        {
            var window = Application.Current?.Windows?.FirstOrDefault();
            if (window != null)
            {
                App.ApplyWindowsTitleBar(window, isDark);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ThemeService] Windows title bar update error: {ex.Message}");
        }
    }
#endif
}
