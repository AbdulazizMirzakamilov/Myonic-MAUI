using System.Globalization;

namespace Myonic.Core.Formatting;

/// <summary>
/// Unified culture-invariant numeric parsing supporting both comma and dot decimal separators.
/// </summary>
public static class NumberParsingHelper
{
    public static bool TryParseDouble(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var normalized = text.Trim().Replace(',', '.');
        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            return false;

        if (double.IsNaN(parsed) || double.IsInfinity(parsed))
            return false;

        value = parsed;
        return true;
    }

    public static double ParseDoubleOrZero(string? text) =>
        TryParseDouble(text, out var value) ? value : 0;

    public static double? ParseNullableDouble(string? text) =>
        TryParseDouble(text, out var value) ? value : null;

    public static bool TryParsePositiveInt(string? text, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value > 0;
    }
}
