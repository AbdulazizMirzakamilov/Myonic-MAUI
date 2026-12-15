using System.Globalization;
using Myonic.Core.Calendar;
using Myonic.Services;

namespace Myonic.Converters;

public static class CalendarThemeHelper
{
    internal static readonly Color FallbackVoltDark = Color.FromArgb("#16C7C7");
    internal static readonly Color FallbackVoltLight = Color.FromArgb("#06474A");
    internal static readonly Color FallbackWellDark = Color.FromArgb("#0B4A4D");
    internal static readonly Color FallbackWellLight = Color.FromArgb("#E8FAF8");
    internal static readonly Color FallbackVoltTextDark = Color.FromArgb("#042325");
    internal static readonly Color FallbackVoltTextLight = Colors.White;
    internal static readonly Color FallbackTextDark = Color.FromArgb("#F2F7F6");
    internal static readonly Color FallbackTextLight = Color.FromArgb("#102E2D");
    internal static readonly Color FallbackTextSecDark = Color.FromArgb("#B5C8C6");
    internal static readonly Color FallbackTextSecLight = Color.FromArgb("#5E706E");
    internal static readonly Color FallbackBorderDark = Color.FromArgb("#165A5D");
    internal static readonly Color FallbackBorderLight = Color.FromArgb("#E6ECEA");
    internal static readonly Color FallbackEmerald = Color.FromArgb("#27AE80");

    internal static readonly SolidColorBrush FallbackVoltBrushDark = new(FallbackVoltDark);
    internal static readonly SolidColorBrush FallbackVoltBrushLight = new(FallbackVoltLight);
    internal static readonly SolidColorBrush FallbackBorderBrushDark = new(FallbackBorderDark);
    internal static readonly SolidColorBrush FallbackBorderBrushLight = new(FallbackBorderLight);

    public static bool IsDark()
    {
        var themeService = IPlatformApplication.Current?.Services?.GetService<IThemeService>();
        if (themeService != null)
        {
            return themeService.IsDark;
        }

        var app = Application.Current;
        if (app?.UserAppTheme == AppTheme.Dark) return true;
        if (app?.UserAppTheme == AppTheme.Light) return false;
        return app?.RequestedTheme == AppTheme.Dark;
    }

    public static Color GetThemeColor(string key, Color fallback)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var val) == true && val is Color c)
        {
            return c;
        }
        return fallback;
    }

    public static Brush GetThemeBrush(string brushKey, string colorKey, Brush fallbackBrush, Color fallbackColor)
    {
        var resources = Application.Current?.Resources;
        if (resources != null)
        {
            if (resources.TryGetValue(brushKey, out var brushVal) && brushVal is Brush b)
                return b;
            if (resources.TryGetValue(colorKey, out var colorVal) && colorVal is Color c)
                return new SolidColorBrush(c);
        }
        return fallbackBrush;
    }
}

