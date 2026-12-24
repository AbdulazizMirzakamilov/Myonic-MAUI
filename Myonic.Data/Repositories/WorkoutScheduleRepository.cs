using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Time;
using SQLite;

namespace Myonic.Data.Repositories;

public sealed class WorkoutScheduleRepository : IWorkoutScheduleRepository
{
    private readonly MyonicDatabase _database;

    public WorkoutScheduleRepository(MyonicDatabase database) => _database = database;

    public async Task<IReadOnlyList<PlannedWorkoutSummary>> GetPlannedWorkoutsForDateAsync(DateTime date)
    {
        var targetDate = DateTimeNormalization.NormalizeCalendarDate(date);
        await EnsureScheduledWorkoutsForRangeAsync(targetDate, targetDate);

        return await _database.ReadTransactionAsync(db =>
        {
            var dayOfWeek = targetDate.DayOfWeek;
            var hasActive = HasActiveProgram(db);
            var activeFilter = hasActive ? " AND p.IsActive = 1" : string.Empty;

            // Один запрос на ScheduledWorkout вместо трёх отдельных (Planned + MovedAway + Cancelled)
            var relatedEntries = db.Query<ScheduledWorkout>(
                $"""
                SELECT sw.* FROM ScheduledWorkout sw
                INNER JOIN ProgramWorkout pw ON pw.Id = sw.ProgramWorkoutId
                INNER JOIN TrainingProgram p ON p.Id = pw.ProgramId
                WHERE (sw.Date = ? OR sw.OriginalDate = ?)
                  AND p.IsArchived = 0{activeFilter}
                """,
                targetDate, targetDate);

            var scheduledMap = new Dictionary<int, ScheduledWorkout>();
            var movedAwayIds = new HashSet<int>();
            var cancelledIds = new HashSet<int>();

            foreach (var sw in relatedEntries)
            {
                var swDate = DateTimeNormalization.NormalizeCalendarDate(sw.Date);
                var swOrig = DateTimeNormalization.NormalizeCalendarDate(sw.OriginalDate);

                if (swDate == targetDate)
                {
                    if (sw.Status == ScheduledWorkoutStatus.Cancelled)
                    {
                        cancelledIds.Add(sw.ProgramWorkoutId);
                    }
                    else
                    {
                        scheduledMap.TryAdd(sw.ProgramWorkoutId, sw);
                    }
                }
                else if (swOrig == targetDate)
                {
                    movedAwayIds.Add(sw.ProgramWorkoutId);
                }
            }

            // Program workouts matching DefaultDayOfWeek (only from non-archived programs, and active if one is selected)
            var defaultDayWorkouts = db.Query<ProgramWorkout>(
                $"""
                SELECT pw.* FROM ProgramWorkout pw
                INNER JOIN TrainingProgram p ON p.Id = pw.ProgramId
                WHERE pw.DefaultDayOfWeek = ? AND p.IsArchived = 0{activeFilter}
                """, (int)dayOfWeek);

            var matchedWorkoutIds = new HashSet<int>(scheduledMap.Keys);
            foreach (var dw in defaultDayWorkouts)
            {
                if (!movedAwayIds.Contains(dw.Id) && !cancelledIds.Contains(dw.Id))
                {
                    matchedWorkoutIds.Add(dw.Id);
                }
            }

            var summaries = BuildSummaries(db, matchedWorkoutIds);
            var result = new List<PlannedWorkoutSummary>(summaries.Count);
            foreach (var workoutId in matchedWorkoutIds)
            {
                if (summaries.TryGetValue(workoutId, out var summary))
                {
                    summary.ScheduledDate = targetDate;
                    if (scheduledMap.TryGetValue(workoutId, out var sw))
                    {
                        summary.ScheduledWorkoutId = sw.Id;
                        summary.OriginalDate = DateTimeNormalization.NormalizeCalendarDate(sw.OriginalDate);
                        summary.Status = sw.Status;
                    }
                    else
                    {
                        summary.OriginalDate = targetDate;
                    }
                    result.Add(summary);
                }
            }

            return (IReadOnlyList<PlannedWorkoutSummary>)result;
        });
    }

