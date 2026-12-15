using Myonic.Core.Models;
using Myonic.Core.Time;
using SQLite;

namespace Myonic.Data.Repositories;

internal static class GoalSyncHelper
{
    public static void SyncAfterRecordMutation(SQLiteConnection conn, IEnumerable<int> exerciseIds)
    {
        var ids = exerciseIds.Where(id => id > 0).Distinct().ToHashSet();
        if (ids.Count == 0)
            return;

        var candidateGoals = conn.Table<Goal>()
            .Where(g => g.Type == GoalType.ExerciseWeight && g.Status != GoalStatus.Archived)
            .ToList()
            .Where(g => g.ExerciseId.HasValue && ids.Contains(g.ExerciseId.Value))
            .ToList();

        if (candidateGoals.Count == 0)
            return;

        var changed = ApplyBatchedSync(conn, candidateGoals, revertAchievedIfUnmet: true);
        foreach (var goal in changed)
        {
            conn.Update(goal);
        }
    }

    public static void SyncAfterMeasurementMutation(SQLiteConnection conn)
    {
        var candidateGoals = conn.Table<Goal>()
            .Where(g => (g.Type == GoalType.BodyWeight || g.Type == GoalType.BodyMeasurement)
                        && g.Status != GoalStatus.Archived)
            .ToList();

        if (candidateGoals.Count == 0)
            return;

        var changed = ApplyBatchedSync(conn, candidateGoals, revertAchievedIfUnmet: true);
        foreach (var goal in changed)
        {
            conn.Update(goal);
        }
    }

    public static void SyncAfterWorkoutSessionMutation(
        SQLiteConnection conn,
        IEnumerable<int> affectedExerciseIds,
        DateTime? sessionTimestampUtc = null)
    {
        var exIds = affectedExerciseIds.Where(id => id > 0).Distinct().ToHashSet();
        var monthStartLocal = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1, 0, 0, 0, DateTimeKind.Local);
        var monthStartUtc = monthStartLocal.ToUniversalTime();

        var includeCurrentMonthAchievedFrequency = !sessionTimestampUtc.HasValue
            || DateTimeNormalization.NormalizeStorageToUtc(sessionTimestampUtc.Value) >= monthStartUtc;

        var allNonArchived = conn.Table<Goal>()
            .Where(g => g.Status != GoalStatus.Archived)
            .ToList();

        var targets = new List<Goal>();
        foreach (var g in allNonArchived)
        {
            if (g.Type == GoalType.ExerciseWeight && g.ExerciseId.HasValue && exIds.Contains(g.ExerciseId.Value))
            {
                targets.Add(g);
            }
            else if (g.Type == GoalType.WorkoutsFrequency)
            {
                if (g.Status == GoalStatus.Active)
                {
                    targets.Add(g);
                }
                else if (g.Status == GoalStatus.Achieved
                         && includeCurrentMonthAchievedFrequency
                         && (!g.AchievedAt.HasValue || DateTimeNormalization.NormalizeStorageToUtc(g.AchievedAt.Value) >= monthStartUtc))
                {
                    targets.Add(g);
                }
            }
        }

        if (targets.Count == 0)
            return;

