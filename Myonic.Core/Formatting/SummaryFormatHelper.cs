using Myonic.Core.Models;

namespace Myonic.Core.Formatting;

public static class SummaryFormatHelper
{
    public static string? FormatWeightDeltaDays(double deltaKg, int measurementsCount, int days = 30)
    {
        if (measurementsCount <= 1)
            return null;

        var sign = deltaKg >= 0 ? "+" : string.Empty;
        return $"{sign}{deltaKg:F1} кг ({days} дн)";
    }

    public static string FormatGoalProgressSummary(Goal goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return $"{goal.ProgressPercent}% ({goal.CurrentValue:F1} / {goal.TargetValue:F1})";
    }
}