    public async Task<IReadOnlyList<PlannedWorkoutSummary>> GetAllAvailableProgramWorkoutsAsync()
    {
        return await _database.ReadTransactionAsync(db =>
        {
            var workouts = db.Query<ProgramWorkout>(
                """
                SELECT pw.* FROM ProgramWorkout pw
                INNER JOIN TrainingProgram p ON p.Id = pw.ProgramId
                WHERE p.IsArchived = 0
                ORDER BY pw.ProgramId, pw."Order"
                """);

            var summaries = BuildSummaries(db, workouts.Select(w => w.Id));
            var result = new List<PlannedWorkoutSummary>(workouts.Count);
            foreach (var w in workouts)
            {
                if (summaries.TryGetValue(w.Id, out var summary))
                    result.Add(summary);
            }

            return (IReadOnlyList<PlannedWorkoutSummary>)result;
        });
    }

    public async Task<(IReadOnlySet<DayOfWeek> DefaultDays, IReadOnlySet<DateTime> ScheduledDates)> GetPlannedDayIndicatorsForWeekAsync(DateTime fromDate, DateTime toDate)
    {
        var start = DateTimeNormalization.NormalizeCalendarDate(fromDate);
        var end = DateTimeNormalization.NormalizeCalendarDate(toDate);
        if (start > end) (start, end) = (end, start);

        await EnsureScheduledWorkoutsForRangeAsync(start, end);

        return await _database.ReadTransactionAsync(db =>
        {
            var hasActive = HasActiveProgram(db);
            var activeFilter = hasActive ? " AND p.IsActive = 1" : string.Empty;

            var defaultDaysRaw = db.ExecuteScalar<string>(
                $"""
                SELECT GROUP_CONCAT(DISTINCT pw.DefaultDayOfWeek)
                FROM ProgramWorkout pw
                INNER JOIN TrainingProgram p ON p.Id = pw.ProgramId
                WHERE pw.DefaultDayOfWeek IS NOT NULL AND p.IsArchived = 0{activeFilter}
                """);

            var defaultDays = new HashSet<DayOfWeek>();
            if (!string.IsNullOrEmpty(defaultDaysRaw))
            {
                foreach (var part in defaultDaysRaw.Split(','))
                {
                    if (int.TryParse(part, out var val))
                        defaultDays.Add((DayOfWeek)val);
                }
            }

            var scheduled = db.Query<ScheduledWorkout>(
                $"""
                SELECT sw.* FROM ScheduledWorkout sw
                INNER JOIN ProgramWorkout pw ON pw.Id = sw.ProgramWorkoutId
                INNER JOIN TrainingProgram p ON p.Id = pw.ProgramId
                WHERE sw.Date >= ? AND sw.Date <= ?
                  AND sw.Status != ?
                  AND p.IsArchived = 0{activeFilter}
                """,
                start, end, (int)ScheduledWorkoutStatus.Cancelled);

            var scheduledDates = new HashSet<DateTime>(
                scheduled.Select(s => DateTimeNormalization.NormalizeCalendarDate(s.Date)));

            return ((IReadOnlySet<DayOfWeek>)defaultDays, (IReadOnlySet<DateTime>)scheduledDates);
        });
    }