        var changed = ApplyBatchedSync(conn, targets, revertAchievedIfUnmet: true);
        foreach (var goal in changed)
        {
            conn.Update(goal);
        }
    }

    /// <summary>
    /// Батч-синхронизация прогресса для переданных целей за O(1) запросов к БД (без N+1).
    /// Возвращает список целей, чьё состояние изменилось.
    /// </summary>
    public static List<Goal> ApplyBatchedSync(
        SQLiteConnection db,
        IReadOnlyList<Goal> goals,
        bool revertAchievedIfUnmet = false)
    {
        var changedGoals = new List<Goal>();
        if (goals.Count == 0)
            return changedGoals;

        Dictionary<int, double>? exerciseMaxWeights = null;
        var exerciseIds = goals
            .Where(g => g.Type == GoalType.ExerciseWeight && g.ExerciseId is > 0)
            .Select(g => g.ExerciseId!.Value)
            .Distinct()
            .ToList();

        if (exerciseIds.Count > 0)
        {
            var placeholders = string.Join(",", Enumerable.Repeat("?", exerciseIds.Count));
            var args = new object[exerciseIds.Count + 1];
            args[0] = (int)RecordType.MaxWeight;
            for (int i = 0; i < exerciseIds.Count; i++)
            {
                args[i + 1] = exerciseIds[i];
            }

            var rows = db.Query<ExercisePrMaxRow>(
                $"""
                SELECT ExerciseId, MAX(Weight) AS MaxWeight
                FROM PersonalRecord
                WHERE Type = ? AND ExerciseId IN ({placeholders})
                GROUP BY ExerciseId
                """,
                args);

            exerciseMaxWeights = rows.ToDictionary(r => r.ExerciseId, r => r.MaxWeight);
        }

        List<BodyMeasurement>? recentMeasurements = null;
        if (goals.Any(g => g.Type == GoalType.BodyWeight || g.Type == GoalType.BodyMeasurement))
        {
            recentMeasurements = db.Table<BodyMeasurement>()
                .OrderByDescending(m => m.Date)
                .Take(20)
                .ToList();
        }

        int? sessionsThisMonth = null;
        if (goals.Any(g => g.Type == GoalType.WorkoutsFrequency))
        {
            var monthStartLocal = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1, 0, 0, 0, DateTimeKind.Local);
            var monthStartUtc = monthStartLocal.ToUniversalTime();
            sessionsThisMonth = db.Table<WorkoutSession>()
                .Where(s => s.FinishedAt != null && s.FinishedAt >= monthStartUtc)
                .Count();
        }

        foreach (var goal in goals)
        {
            bool changed = false;

            switch (goal.Type)
            {
                case GoalType.ExerciseWeight:
                    if (exerciseMaxWeights != null && goal.ExerciseId is > 0)
                    {
                        if (exerciseMaxWeights.TryGetValue(goal.ExerciseId.Value, out var maxWeight) && maxWeight > 0)
                        {
                            if (Math.Abs(goal.CurrentValue - maxWeight) > 0.01)
                            {
                                goal.CurrentValue = maxWeight;
                                changed = true;
                            }
                        }
                        else if (revertAchievedIfUnmet
                                 && (goal.CurrentValue > goal.StartValue || goal.Status == GoalStatus.Achieved))
                        {
                            if (Math.Abs(goal.CurrentValue - goal.StartValue) > 0.01)
                            {
                                goal.CurrentValue = goal.StartValue;
                                changed = true;
                            }
                        }
                    }
                    break;

                case GoalType.BodyWeight:
                    if (recentMeasurements != null)
                    {
                        var latestWeight = recentMeasurements.FirstOrDefault(m => m.WeightKg > 0);
                        if (latestWeight != null)
                        {
                            if (Math.Abs(goal.CurrentValue - latestWeight.WeightKg) > 0.01)
                            {
                                goal.CurrentValue = latestWeight.WeightKg;
                                changed = true;
                            }
                        }
                        else if (revertAchievedIfUnmet
                                 && (Math.Abs(goal.CurrentValue - goal.StartValue) > 0.01 || goal.Status == GoalStatus.Achieved))
                        {
                            if (Math.Abs(goal.CurrentValue - goal.StartValue) > 0.01)
                            {
                                goal.CurrentValue = goal.StartValue;
                                changed = true;
                            }
                        }
                    }
                    break;

                case GoalType.BodyMeasurement:
                    if (recentMeasurements != null)
                    {
                        double? val = BodyPartCatalog.ExtractLatestValue(recentMeasurements, goal.BodyPart);
                        if (val.HasValue)
                        {
                            if (Math.Abs(goal.CurrentValue - val.Value) > 0.01)
                            {
                                goal.CurrentValue = val.Value;
                                changed = true;
                            }
                        }
                        else if (revertAchievedIfUnmet
                                 && (Math.Abs(goal.CurrentValue - goal.StartValue) > 0.01 || goal.Status == GoalStatus.Achieved))
                        {
                            if (Math.Abs(goal.CurrentValue - goal.StartValue) > 0.01)
                            {
                                goal.CurrentValue = goal.StartValue;
                                changed = true;
                            }
                        }
                    }
                    break;

                case GoalType.WorkoutsFrequency:
                    if (sessionsThisMonth.HasValue && Math.Abs(goal.CurrentValue - sessionsThisMonth.Value) > 0.01)
                    {
                        goal.CurrentValue = sessionsThisMonth.Value;
                        changed = true;
                    }
                    break;
            }

            if (goal.IsTargetMet && goal.Status == GoalStatus.Active)
            {
                goal.Status = GoalStatus.Achieved;
                goal.AchievedAt = DateTime.UtcNow;
                changed = true;
            }
            else if (revertAchievedIfUnmet && !goal.IsTargetMet && goal.Status == GoalStatus.Achieved)
            {
                goal.Status = GoalStatus.Active;
                goal.AchievedAt = null;
                changed = true;
            }

            if (changed)
            {
                goal.CreatedAt = DateTimeNormalization.NormalizeStorageToUtc(goal.CreatedAt);
                goal.AchievedAt = DateTimeNormalization.NormalizeStorageToUtc(goal.AchievedAt);
                goal.TargetDate = DateTimeNormalization.NormalizeCalendarDate(goal.TargetDate);
                changedGoals.Add(goal);
            }
        }

        return changedGoals;
    }

    private sealed class ExercisePrMaxRow
    {
        public int ExerciseId { get; set; }
        public double MaxWeight { get; set; }
    }
}
