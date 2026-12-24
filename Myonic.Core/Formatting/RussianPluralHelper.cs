namespace Myonic.Core.Formatting;

public static class RussianPluralHelper
{
    public static string Format(int count, string one, string few, string many)
    {
        var abs = Math.Abs(count);
        var mod100 = abs % 100;
        var mod10 = abs % 10;

        string word;
        if (mod100 is >= 11 and <= 19)
            word = many;
        else if (mod10 == 1)
            word = one;
        else if (mod10 is >= 2 and <= 4)
            word = few;
        else
            word = many;

        return $"{count} {word}";
    }

    public static string Workouts(int count) => Format(count, "тренировка", "тренировки", "тренировок");
    public static string Exercises(int count) => Format(count, "упражнение", "упражнения", "упражнений");
    public static string Sets(int count) => Format(count, "подход", "подхода", "подходов");
    public static string Days(int count) => Format(count, "день", "дня", "дней");
    public static string Measurements(int count) => Format(count, "замер", "замера", "замеров");
    public static string ActiveGoals(int count) => Format(count, "активная цель", "активные цели", "активных целей");
    public static string Years(int count) => Format(count, "год", "года", "лет");
}