    public async Task<(IReadOnlySet<DateTime> MovedAwayDates, IReadOnlySet<DateTime> CancelledDates)> GetScheduleOverridesForRangeAsync(DateTime fromDate, DateTime toDate)
    {
        var start = DateTimeNormalization.NormalizeCalendarDate(fromDate);
        var end = DateTimeNormalization.NormalizeCalendarDate(toDate);
        if (start > end) (start, end) = (end, start);

        return await _database.ReadAsync(async db =>
        {
            var entries = await db.QueryAsync<ScheduledWorkout>(
                """
                SELECT * FROM ScheduledWorkout
                WHERE (OriginalDate >= ? AND OriginalDate <= ?)
                   OR (Date >= ? AND Date <= ? AND Status = ?)
                """,
                start, end, start, end, (int)ScheduledWorkoutStatus.Cancelled);

            var movedAwayDates = new HashSet<DateTime>();
            var cancelledDates = new HashSet<DateTime>();

            foreach (var entry in entries)
            {
                var entryDate = DateTimeNormalization.NormalizeCalendarDate(entry.Date);
                var entryOrig = DateTimeNormalization.NormalizeCalendarDate(entry.OriginalDate);

                if (entryOrig.HasValue && entryOrig.Value >= start && entryOrig.Value <= end && entryDate != entryOrig.Value)
                {
                    movedAwayDates.Add(entryOrig.Value);
                }

                if (entry.Status == ScheduledWorkoutStatus.Cancelled && entryDate >= start && entryDate <= end)
                {
                    cancelledDates.Add(entryDate);
                }
            }

            return ((IReadOnlySet<DateTime>)movedAwayDates, (IReadOnlySet<DateTime>)cancelledDates);
        });
    }

    public async Task<IReadOnlySet<DateTime>> GetActiveScheduledDatesForRangeAsync(DateTime fromDate, DateTime toDate)
    {
        var start = DateTimeNormalization.NormalizeCalendarDate(fromDate);
        var end = DateTimeNormalization.NormalizeCalendarDate(toDate);
        if (start > end) (start, end) = (end, start);

        // Один проход: читаем и проверяем, нужно ли догенерировать расписание, не захватывая _writeLock вхолостую
        var (needsInsert, activeDates) = await _database.ReadTransactionAsync(db =>
        {
            var missing = ComputeMissingSchedules(db, start, end);
            if (missing.Count > 0)
            {
                return (true, (IReadOnlySet<DateTime>)Array.Empty<DateTime>().ToHashSet());
            }

            var activeFilter = HasActiveProgram(db) ? " AND p.IsActive = 1" : string.Empty;
            var dates = db.QueryScalars<DateTime>(
                $"""
                SELECT DISTINCT sw.Date FROM ScheduledWorkout sw
                INNER JOIN ProgramWorkout pw ON pw.Id = sw.ProgramWorkoutId
                INNER JOIN TrainingProgram p ON p.Id = pw.ProgramId
                WHERE sw.Date >= ? AND sw.Date <= ?
                  AND sw.Status = ?
                  AND p.IsArchived = 0{activeFilter}
                """,
                start, end, (int)ScheduledWorkoutStatus.Planned)
                .Select(DateTimeNormalization.NormalizeCalendarDate)
                .ToHashSet();

            return (false, (IReadOnlySet<DateTime>)dates);
        });

        if (!needsInsert)
        {
            return activeDates;
        }

        // Только если действительно есть недостающие дни — входим в _writeLock, догенерируем и возвращаем даты за 1 транзакцию
        return await _database.WriteAsync(conn =>
        {
            var toInsert = ComputeMissingSchedules(conn, start, end);
            if (toInsert.Count > 0)
            {
                conn.InsertAll(toInsert);
            }

            var activeFilter = HasActiveProgram(conn) ? " AND p.IsActive = 1" : string.Empty;
            return (IReadOnlySet<DateTime>)conn.QueryScalars<DateTime>(
                $"""
                SELECT DISTINCT sw.Date FROM ScheduledWorkout sw
                INNER JOIN ProgramWorkout pw ON pw.Id = sw.ProgramWorkoutId
                INNER JOIN TrainingProgram p ON p.Id = pw.ProgramId
                WHERE sw.Date >= ? AND sw.Date <= ?
                  AND sw.Status = ?
                  AND p.IsArchived = 0{activeFilter}
                """,
                start, end, (int)ScheduledWorkoutStatus.Planned)
                .Select(DateTimeNormalization.NormalizeCalendarDate)
                .ToHashSet();
        });
    }

