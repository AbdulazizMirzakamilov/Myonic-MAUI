using Myonic.Core.Calculators;
using Myonic.Core.Models;
using Myonic.Core.Time;
using SQLite;

namespace Myonic.Data.Repositories;

internal static class PersonalRecordRecalculator
{
    public static void RecalculateForExercises(SQLiteConnection conn, IEnumerable<int> exerciseIds)
    {
        var distinctIds = exerciseIds.Where(id => id > 0).Distinct().ToList();
        if (distinctIds.Count == 0)
            return;

        foreach (var exerciseId in distinctIds)
        {
            var exercise = conn.Find<Exercise>(exerciseId);
            if (exercise == null)
                continue;

            var remainingSets = conn.Query<SetCandidateRow>(
                """
                SELECT se.Id AS SetEntryId, se.Weight, se.Reps, se.CompletedAt
                FROM SetEntry se
                INNER JOIN WorkoutExercise we ON we.Id = se.WorkoutExerciseId
                WHERE we.ExerciseId = ? AND se.Weight > 0 AND se.Reps > 0
                """,
                exerciseId);

            if (remainingSets.Count == 0)
                continue;

            // 1. Восстанавливаем/пересчитываем MaxWeight, если лучший оставшийся подход превышает оставшиеся рекорды
            var bestWeightSet = remainingSets
                .OrderByDescending(s => s.Weight)
                .ThenByDescending(s => s.Reps)
                .ThenByDescending(s => s.CompletedAt)
                .First();

            var currentMaxWeightPr = conn.ExecuteScalar<double?>(
                "SELECT MAX(Weight) FROM PersonalRecord WHERE ExerciseId = ? AND Type = ?",
                exerciseId,
                (int)RecordType.MaxWeight);

            if (currentMaxWeightPr == null || bestWeightSet.Weight > currentMaxWeightPr.Value)
            {
                conn.Insert(new PersonalRecord
                {
                    ExerciseId = exerciseId,
                    Type = RecordType.MaxWeight,
                    Weight = bestWeightSet.Weight,
                    Reps = bestWeightSet.Reps,
                    AchievedAt = DateTimeNormalization.NormalizeStorageToUtc(bestWeightSet.CompletedAt),
                    SetEntryId = bestWeightSet.SetEntryId
                });
            }

            // 2. Для «Большой тройки» восстанавливаем/пересчитываем расчётный 1ПМ
            if (OneRepMaxCalculator.IsBigThree(exercise.Name))
            {
                SetCandidateRow? best1RmSet = null;
                double best1RmValue = 0;

                foreach (var s in remainingSets)
                {
                    var est1Rm = OneRepMaxCalculator.CalculateBigThreeAverage1Rm(s.Weight, s.Reps);
                    if (est1Rm > best1RmValue ||
                        (Math.Abs(est1Rm - best1RmValue) < 1e-6 && best1RmSet != null && s.CompletedAt > best1RmSet.CompletedAt))
                    {
                        best1RmValue = est1Rm;
                        best1RmSet = s;
                    }
                }

                if (best1RmSet != null && best1RmValue > 0)
                {
                    var currentBest1RmPr = conn.ExecuteScalar<double?>(
                        "SELECT MAX(Weight) FROM PersonalRecord WHERE ExerciseId = ? AND Type = ?",
                        exerciseId,
                        (int)RecordType.OneRepMax);

                    if (currentBest1RmPr == null || best1RmValue > currentBest1RmPr.Value)
                    {
                        conn.Insert(new PersonalRecord
                        {
                            ExerciseId = exerciseId,
                            Type = RecordType.OneRepMax,
                            Weight = best1RmValue,
                            Reps = best1RmSet.Reps,
                            AchievedAt = DateTimeNormalization.NormalizeStorageToUtc(best1RmSet.CompletedAt),
                            SetEntryId = best1RmSet.SetEntryId
                        });
                    }
                }
            }
        }
    }

    private sealed class SetCandidateRow
    {
        public int SetEntryId { get; set; }
        public double Weight { get; set; }
        public int Reps { get; set; }
        public DateTime CompletedAt { get; set; }
    }
}
