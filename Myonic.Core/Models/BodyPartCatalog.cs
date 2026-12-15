namespace Myonic.Core.Models;

/// <summary>
/// Canonical body measurement metrics used by body-measurement goals.
/// Decouples business matching from localized UI strings while preserving
/// compatibility with historical Russian values stored in SQLite/JSON backups.
/// </summary>
public enum BodyPartMetric
{
    Biceps = 0,
    Chest = 1,
    Waist = 2,
    Hips = 3,
    Thigh = 4,
    Neck = 5,
    Calf = 6,
    BodyFatPercentage = 7
}

public static class BodyPartCatalog
{
    private sealed record Definition(BodyPartMetric Metric, string StorageKey, string DisplayName);

    private static readonly Definition[] Definitions =
    [
        new(BodyPartMetric.Biceps, "Biceps", "Бицепс"),
        new(BodyPartMetric.Chest, "Chest", "Грудь"),
        new(BodyPartMetric.Waist, "Waist", "Талия"),
        new(BodyPartMetric.Hips, "Hips", "Бёдра"),
        new(BodyPartMetric.Thigh, "Thigh", "Бедро"),
        new(BodyPartMetric.Neck, "Neck", "Шея"),
        new(BodyPartMetric.Calf, "Calf", "Икры"),
        new(BodyPartMetric.BodyFatPercentage, "BodyFatPercentage", "Процент жира")
    ];

    private static readonly Dictionary<BodyPartMetric, Definition> ByMetric =
        Definitions.ToDictionary(d => d.Metric);

    // Keys preserve distinction between "бёдра"/"бедра" (Hips) and "бедро" (Thigh) while normalizing 'ё' -> 'е'.
    private static readonly Dictionary<string, BodyPartMetric> Aliases = new(StringComparer.Ordinal)
    {
        ["biceps"] = BodyPartMetric.Biceps,
        ["бицепс"] = BodyPartMetric.Biceps,

        ["chest"] = BodyPartMetric.Chest,
        ["грудь"] = BodyPartMetric.Chest,

        ["waist"] = BodyPartMetric.Waist,
        ["талия"] = BodyPartMetric.Waist,

        ["hips"] = BodyPartMetric.Hips,
        ["бедра"] = BodyPartMetric.Hips,
        ["таз"] = BodyPartMetric.Hips,

        ["thigh"] = BodyPartMetric.Thigh,
        ["бедро"] = BodyPartMetric.Thigh,
        ["квадрицепс"] = BodyPartMetric.Thigh,

        ["neck"] = BodyPartMetric.Neck,
        ["шея"] = BodyPartMetric.Neck,

        ["calf"] = BodyPartMetric.Calf,
        ["calves"] = BodyPartMetric.Calf,
        ["икры"] = BodyPartMetric.Calf,
        ["икра"] = BodyPartMetric.Calf,
        ["голень"] = BodyPartMetric.Calf,

        ["bodyfatpercentage"] = BodyPartMetric.BodyFatPercentage,
        ["body_fat_percentage"] = BodyPartMetric.BodyFatPercentage,
        ["bodyfat"] = BodyPartMetric.BodyFatPercentage,
        ["body_fat"] = BodyPartMetric.BodyFatPercentage,
        ["процент жира"] = BodyPartMetric.BodyFatPercentage,
        ["жир"] = BodyPartMetric.BodyFatPercentage
    };

    public static IReadOnlyList<BodyPartMetric> All { get; } = Definitions.Select(d => d.Metric).ToArray();

    public static string GetStorageKey(BodyPartMetric metric) =>
        ByMetric.TryGetValue(metric, out var def) ? def.StorageKey : metric.ToString();

    public static string GetDisplayName(BodyPartMetric metric) =>
        ByMetric.TryGetValue(metric, out var def) ? def.DisplayName : metric.ToString();

    public static string GetDisplayName(string? storedOrDisplay)
    {
        if (TryParse(storedOrDisplay, out var metric))
        {
            return GetDisplayName(metric);
        }

        return string.IsNullOrWhiteSpace(storedOrDisplay) ? "Замер тела" : storedOrDisplay.Trim();
    }

    public static bool TryParse(string? rawValue, out BodyPartMetric metric)
    {
        metric = default;
        if (string.IsNullOrWhiteSpace(rawValue))
            return false;

        var normalized = rawValue.Trim().ToLowerInvariant().Replace('ё', 'е');
        return Aliases.TryGetValue(normalized, out metric);
    }

    public static double? ExtractValue(BodyMeasurement measurement, BodyPartMetric metric)
    {
        ArgumentNullException.ThrowIfNull(measurement);

        return metric switch
        {
            BodyPartMetric.Biceps => measurement.BicepsCm,
            BodyPartMetric.Chest => measurement.ChestCm,
            BodyPartMetric.Waist => measurement.WaistCm,
            BodyPartMetric.Hips => measurement.HipsCm,
            BodyPartMetric.Thigh => measurement.ThighCm,
            BodyPartMetric.Neck => measurement.NeckCm,
            BodyPartMetric.Calf => measurement.CalfCm,
            BodyPartMetric.BodyFatPercentage => measurement.BodyFatPercentage,
            _ => null
        };
    }

    public static double? ExtractLatestValue(IEnumerable<BodyMeasurement> orderedMeasurements, string? bodyPart)
    {
        ArgumentNullException.ThrowIfNull(orderedMeasurements);

        if (!TryParse(bodyPart, out var metric))
            return null;

        foreach (var measurement in orderedMeasurements)
        {
            var value = ExtractValue(measurement, metric);
            if (value.HasValue)
            {
                return value;
            }
        }

        return null;
    }
}