    public Task<ScheduledWorkout> RescheduleWorkoutAsync(int programWorkoutId, DateTime originalDate, DateTime newDate)
    {
        var orig = DateTimeNormalization.NormalizeCalendarDate(originalDate);
        var target = DateTimeNormalization.NormalizeCalendarDate(newDate);

        return _database.WriteAsync(conn =>
        {
            var existing = conn.Table<ScheduledWorkout>()
                .Where(sw => sw.ProgramWorkoutId == programWorkoutId && (sw.Date == orig || sw.OriginalDate == orig))
                .FirstOrDefault();

            var conflictingTarget = conn.Table<ScheduledWorkout>()
                .Where(sw => sw.ProgramWorkoutId == programWorkoutId && sw.Date == target)
                .FirstOrDefault();

            if (existing != null)
            {
                if (conflictingTarget != null && conflictingTarget.Id != existing.Id)
                {
                    conn.Execute(
                        "UPDATE WorkoutSession SET ScheduledWorkoutId = ? WHERE ScheduledWorkoutId = ?",
                        conflictingTarget.Id,
                        existing.Id);

                    conflictingTarget.OriginalDate = existing.OriginalDate.HasValue
                        ? DateTimeNormalization.NormalizeCalendarDate(existing.OriginalDate.Value)
                        : orig;
                    conflictingTarget.Date = target;
                    conflictingTarget.Status = ScheduledWorkoutStatus.Planned;

                    conn.Delete(existing);
                    conn.Update(conflictingTarget);
                    NormalizeEntity(conflictingTarget);
                    return conflictingTarget;
                }

                existing.OriginalDate = existing.OriginalDate.HasValue
                    ? DateTimeNormalization.NormalizeCalendarDate(existing.OriginalDate.Value)
                    : orig;
                existing.Date = target;
                existing.Status = ScheduledWorkoutStatus.Planned;
                conn.Update(existing);
                NormalizeEntity(existing);
                return existing;
            }

            if (conflictingTarget != null)
            {
                conflictingTarget.OriginalDate ??= orig;
                conflictingTarget.Status = ScheduledWorkoutStatus.Planned;
                conn.Update(conflictingTarget);
                NormalizeEntity(conflictingTarget);
                return conflictingTarget;
            }

            var newEntry = new ScheduledWorkout
            {
                ProgramWorkoutId = programWorkoutId,
                OriginalDate = orig,
                Date = target,
                Status = ScheduledWorkoutStatus.Planned
            };
            conn.Insert(newEntry);
            NormalizeEntity(newEntry);
            return newEntry;
        });
    }

    public Task<ScheduledWorkout> ScheduleWorkoutAsync(int programWorkoutId, DateTime targetDate)
    {
        var target = DateTimeNormalization.NormalizeCalendarDate(targetDate);

        return _database.WriteAsync(conn =>
        {
            var existing = conn.Table<ScheduledWorkout>()
                .Where(sw => sw.ProgramWorkoutId == programWorkoutId && sw.Date == target)
                .FirstOrDefault();

            if (existing != null)
            {
                existing.Date = target;
                existing.Status = ScheduledWorkoutStatus.Planned;
                conn.Update(existing);
                NormalizeEntity(existing);
                return existing;
            }

            var entry = new ScheduledWorkout
            {
                ProgramWorkoutId = programWorkoutId,
                Date = target,
                OriginalDate = target,
                Status = ScheduledWorkoutStatus.Planned
            };
            conn.Insert(entry);
            NormalizeEntity(entry);
            return entry;
        });
    }

    public Task CancelScheduledWorkoutAsync(int programWorkoutId, DateTime date)
    {
        var target = DateTimeNormalization.NormalizeCalendarDate(date);

        return _database.WriteAsync(conn =>
        {
            var existing = conn.Table<ScheduledWorkout>()
                .Where(sw => sw.ProgramWorkoutId == programWorkoutId && (sw.Date == target || sw.OriginalDate == target))
                .FirstOrDefault();

            if (existing != null)
            {
                existing.Status = ScheduledWorkoutStatus.Cancelled;
                conn.Update(existing);
            }
            else
            {
                var cancelled = new ScheduledWorkout
                {
                    ProgramWorkoutId = programWorkoutId,
                    Date = target,
                    OriginalDate = target,
                    Status = ScheduledWorkoutStatus.Cancelled
                };
                conn.Insert(cancelled);
            }
        });
    }

