namespace Myonic.Core.Models;

/// <summary>
/// Состояние циклической программы (например, «Техасский Метод» 12+3 недели),
/// привязанной 1:1 к TrainingProgram. Сами 3 дня программы обновляются на месте
/// при переключении недели, без дублирования тренировок и без влияния на историю.
/// </summary>
public class ProgramCycle
{
    public const string TexasMethodType = "TexasMethod";

    public int Id { get; set; }
    public int ProgramId { get; set; }
    public string CycleType { get; set; } = TexasMethodType;
    public int CurrentWeekIndex { get; set; } = 1;
    public int TotalWeeks { get; set; } = 12;
    public string ConfigJson { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
