namespace Myonic.Core.Models;

/// <summary>
/// Минималистичный профиль пользователя (единственная запись с Id = 1).
/// Текущий вес хранится отдельно в истории BodyMeasurement.
/// </summary>
public class UserProfile
{
    public const int SingletonId = 1;
    public const string DefaultDisplayName = "Атлет Myonic";
    public const double MinHeightCm = 50.0;
    public const double MaxHeightCm = 260.0;
    public const double MinWeightKg = 20.0;
    public const double MaxWeightKg = 350.0;
    public const int MinBirthYear = 1900;

    public int Id { get; set; } = SingletonId;
    public string Name { get; set; } = string.Empty;
    public DateTime? BirthDate { get; set; }
    public double? HeightCm { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public string GetDisplayName() =>
        string.IsNullOrWhiteSpace(Name) ? DefaultDisplayName : Name.Trim();

    public string GetInitial()
    {
        var trimmed = Name?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            return char.ToUpperInvariant(trimmed[0]).ToString();
        }
        return "M";
    }

    public int? GetAge(DateTime? asOfDate = null)
    {
        if (!BirthDate.HasValue) return null;

        var reference = (asOfDate ?? DateTime.Today).Date;
        var birth = BirthDate.Value.Date;
        if (birth > reference) return null;

        var age = reference.Year - birth.Year;
        if (birth.Date > reference.AddYears(-age))
        {
            age--;
        }

        return age >= 0 ? age : null;
    }
}