    public async Task EnsureScheduledWorkoutsForRangeAsync(DateTime fromDate, DateTime toDate)
    {
        var start = DateTimeNormalization.NormalizeCalendarDate(fromDate);
        var end = DateTimeNormalization.NormalizeCalendarDate(toDate);
        if (start > end) (start, end) = (end, start);

        // Быстрая read-only проверка: если расписание за период уже сгенерировано, не захватываем _writeLock
        bool hasMissing = await _database.ReadTransactionAsync(db => ComputeMissingSchedules(db, start, end).Count > 0);
        if (!hasMissing)
        {
            return;
        }

        await _database.WriteAsync(conn =>
        {
            var toInsert = ComputeMissingSchedules(conn, start, end);
            if (toInsert.Count > 0)
            {
                conn.InsertAll(toInsert);
            }
        });
    }

    private static bool HasActiveProgram(SQLiteConnection conn) =>
        conn.ExecuteScalar<int>(
            "SELECT EXISTS (SELECT 1 FROM TrainingProgram WHERE IsArchived = 0 AND IsActive = 1)") > 0;

    private static List<ScheduledWorkout> ComputeMissingSchedules(SQLiteConnection db, DateTime start, DateTime end)
    {
        var activeFilter = HasActiveProgram(db) ? " AND p.IsActive = 1" : string.Empty;
        var defaultDayWorkouts = db.Query<ProgramWorkout>(
            $"""
            SELECT pw.* FROM ProgramWorkout pw
            INNER JOIN TrainingProgram p ON p.Id = pw.ProgramId
            WHERE pw.DefaultDayOfWeek IS NOT NULL AND p.IsArchived = 0{activeFilter}
            """);

        if (defaultDayWorkouts.Count == 0)
        {
            return [];
        }

        var existingSchedules = db.Table<ScheduledWorkout>()
            .Where(sw => (sw.Date >= start && sw.Date <= end) || (sw.OriginalDate >= start && sw.OriginalDate <= end))
            .ToList();

        var existingKeySet = new HashSet<(int ProgramWorkoutId, DateTime Date)>(existingSchedules.Count * 2);
        foreach (var s in existingSchedules)
        {
            existingKeySet.Add((s.ProgramWorkoutId, DateTimeNormalization.NormalizeCalendarDate(s.Date)));
            if (s.OriginalDate.HasValue)
            {
                existingKeySet.Add((s.ProgramWorkoutId, DateTimeNormalization.NormalizeCalendarDate(s.OriginalDate.Value)));
            }
        }

        var toInsert = new List<ScheduledWorkout>();
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            var normalizedDay = DateTimeNormalization.NormalizeCalendarDate(d);
            var dow = (int)normalizedDay.DayOfWeek;
            foreach (var pw in defaultDayWorkouts)
            {
                if ((int?)pw.DefaultDayOfWeek == dow && existingKeySet.Add((pw.Id, normalizedDay)))
                {
                    toInsert.Add(new ScheduledWorkout
                    {
                        ProgramWorkoutId = pw.Id,
                        Date = normalizedDay,
                        OriginalDate = normalizedDay,
                        Status = ScheduledWorkoutStatus.Planned
                    });
                }
            }
        }

