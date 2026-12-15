namespace Myonic.Core.Time;

/// <summary>
/// Единые правила нормализации DateTime:
/// - Метки времени (StartedAt, FinishedAt, CompletedAt, AchievedAt, CreatedAt) всегда хранятся и читаются как UTC.
/// - Календарные даты (ScheduledWorkout.Date/OriginalDate, BodyMeasurement.Date, Goal.TargetDate)
///   нормализуются к 00:00:00 с DateTimeKind.Unspecified без смещения часовым поясом.
/// </summary>
public static class DateTimeNormalization
{
    /// <summary>
    /// Преобразует пользовательскую или внешнюю метку времени к UTC перед сохранением.
    /// Значения с DateTimeKind.Unspecified считаются уже представленными в UTC (как при чтении из SQLite/v1 JSON).
    /// </summary>
    public static DateTime NormalizeInputToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    public static DateTime? NormalizeInputToUtc(DateTime? value)
        => value.HasValue ? NormalizeInputToUtc(value.Value) : null;

    /// <summary>
    /// Восстанавливает DateTimeKind.Utc для меток времени, прочитанных из SQLite
    /// (где storeDateTimeAsTicks: false сбрасывает Kind в Unspecified).
    /// </summary>
    public static DateTime NormalizeStorageToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    public static DateTime? NormalizeStorageToUtc(DateTime? value)
        => value.HasValue ? NormalizeStorageToUtc(value.Value) : null;

    /// <summary>
    /// Переводит хранимую метку времени (UTC или Unspecified как UTC) в локальное время для отображения.
    /// </summary>
    public static DateTime ToLocalDisplayTime(DateTime value)
        => NormalizeStorageToUtc(value).ToLocalTime();

    /// <summary>
    /// Нормализует календарную дату (только год-месяц-день, 00:00:00, DateTimeKind.Unspecified).
    /// </summary>
    public static DateTime NormalizeCalendarDate(DateTime value)
        => DateTime.SpecifyKind(value.Date, DateTimeKind.Unspecified);

    public static DateTime? NormalizeCalendarDate(DateTime? value)
        => value.HasValue ? NormalizeCalendarDate(value.Value) : null;

    /// <summary>
    /// Преобразует нижнюю или верхнюю границу диапазона, переданную извне, в UTC.
    /// Незаданный (Unspecified) Kind интерпретируется как локальная дата/время календаря.
    /// </summary>
    public static DateTime NormalizeRangeBoundToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Local).ToUniversalTime()
    };
}