public class DayBgColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isSelected = value is true;
        bool isDark = CalendarThemeHelper.IsDark();

        return isSelected
            ? CalendarThemeHelper.GetThemeColor("KineticVolt", isDark ? CalendarThemeHelper.FallbackVoltDark : CalendarThemeHelper.FallbackVoltLight)
            : CalendarThemeHelper.GetThemeColor("KineticWell", isDark ? CalendarThemeHelper.FallbackWellDark : CalendarThemeHelper.FallbackWellLight);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class DayTextColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isSelected = value is true;
        bool isDark = CalendarThemeHelper.IsDark();

        return isSelected
            ? CalendarThemeHelper.GetThemeColor("KineticVoltText", isDark ? CalendarThemeHelper.FallbackVoltTextDark : CalendarThemeHelper.FallbackVoltTextLight)
            : CalendarThemeHelper.GetThemeColor("KineticText", isDark ? CalendarThemeHelper.FallbackTextDark : CalendarThemeHelper.FallbackTextLight);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class DayTextMutedColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isSelected = value is true;
        bool isDark = CalendarThemeHelper.IsDark();

        if (isSelected)
        {
            return CalendarThemeHelper.GetThemeColor("KineticVoltText", isDark ? CalendarThemeHelper.FallbackVoltTextDark : CalendarThemeHelper.FallbackVoltTextLight);
        }

        return CalendarThemeHelper.GetThemeColor("KineticTextSecondary", isDark ? CalendarThemeHelper.FallbackTextSecDark : CalendarThemeHelper.FallbackTextSecLight);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class DayStrokeColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isSelected = value is true;
        bool isDark = CalendarThemeHelper.IsDark();

        if (targetType == typeof(Brush) || targetType == typeof(object))
        {
            return isSelected
                ? CalendarThemeHelper.GetThemeBrush("KineticVoltBrush", "KineticVolt",
                    isDark ? CalendarThemeHelper.FallbackVoltBrushDark : CalendarThemeHelper.FallbackVoltBrushLight,
                    isDark ? CalendarThemeHelper.FallbackVoltDark : CalendarThemeHelper.FallbackVoltLight)
                : CalendarThemeHelper.GetThemeBrush("KineticBorderBrush", "KineticBorder",
                    isDark ? CalendarThemeHelper.FallbackBorderBrushDark : CalendarThemeHelper.FallbackBorderBrushLight,
                    isDark ? CalendarThemeHelper.FallbackBorderDark : CalendarThemeHelper.FallbackBorderLight);
        }

        return isSelected
            ? CalendarThemeHelper.GetThemeColor("KineticVolt", isDark ? CalendarThemeHelper.FallbackVoltDark : CalendarThemeHelper.FallbackVoltLight)
            : CalendarThemeHelper.GetThemeColor("KineticBorder", isDark ? CalendarThemeHelper.FallbackBorderDark : CalendarThemeHelper.FallbackBorderLight);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class SwitcherBgColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true) return Colors.Transparent;

        bool isDark = CalendarThemeHelper.IsDark();
        return CalendarThemeHelper.GetThemeColor("KineticVolt", isDark ? CalendarThemeHelper.FallbackVoltDark : CalendarThemeHelper.FallbackVoltLight);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class SwitcherTextColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isSelected = value is true;
        bool isDark = CalendarThemeHelper.IsDark();

        return isSelected
            ? CalendarThemeHelper.GetThemeColor("KineticVoltText", isDark ? CalendarThemeHelper.FallbackVoltTextDark : CalendarThemeHelper.FallbackVoltTextLight)
            : CalendarThemeHelper.GetThemeColor("KineticTextSecondary", isDark ? CalendarThemeHelper.FallbackTextSecDark : CalendarThemeHelper.FallbackTextSecLight);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class DayStrokeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? 1.5 : 1.0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class DayCompletedIconColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isSelected = value is true;
        bool isDark = CalendarThemeHelper.IsDark();

        if (isSelected)
        {
            return CalendarThemeHelper.GetThemeColor("KineticVoltText", isDark ? CalendarThemeHelper.FallbackVoltTextDark : CalendarThemeHelper.FallbackVoltTextLight);
        }

        return CalendarThemeHelper.GetThemeColor("KineticEmerald", CalendarThemeHelper.FallbackEmerald);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class MonthDayOpacityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? 1.0 : 0.35;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class IsNotNullOrEmptyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value == null) return false;
        if (value is string s) return !string.IsNullOrWhiteSpace(s);
        if (value is System.Collections.ICollection collection) return collection.Count > 0;
        if (value is System.Collections.IEnumerable enumerable)
        {
            var enumerator = enumerable.GetEnumerator();
            try
            {
                return enumerator.MoveNext();
            }
            finally
            {
                (enumerator as IDisposable)?.Dispose();
            }
        }
        return true;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class StatusColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        Color color;
        if (value is CalendarWorkoutStatus status)
        {
            color = status switch
            {
                CalendarWorkoutStatus.Completed => CalendarThemeHelper.GetThemeColor("KineticEmerald", Color.FromArgb("#27AE80")),
                CalendarWorkoutStatus.Planned => CalendarThemeHelper.GetThemeColor("KineticAccent", Color.FromArgb("#16C7C7")),
                CalendarWorkoutStatus.Missed => CalendarThemeHelper.GetThemeColor("KineticCrimson", Color.FromArgb("#E65B5B")),
                _ => CalendarThemeHelper.GetThemeColor("KineticTextMuted", Color.FromArgb("#849391"))
            };
        }
        else
        {
            color = CalendarThemeHelper.GetThemeColor("KineticTextMuted", Color.FromArgb("#849391"));
        }

        return targetType == typeof(Brush) || targetType == typeof(object)
            ? new SolidColorBrush(color)
            : color;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}