        return toInsert;
    }

    public async Task<ScheduledWorkout?> GetScheduledWorkoutForDateAsync(int programWorkoutId, DateTime date)
    {
        var target = DateTimeNormalization.NormalizeCalendarDate(date);
        return await _database.ReadAsync(async db =>
        {
            var found = await db.Table<ScheduledWorkout>()
                .Where(sw => sw.ProgramWorkoutId == programWorkoutId && sw.Date == target && sw.Status != ScheduledWorkoutStatus.Cancelled)
                .FirstOrDefaultAsync();

            if (found != null)
            {
                NormalizeEntity(found);
            }
            return found;
        });
    }

    private static void NormalizeEntity(ScheduledWorkout entity)
    {
        entity.Date = DateTimeNormalization.NormalizeCalendarDate(entity.Date);
        entity.OriginalDate = DateTimeNormalization.NormalizeCalendarDate(entity.OriginalDate);
    }

    private static Dictionary<int, PlannedWorkoutSummary> BuildSummaries(
        SQLiteConnection db,
        IEnumerable<int> workoutIds)
    {
        var ids = workoutIds.Distinct().ToList();
        if (ids.Count == 0)
            return [];

        var placeholders = string.Join(",", Enumerable.Repeat("?", ids.Count));
        var args = ids.Cast<object>().ToArray();

        var workouts = db.Query<ProgramWorkout>(
            $"SELECT * FROM ProgramWorkout WHERE Id IN ({placeholders})", args);
        if (workouts.Count == 0)
            return [];

        var programIds = workouts.Select(w => w.ProgramId).Distinct().ToList();
        var progPlaceholders = string.Join(",", Enumerable.Repeat("?", programIds.Count));
        var progArgs = programIds.Cast<object>().ToArray();
        var programs = db.Query<TrainingProgram>(
            $"SELECT * FROM TrainingProgram WHERE Id IN ({progPlaceholders})", progArgs);
        var programNames = programs.ToDictionary(p => p.Id, p => p.Name);

        var exercises = db.Query<ProgramExerciseRow>(
            $"""
            SELECT pe.Id, pe.ProgramWorkoutId, pe.ExerciseId, e.Name AS ExerciseName, pe."Order",
                   pe.Sets, pe.Reps, pe.RepsMax, pe.Weight, pe.Rpe, pe.RpeMax
            FROM ProgramExercise pe
            INNER JOIN Exercise e ON e.Id = pe.ExerciseId
            WHERE pe.ProgramWorkoutId IN ({placeholders})
            ORDER BY pe.ProgramWorkoutId, pe."Order" ASC
            """,
            args);

        var exercisesByWorkout = exercises
            .GroupBy(e => e.ProgramWorkoutId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var result = new Dictionary<int, PlannedWorkoutSummary>(workouts.Count);
        foreach (var workout in workouts)
        {
            var programName = programNames.TryGetValue(workout.ProgramId, out var name) ? name : "Программа";
            var list = new List<PlannedExerciseItem>();

            if (exercisesByWorkout.TryGetValue(workout.Id, out var rows))
            {
                foreach (var ex in rows)
                {
                    var planText = PlanTextFormatter.Format(
                        ex.Sets,
                        ex.Reps,
                        ex.RepsMax,
                        ex.Weight,
                        ex.Rpe,
                        ex.RpeMax);

                    list.Add(new PlannedExerciseItem
                    {
                        ExerciseId = ex.ExerciseId,
                        ExerciseName = ex.ExerciseName,
                        PlanText = planText
                    });
                }
            }

            result[workout.Id] = new PlannedWorkoutSummary
            {
                ProgramWorkoutId = workout.Id,
                ProgramId = workout.ProgramId,
                ProgramName = programName,
                WorkoutName = workout.Name,
                DayOfWeek = workout.DefaultDayOfWeek,
                ExerciseCount = list.Count,
                Exercises = list
            };
        }

        return result;
    }

    private sealed class ProgramExerciseRow
    {
        public int Id { get; set; }
        public int ProgramWorkoutId { get; set; }
        public int ExerciseId { get; set; }
        public string ExerciseName { get; set; } = string.Empty;
        public int Order { get; set; }
        public int Sets { get; set; }
        public int Reps { get; set; }
        public int? RepsMax { get; set; }
        public double? Weight { get; set; }
        public double? Rpe { get; set; }
        public double? RpeMax { get; set; }
    }
}
