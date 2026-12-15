namespace Myonic.ViewModels;

internal static class WeekdayHelper
{
    public static readonly IReadOnlyList<string> ShortOptions =
        ["", "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс"];

    public static readonly IReadOnlyList<DayOfWeek> OrderedWeekDays =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday
    ];

    public static int ToIndex(DayOfWeek? day) => day switch
    {
        null => 0,
        DayOfWeek.Sunday => 7,
        var d => (int)d
    };

    public static string ToShortText(DayOfWeek? day) => ShortOptions[ToIndex(day)];

    public static string ToSchedulePhrase(DayOfWeek? day) => day switch
    {
        DayOfWeek.Monday => "Каждый понедельник",
        DayOfWeek.Tuesday => "Каждый вторник",
        DayOfWeek.Wednesday => "Каждую среду",
        DayOfWeek.Thursday => "Каждый четверг",
        DayOfWeek.Friday => "Каждую пятницу",
        DayOfWeek.Saturday => "Каждую субботу",
        DayOfWeek.Sunday => "Каждое воскресенье",
        _ => "Свободный график"
    };
}
