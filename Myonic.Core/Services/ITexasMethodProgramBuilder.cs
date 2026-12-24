using Myonic.Core.Programs;

namespace Myonic.Core.Services;

public interface ITexasMethodProgramBuilder
{
    /// <summary>
    /// Создаёт одну целостную циклическую программу «Техасский Метод» (3 дня, выбранная стартовая неделя)
    /// либо обновляет существующую программу по existingProgramId без создания дублей.
    /// </summary>
    Task<int> CreateOrUpdateCycleProgramAsync(
        TexasMethodOptions options,
        int startWeekIndex = 1,
        int? existingProgramId = null);

    /// <summary>
    /// Переключает существующую программу-цикл на указанную неделю и пересчитывает веса в её 3 днях,
    /// не затрагивая историю уже выполненных тренировок.
    /// </summary>
    Task<TexasWeekPlan> SetCycleWeekAsync(int programId, int weekIndex);
}
