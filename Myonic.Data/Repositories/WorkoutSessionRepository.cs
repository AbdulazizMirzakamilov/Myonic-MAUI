using Myonic.Core.Calculators;
using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Time;
using Myonic.Core.Validation;
using SQLite;

namespace Myonic.Data.Repositories;

public sealed class WorkoutSessionRepository : IWorkoutSessionRepository
{
    private static readonly System.Globalization.CultureInfo RussianCulture = new("ru-RU");
    private readonly MyonicDatabase _database;

    public WorkoutSessionRepository(MyonicDatabase database) => _database = database;

    public async Task<ActiveSessionSummary?> GetActiveSessionSummaryAsync()
    {
        return await _database.ReadAsync(async db =>
        {
            var session = await db.Table<WorkoutSession>()
                .Where(s => s.FinishedAt == null)
                .OrderByDescending(s => s.StartedAt)
                .FirstOrDefaultAsync();

            if (session == null) return null;

            return new ActiveSessionSummary
            {
                Id = session.Id,
                Title = session.Title,
                StartedAt = DateTimeNormalization.NormalizeStorageToUtc(session.StartedAt)
            };
        });
    }

    public Task<int> StartSessionFromProgramWorkoutAsync(int programWorkoutId, int? scheduledWorkoutId = null)
    {
        return _database.WriteAsync(conn =>
        {
            var programWorkout = conn.Find<ProgramWorkout>(programWorkoutId)
                ?? throw new ArgumentException($"Тренировка с ID {programWorkoutId} не найдена.");

            var now = DateTime.UtcNow;

            // Закрываем любые предыдущие незавершённые сессии атомарно в той же транзакции
            var oldActive = conn.Table<WorkoutSession>()
                .Where(s => s.FinishedAt == null)
                .ToList();
            foreach (var o in oldActive)
            {
                o.FinishedAt = now;
                conn.Update(o);
            }

            var session = new WorkoutSession
            {
                Title = programWorkout.Name,
                ScheduledWorkoutId = scheduledWorkoutId,
                StartedAt = now
            };
            conn.Insert(session);

            var exercises = conn.Table<ProgramExercise>()
                .Where(pe => pe.ProgramWorkoutId == programWorkoutId)
                .OrderBy(pe => pe.Order)
                .ToList();

            foreach (var pe in exercises)
            {
                var we = new WorkoutExercise
                {
                    WorkoutSessionId = session.Id,
                    ExerciseId = pe.ExerciseId,
                    Order = pe.Order,
                    PlannedSets = pe.Sets,
                    PlannedReps = pe.Reps,
                    PlannedRepsMax = pe.RepsMax,
                    PlannedWeight = pe.Weight,
                    PlannedRpe = pe.Rpe,
                    PlannedRpeMax = pe.RpeMax,
                    PlannedRestSeconds = pe.RestSeconds,
                    Notes = pe.Notes
                };
                conn.Insert(we);
            }

            return session.Id;
        });
    }

    public Task<int> StartEmptySessionAsync(string title)
    {
        return _database.WriteAsync(conn =>
        {
            var now = DateTime.UtcNow;
            var oldActive = conn.Table<WorkoutSession>()
                .Where(s => s.FinishedAt == null)
                .ToList();
            foreach (var o in oldActive)
            {
                o.FinishedAt = now;
                conn.Update(o);
            }

            var session = new WorkoutSession
            {
                Title = string.IsNullOrWhiteSpace(title) ? "Свободная тренировка" : title.Trim(),
                StartedAt = now
            };
            conn.Insert(session);
            return session.Id;
        });
    }

    public Task<SessionExerciseDetail> AddExerciseToSessionAsync(int sessionId, int exerciseId)
    {
        return _database.WriteAsync(conn =>
        {
            _ = conn.Find<WorkoutSession>(sessionId)
                ?? throw new ArgumentException($"Сессия с ID {sessionId} не найдена.");
            var exercise = conn.Find<Exercise>(exerciseId)
                ?? throw new ArgumentException($"Упражнение с ID {exerciseId} не найдено.");

            var maxOrder = conn.ExecuteScalar<int>(
                "SELECT IFNULL(MAX(\"Order\"), 0) FROM WorkoutExercise WHERE WorkoutSessionId = ?",
                sessionId);

            var we = new WorkoutExercise
            {
                WorkoutSessionId = sessionId,
                ExerciseId = exerciseId,
                Order = maxOrder + 1
            };
            conn.Insert(we);

            return new SessionExerciseDetail
            {
                WorkoutExerciseId = we.Id,
                ExerciseId = exercise.Id,
                ExerciseName = exercise.Name,
                ExerciseType = exercise.Type,
                Order = we.Order,
                Sets = []
            };
        });
    }

    public Task DeleteExerciseFromSessionAsync(int workoutExerciseId)
    {
        return _database.WriteAsync(conn =>
        {
            var we = conn.Find<WorkoutExercise>(workoutExerciseId);
            if (we == null) return;

            var affectedExerciseIds = new HashSet<int> { we.ExerciseId };
            var deletedPrCount = conn.Execute("""
                DELETE FROM PersonalRecord
                WHERE SetEntryId IN (SELECT Id FROM SetEntry WHERE WorkoutExerciseId = ?)
                """, workoutExerciseId);

            conn.Execute("DELETE FROM SetEntry WHERE WorkoutExerciseId = ?", workoutExerciseId);
            conn.Delete(we);

            if (deletedPrCount > 0)
            {
                PersonalRecordRecalculator.RecalculateForExercises(conn, affectedExerciseIds);
                GoalSyncHelper.SyncAfterRecordMutation(conn, affectedExerciseIds);
            }

            // Восстанавливаем непрерывную нумерацию упражнений в сессии
            var remaining = conn.Table<WorkoutExercise>()
                .Where(item => item.WorkoutSessionId == we.WorkoutSessionId)
                .OrderBy(item => item.Order)
                .ThenBy(item => item.Id)
                .ToList();

            for (int i = 0; i < remaining.Count; i++)
            {
                var expected = i + 1;
                if (remaining[i].Order != expected)
                {
                    remaining[i].Order = expected;
                    conn.Update(remaining[i]);
                }
            }
        });
    }

    public async Task<WorkoutSessionDetail?> GetSessionDetailAsync(int sessionId)
    {
        return await _database.ReadTransactionAsync(db =>
        {
            var session = db.Find<WorkoutSession>(sessionId);
            if (session == null) return null;

            return BuildSessionDetails(db, [session]).FirstOrDefault();
        });
    }

    private static List<WorkoutSessionDetail> BuildSessionDetails(
        SQLiteConnection db,
        IReadOnlyList<WorkoutSession> sessions)
    {
        if (sessions.Count == 0)
            return [];

        var sessionIds = sessions.Select(s => s.Id).Distinct().ToList();
        var placeholders = string.Join(",", Enumerable.Repeat("?", sessionIds.Count));
        var idArgs = sessionIds.Cast<object>().ToArray();

        var workoutExercises = db.Query<WorkoutExerciseRow>(
            $"""
            SELECT we.Id, we.WorkoutSessionId, we.ExerciseId, e.Name AS ExerciseName, e.Type AS ExerciseType, we."Order",
                   we.PlannedSets, we.PlannedReps, we.PlannedRepsMax, we.PlannedWeight,
                   we.PlannedRpe, we.PlannedRpeMax, we.Notes
            FROM WorkoutExercise we
            INNER JOIN Exercise e ON e.Id = we.ExerciseId
            WHERE we.WorkoutSessionId IN ({placeholders})
            ORDER BY we.WorkoutSessionId, we."Order" ASC
            """,
            idArgs);

        var allSets = workoutExercises.Count > 0
            ? db.Query<SetEntry>(
                $"""
                SELECT se.* FROM SetEntry se
                INNER JOIN WorkoutExercise we ON we.Id = se.WorkoutExerciseId
                WHERE we.WorkoutSessionId IN ({placeholders})
                ORDER BY se.WorkoutExerciseId, se.SetNumber ASC
                """,
                idArgs)
            : [];

        foreach (var set in allSets)
        {
            set.CompletedAt = DateTimeNormalization.NormalizeStorageToUtc(set.CompletedAt);
        }

        var setsByExercise = allSets
            .GroupBy(s => s.WorkoutExerciseId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var exercisesBySession = workoutExercises
            .GroupBy(r => r.WorkoutSessionId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var result = new List<WorkoutSessionDetail>(sessions.Count);
        foreach (var session in sessions)
        {
            var detail = new WorkoutSessionDetail
            {
                Id = session.Id,
                ScheduledWorkoutId = session.ScheduledWorkoutId,
                Title = session.Title,
                StartedAt = DateTimeNormalization.NormalizeStorageToUtc(session.StartedAt),
                FinishedAt = DateTimeNormalization.NormalizeStorageToUtc(session.FinishedAt),
                Comment = session.Comment
            };

            if (exercisesBySession.TryGetValue(session.Id, out var rows))
            {
                foreach (var row in rows)
                {
                    var sets = setsByExercise.TryGetValue(row.Id, out var sList) ? sList : [];

                    var planText = string.Empty;
                    if (row.PlannedSets.HasValue && row.PlannedReps.HasValue)
                    {
                        planText = PlanTextFormatter.Format(
                            row.PlannedSets.Value,
                            row.PlannedReps.Value,
                            row.PlannedRepsMax,
                            row.PlannedWeight,
                            row.PlannedRpe,
                            row.PlannedRpeMax);
                    }

                    detail.Exercises.Add(new SessionExerciseDetail
                    {
                        WorkoutExerciseId = row.Id,
                        ExerciseId = row.ExerciseId,
                        ExerciseName = row.ExerciseName,
                        ExerciseType = (ExerciseType)row.ExerciseType,
                        Order = row.Order,
                        PlannedSets = row.PlannedSets,
                        PlannedReps = row.PlannedReps,
                        PlannedRepsMax = row.PlannedRepsMax,
                        PlannedWeight = row.PlannedWeight,
                        PlannedRpe = row.PlannedRpe,
                        PlannedRpeMax = row.PlannedRpeMax,
                        PlanText = planText,
                        Sets = sets
                    });
                }
            }

            result.Add(detail);
        }

        return result;
    }

    public Task<SetEntry> AddSetAsync(int workoutExerciseId, double weight, int reps, double? rpe, string? comment = null)
    {
        if (weight < 0)
            throw new ArgumentException("Вес не может быть отрицательным.", nameof(weight));
        if (reps <= 0)
            throw new ArgumentException("Количество повторений должно быть больше 0.", nameof(reps));
        if (rpe.HasValue && !ProgramExerciseValidator.IsValidRpeValue(rpe.Value))
            throw new ArgumentException("RPE должен быть от 5.5 до 10 с шагом 0.5.", nameof(rpe));

        return _database.WriteAsync(conn =>
        {
            _ = conn.Find<WorkoutExercise>(workoutExerciseId)
                ?? throw new ArgumentException($"Упражнение сессии с ID {workoutExerciseId} не найдено.");

            var maxNumber = conn.ExecuteScalar<int>(
                "SELECT IFNULL(MAX(SetNumber), 0) FROM SetEntry WHERE WorkoutExerciseId = ?",
                workoutExerciseId);

            var set = new SetEntry
            {
                WorkoutExerciseId = workoutExerciseId,
                SetNumber = maxNumber + 1,
                Weight = weight,
                Reps = reps,
                Rpe = rpe,
                Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
                CompletedAt = DateTime.UtcNow
            };

            conn.Insert(set);
            return set;
        });
    }

    public Task DeleteSetAsync(int setId)
    {
        return _database.WriteAsync(conn =>
        {
            var set = conn.Find<SetEntry>(setId);
            if (set == null) return;

            var we = conn.Find<WorkoutExercise>(set.WorkoutExerciseId);
            var deletedPrCount = conn.Execute("DELETE FROM PersonalRecord WHERE SetEntryId = ?", setId);

            conn.Delete(set);

            if (deletedPrCount > 0 && we != null)
            {
                var affected = new[] { we.ExerciseId };
                PersonalRecordRecalculator.RecalculateForExercises(conn, affected);
                GoalSyncHelper.SyncAfterRecordMutation(conn, affected);
            }

            var remaining = conn.Table<SetEntry>()
                .Where(s => s.WorkoutExerciseId == set.WorkoutExerciseId)
                .OrderBy(s => s.SetNumber)
                .ThenBy(s => s.Id)
                .ToList();

            for (int i = 0; i < remaining.Count; i++)
            {
                var expected = i + 1;
                if (remaining[i].SetNumber != expected)
                {
                    remaining[i].SetNumber = expected;
                    conn.Update(remaining[i]);
                }
            }
        });
    }

    public Task FinishSessionAsync(int sessionId, string? comment = null)
    {
        return _database.WriteAsync(conn =>
        {
            var session = conn.Find<WorkoutSession>(sessionId)
                ?? throw new ArgumentException($"Сессия с ID {sessionId} не найдена.");

            var finishTime = DateTime.UtcNow;
            session.StartedAt = DateTimeNormalization.NormalizeStorageToUtc(session.StartedAt);
            session.FinishedAt = finishTime;
            if (!string.IsNullOrWhiteSpace(comment))
                session.Comment = comment.Trim();

            conn.Update(session);

            if (session.ScheduledWorkoutId.HasValue)
            {
                var sw = conn.Find<ScheduledWorkout>(session.ScheduledWorkoutId.Value);
                if (sw != null)
                {
                    sw.Status = ScheduledWorkoutStatus.Completed;
                    conn.Update(sw);
                }
            }

            // Гарантируем, что в базе не останется других незакрытых «зависших» сессий
            var dangling = conn.Table<WorkoutSession>()
                .Where(s => s.FinishedAt == null)
                .ToList();
            foreach (var d in dangling)
            {
                d.StartedAt = DateTimeNormalization.NormalizeStorageToUtc(d.StartedAt);
                d.FinishedAt = finishTime;
                conn.Update(d);
            }

            var sessionExerciseIds = conn.Table<WorkoutExercise>()
                .Where(we => we.WorkoutSessionId == sessionId)
                .Select(we => we.ExerciseId)
                .Distinct()
                .ToList();
            GoalSyncHelper.SyncAfterWorkoutSessionMutation(conn, sessionExerciseIds, finishTime);
        });
    }

    public Task DiscardSessionAsync(int sessionId)
    {
        return _database.WriteAsync(conn =>
        {
            var affectedExercises = new HashSet<int>();
            DateTime? latestAffectedTimestamp = null;

            DiscardSessionInternal(conn, sessionId, affectedExercises, ref latestAffectedTimestamp);

            // Подчищаем возможные дублирующие незавершённые сессии
            var danglingIds = conn.Table<WorkoutSession>()
                .Where(s => s.FinishedAt == null)
                .Select(s => s.Id)
                .ToList();
            foreach (var danglingId in danglingIds)
            {
                DiscardSessionInternal(conn, danglingId, affectedExercises, ref latestAffectedTimestamp);
            }

            if (affectedExercises.Count > 0)
            {
                PersonalRecordRecalculator.RecalculateForExercises(conn, affectedExercises);
            }

            GoalSyncHelper.SyncAfterWorkoutSessionMutation(conn, affectedExercises, latestAffectedTimestamp);
        });
    }

    private static void DiscardSessionInternal(
        SQLiteConnection conn,
        int sessionId,
        HashSet<int> affectedExercises,
        ref DateTime? latestAffectedTimestamp)
    {
        var session = conn.Find<WorkoutSession>(sessionId);
        if (session == null) return;

        if (session.FinishedAt.HasValue)
        {
            var finishedUtc = DateTimeNormalization.NormalizeStorageToUtc(session.FinishedAt.Value);
            if (!latestAffectedTimestamp.HasValue || finishedUtc > latestAffectedTimestamp.Value)
            {
                latestAffectedTimestamp = finishedUtc;
            }
        }

        // Удаляем все личные рекорды, зафиксированные в этой отменяемой сессии
        conn.Execute("""
            DELETE FROM PersonalRecord
            WHERE SetEntryId IN (
                SELECT se.Id FROM SetEntry se
                INNER JOIN WorkoutExercise we ON we.Id = se.WorkoutExerciseId
                WHERE we.WorkoutSessionId = ?
            )
            """, sessionId);

        var workoutExercises = conn.Table<WorkoutExercise>()
            .Where(we => we.WorkoutSessionId == sessionId)
            .ToList();

        foreach (var we in workoutExercises)
        {
            affectedExercises.Add(we.ExerciseId);
            conn.Table<SetEntry>().Delete(s => s.WorkoutExerciseId == we.Id);
            conn.Delete(we);
        }

        conn.Delete(session);
    }

    public Task<int> GetCompletedSessionsCountAsync()
    {
        return _database.ReadAsync(db => db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM WorkoutSession WHERE FinishedAt IS NOT NULL"));
    }

    public async Task<IReadOnlyList<PastWorkoutSummary>> GetPastSessionsAsync()
    {
        return await _database.ReadAsync(async db =>
        {
            var rows = await db.QueryAsync<PastWorkoutSummary>(
                """
                SELECT
                    s.Id,
                    s.Title,
                    s.StartedAt,
                    s.FinishedAt,
                    COUNT(DISTINCT we.Id) AS ExerciseCount,
                    COUNT(se.Id) AS CompletedSetsCount
                FROM WorkoutSession s
                LEFT JOIN WorkoutExercise we ON we.WorkoutSessionId = s.Id
                LEFT JOIN SetEntry se ON se.WorkoutExerciseId = we.Id
                WHERE s.FinishedAt IS NOT NULL
                GROUP BY s.Id
                ORDER BY s.FinishedAt DESC
                """);

            foreach (var row in rows)
            {
                row.StartedAt = DateTimeNormalization.NormalizeStorageToUtc(row.StartedAt);
                row.FinishedAt = DateTimeNormalization.NormalizeStorageToUtc(row.FinishedAt);
            }

            return (IReadOnlyList<PastWorkoutSummary>)rows;
        });
    }

    public async Task<IReadOnlyList<DateTime>> GetCompletedSessionDatesAsync(DateTime fromDate, DateTime toDate)
    {
        bool returnUtcDates = fromDate.Kind == DateTimeKind.Utc && toDate.Kind == DateTimeKind.Utc;
        var fromUtc = DateTimeNormalization.NormalizeRangeBoundToUtc(fromDate);
        var toUtc = DateTimeNormalization.NormalizeRangeBoundToUtc(toDate);

        return await _database.ReadAsync(async db =>
        {
            var sessions = await db.Table<WorkoutSession>()
                .Where(s => s.FinishedAt != null && s.FinishedAt >= fromUtc && s.FinishedAt <= toUtc)
                .ToListAsync();

            return (IReadOnlyList<DateTime>)sessions
                .Select(s =>
                {
                    var finishedUtc = DateTimeNormalization.NormalizeStorageToUtc(s.FinishedAt!.Value);
                    return returnUtcDates
                        ? finishedUtc.Date
                        : DateTimeNormalization.NormalizeCalendarDate(finishedUtc.ToLocalTime());
                })
                .Distinct()
                .OrderBy(d => d)
                .ToList();
        });
    }

    public async Task<IReadOnlyList<WorkoutSessionDetail>> GetSessionsForDateAsync(DateTime date)
    {
        bool isUtc = date.Kind == DateTimeKind.Utc;

        DateTime startUtc;
        DateTime endUtc;

        if (isUtc)
        {
            startUtc = DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);
            endUtc = startUtc.AddDays(1);
        }
        else
        {
            var startLocal = DateTime.SpecifyKind(date.Date, DateTimeKind.Local);
            var endLocal = startLocal.AddDays(1);
            startUtc = startLocal.ToUniversalTime();
            endUtc = endLocal.ToUniversalTime();
        }

        return await _database.ReadTransactionAsync(db =>
        {
            var sessions = db.Table<WorkoutSession>()
                .Where(s => s.FinishedAt != null && s.FinishedAt >= startUtc && s.FinishedAt < endUtc)
                .OrderByDescending(s => s.FinishedAt)
                .ToList();

            return (IReadOnlyList<WorkoutSessionDetail>)BuildSessionDetails(db, sessions);
        });
    }

    public Task<ExerciseHistorySummary> GetExerciseHistoryAsync(int exerciseId)
        => GetExerciseHistoryAsync(exerciseId, days: null);

    public async Task<ExerciseHistorySummary> GetExerciseHistoryAsync(int exerciseId, int? days)
    {
        DateTime? cutoffUtc = days.HasValue && days.Value > 0
            ? DateTime.UtcNow.AddDays(-days.Value)
            : null;

        return await _database.ReadTransactionAsync(db =>
        {
            var exercise = db.Table<Exercise>().Where(e => e.Id == exerciseId).FirstOrDefault();
            if (exercise == null)
                throw new InvalidOperationException($"Упражнение с ID {exerciseId} не найдено.");

            List<ExerciseSessionHistoryRow> rows;
            List<SetEntry> allSets;

            if (cutoffUtc.HasValue)
            {
                var cutoff = cutoffUtc.Value;
                rows = db.Query<ExerciseSessionHistoryRow>(
                    @"SELECT we.Id AS WorkoutExerciseId,
                             ws.Id AS SessionId,
                             ws.Title AS WorkoutTitle,
                             ws.StartedAt AS SessionStartedAt
                      FROM WorkoutExercise we
                      JOIN WorkoutSession ws ON we.WorkoutSessionId = ws.Id
                      WHERE we.ExerciseId = ? AND ws.FinishedAt IS NOT NULL AND ws.StartedAt >= ?
                      ORDER BY ws.StartedAt DESC",
                    exerciseId,
                    cutoff);

                allSets = rows.Count > 0
                    ? db.Query<SetEntry>(
                        @"SELECT se.*
                          FROM SetEntry se
                          INNER JOIN WorkoutExercise we ON se.WorkoutExerciseId = we.Id
                          INNER JOIN WorkoutSession ws ON we.WorkoutSessionId = ws.Id
                          WHERE we.ExerciseId = ? AND ws.FinishedAt IS NOT NULL AND ws.StartedAt >= ?
                          ORDER BY se.WorkoutExerciseId, se.SetNumber ASC",
                        exerciseId,
                        cutoff)
                    : [];
            }
            else
            {
                rows = db.Query<ExerciseSessionHistoryRow>(
                    @"SELECT we.Id AS WorkoutExerciseId,
                             ws.Id AS SessionId,
                             ws.Title AS WorkoutTitle,
                             ws.StartedAt AS SessionStartedAt
                      FROM WorkoutExercise we
                      JOIN WorkoutSession ws ON we.WorkoutSessionId = ws.Id
                      WHERE we.ExerciseId = ? AND ws.FinishedAt IS NOT NULL
                      ORDER BY ws.StartedAt DESC",
                    exerciseId);

                allSets = rows.Count > 0
                    ? db.Query<SetEntry>(
                        @"SELECT se.*
                          FROM SetEntry se
                          INNER JOIN WorkoutExercise we ON se.WorkoutExerciseId = we.Id
                          INNER JOIN WorkoutSession ws ON we.WorkoutSessionId = ws.Id
                          WHERE we.ExerciseId = ? AND ws.FinishedAt IS NOT NULL
                          ORDER BY se.WorkoutExerciseId, se.SetNumber ASC",
                        exerciseId)
                    : [];
            }

            var setsByExercise = allSets
                .GroupBy(s => s.WorkoutExerciseId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var sessions = new List<ExerciseHistoryItem>(rows.Count);
            double maxWeight = 0;
            double best1Rm = 0;
            int totalSets = 0;
            bool isBigThree = OneRepMaxCalculator.IsBigThree(exercise.Name);

            foreach (var r in rows)
            {
                if (!setsByExercise.TryGetValue(r.WorkoutExerciseId, out var sets) || sets.Count == 0)
                    continue;

                totalSets += sets.Count;
                var setItems = new List<ExerciseHistorySetItem>(sets.Count);
                double maxWeightInSession = 0;
                double best1RmInSession = 0;
                double sessionVolume = 0;

                foreach (var s in sets)
                {
                    double est1Rm = isBigThree
                        ? OneRepMaxCalculator.CalculateBigThreeAverage1Rm(s.Weight, s.Reps)
                        : (s.Reps == 1 ? s.Weight : 0);

                    if (s.Weight > maxWeightInSession) maxWeightInSession = s.Weight;
                    if (est1Rm > best1RmInSession) best1RmInSession = est1Rm;
                    sessionVolume += s.Weight * s.Reps;

                    setItems.Add(new ExerciseHistorySetItem
                    {
                        SetNumber = s.SetNumber,
                        Weight = s.Weight,
                        Reps = s.Reps,
                        Rpe = s.Rpe,
                        Estimated1Rm = est1Rm
                    });
                }

                if (maxWeightInSession > maxWeight) maxWeight = maxWeightInSession;
                if (best1RmInSession > best1Rm) best1Rm = best1RmInSession;

                sessions.Add(new ExerciseHistoryItem
                {
                    SessionId = r.SessionId,
                    WorkoutTitle = string.IsNullOrWhiteSpace(r.WorkoutTitle) ? "Тренировка" : r.WorkoutTitle,
                    Date = DateTimeNormalization.NormalizeStorageToUtc(r.SessionStartedAt),
                    MaxWeight = maxWeightInSession,
                    Best1Rm = best1RmInSession,
                    TotalVolume = sessionVolume,
                    Sets = setItems
                });
            }

            int reportedSessionsCount = sessions.Count;
            int reportedSetsCount = totalSets;

            if (cutoffUtc.HasValue)
            {
                var totals = db.Query<ExerciseAllTimeStatsRow>(
                    @"SELECT COUNT(DISTINCT ws.Id) AS SessionsCount,
                             COUNT(se.Id) AS SetsCount,
                             MAX(se.Weight) AS MaxWeight
                      FROM SetEntry se
                      INNER JOIN WorkoutExercise we ON se.WorkoutExerciseId = we.Id
                      INNER JOIN WorkoutSession ws ON we.WorkoutSessionId = ws.Id
                      WHERE we.ExerciseId = ? AND ws.FinishedAt IS NOT NULL",
                    exerciseId).FirstOrDefault();

                if (totals != null)
                {
                    reportedSessionsCount = totals.SessionsCount;
                    reportedSetsCount = totals.SetsCount;
                    if (totals.MaxWeight.HasValue && totals.MaxWeight.Value > maxWeight)
                    {
                        maxWeight = totals.MaxWeight.Value;
                    }
                }
            }

            return new ExerciseHistorySummary
            {
                ExerciseId = exercise.Id,
                ExerciseName = exercise.Name,
                ExerciseType = exercise.Type,
                Description = exercise.Description,
                AllTimeMaxWeight = maxWeight,
                AllTimeBest1Rm = best1Rm,
                TotalSessionsCount = reportedSessionsCount,
                TotalSetsCount = reportedSetsCount,
                Sessions = sessions
            };
        });
    }

    public async Task<AnalyticsSummary> GetAnalyticsSummaryAsync(AnalyticsPeriod period = AnalyticsPeriod.Days30)
    {
        return await _database.ReadTransactionAsync(db =>
        {
            DateTime nowUtc = DateTime.UtcNow;
            DateTime fromDateUtc = period switch
            {
                AnalyticsPeriod.Days30 => nowUtc.AddDays(-30),
                AnalyticsPeriod.Days90 => nowUtc.AddDays(-90),
                AnalyticsPeriod.Days180 => nowUtc.AddDays(-180),
                _ => DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc)
            };

            var sessions = db.Table<WorkoutSession>()
                .Where(s => s.FinishedAt != null && s.FinishedAt >= fromDateUtc)
                .OrderBy(s => s.StartedAt)
                .ToList();

            var summary = new AnalyticsSummary { Period = period };
            if (sessions.Count == 0)
            {
                return summary;
            }

            foreach (var sess in sessions)
            {
                sess.StartedAt = DateTimeNormalization.NormalizeStorageToUtc(sess.StartedAt);
                sess.FinishedAt = DateTimeNormalization.NormalizeStorageToUtc(sess.FinishedAt);
            }

            var setRows = db.Query<AnalyticsSetRow>(
                @"SELECT
                    ws.Id AS SessionId,
                    ws.StartedAt,
                    ws.FinishedAt,
                    e.Id AS ExerciseId,
                    e.Name AS ExerciseName,
                    e.Type AS ExerciseType,
                    e.MuscleGroup AS MuscleGroup,
                    se.SetNumber,
                    se.Weight,
                    se.Reps
                  FROM SetEntry se
                  JOIN WorkoutExercise we ON se.WorkoutExerciseId = we.Id
                  JOIN WorkoutSession ws ON we.WorkoutSessionId = ws.Id
                  JOIN Exercise e ON we.ExerciseId = e.Id
                  WHERE ws.FinishedAt IS NOT NULL AND ws.FinishedAt >= ?
                  ORDER BY ws.StartedAt ASC, we.""Order"" ASC, se.SetNumber ASC",
                fromDateUtc);

            summary.TotalWorkouts = sessions.Count;
            summary.TotalSets = setRows.Count;
            summary.TotalReps = setRows.Sum(s => s.Reps);
            summary.TotalVolumeKg = setRows.Sum(s => s.Weight * s.Reps);

            var durations = sessions
                .Select(s => (s.FinishedAt!.Value - s.StartedAt).TotalMinutes)
                .Where(m => m > 0 && m < 600)
                .ToList();

            if (durations.Count > 0)
            {
                summary.AverageDuration = TimeSpan.FromMinutes(durations.Average());
            }

            double spanDays = period == AnalyticsPeriod.All
                ? Math.Max(7, (nowUtc - sessions.Min(s => s.StartedAt)).TotalDays)
                : (double)(int)period;

            summary.WorkoutsPerWeek = Math.Round((summary.TotalWorkouts / spanDays) * 7.0, 1);

            if (fromDateUtc == DateTime.MinValue)
            {
                summary.PersonalRecordsCount = db.Table<PersonalRecord>().Count();
            }
            else
            {
                summary.PersonalRecordsCount = db.Table<PersonalRecord>()
                    .Where(pr => pr.AchievedAt >= fromDateUtc)
                    .Count();
            }

            summary.CompoundSetsCount = setRows.Count(s => (ExerciseType)s.ExerciseType == ExerciseType.Compound);
            summary.IsolationSetsCount = setRows.Count(s => (ExerciseType)s.ExerciseType == ExerciseType.Isolation);

            // Weekly Volume Buckets (normalized UTC timestamps converted consistently to Local calendar dates)
            var culture = RussianCulture;
            DateTime earliestLocal = (period == AnalyticsPeriod.All ? sessions.Min(s => s.StartedAt) : fromDateUtc).ToLocalTime().Date;
            DateTime latestLocal = nowUtc.ToLocalTime().Date;

            int earliestDiff = (7 + (earliestLocal.DayOfWeek - DayOfWeek.Monday)) % 7;
            DateTime weekIter = earliestLocal.AddDays(-earliestDiff);

            int latestDiff = (7 + (latestLocal.DayOfWeek - DayOfWeek.Monday)) % 7;
            DateTime currentWeekStart = latestLocal.AddDays(-latestDiff);

            var setsBySession = setRows.GroupBy(s => s.SessionId).ToDictionary(g => g.Key, g => g.ToList());
            var sessionsByWeek = new Dictionary<DateTime, List<WorkoutSession>>();

            foreach (var sess in sessions)
            {
                var lDate = sess.StartedAt.ToLocalTime().Date;
                int d = (7 + (lDate.DayOfWeek - DayOfWeek.Monday)) % 7;
                var wStart = lDate.AddDays(-d);
                if (!sessionsByWeek.TryGetValue(wStart, out var list))
                {
                    list = [];
                    sessionsByWeek[wStart] = list;
                }
                list.Add(sess);
            }

            while (weekIter <= currentWeekStart)
            {
                double weekVol = 0;
                int count = 0;
                if (sessionsByWeek.TryGetValue(weekIter, out var wSessions))
                {
                    count = wSessions.Count;
                    foreach (var ws in wSessions)
                    {
                        if (setsBySession.TryGetValue(ws.Id, out var setsInSession))
                        {
                            weekVol += setsInSession.Sum(s => s.Weight * s.Reps);
                        }
                    }
                }

                summary.WeeklyPoints.Add(new WeeklyVolumePoint(
                    weekIter,
                    weekIter.ToString("d MMM", culture),
                    weekVol,
                    count));

                weekIter = weekIter.AddDays(7);
            }

            var muscleGroups = new Dictionary<string, (int sets, double volume)>();
            foreach (var s in setRows)
            {
                string group = ResolveMuscleGroupDisplayName(s.MuscleGroup, s.ExerciseName);

                if (!muscleGroups.TryGetValue(group, out var current))
                {
                    current = (0, 0);
                }
                muscleGroups[group] = (current.sets + 1, current.volume + (s.Weight * s.Reps));
            }

            double totalVol = summary.TotalVolumeKg > 0 ? summary.TotalVolumeKg : 1;
            summary.MuscleDistribution = muscleGroups
                .Select(kv => new MuscleGroupDistributionItem(
                    kv.Key,
                    kv.Value.sets,
                    kv.Value.volume,
                    Math.Round((kv.Value.volume / totalVol) * 100.0, 1)))
                .OrderByDescending(m => m.SetsCount)
                .ToList();

            return summary;
        });
    }

    private static readonly Dictionary<string, MuscleGroup> CanonicalExerciseMuscleGroups = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Жим лёжа"] = MuscleGroup.Chest,
        ["Жим лёжа на наклонной скамье"] = MuscleGroup.Chest,
        ["Жим гантелей лёжа"] = MuscleGroup.Chest,
        ["Отжимания на брусьях"] = MuscleGroup.Chest,
        ["Разведение гантелей лёжа"] = MuscleGroup.Chest,
        ["Сведение рук в кроссовере"] = MuscleGroup.Chest,

        ["Становая тяга"] = MuscleGroup.Back,
        ["Подтягивания"] = MuscleGroup.Back,
        ["Тяга штанги в наклоне"] = MuscleGroup.Back,
        ["Тяга верхнего блока"] = MuscleGroup.Back,
        ["Тяга нижнего блока"] = MuscleGroup.Back,

        ["Жим штанги стоя"] = MuscleGroup.Shoulders,
        ["Махи гантелей в стороны"] = MuscleGroup.Shoulders,
        ["Разведение гантелей в наклоне"] = MuscleGroup.Shoulders,

        ["Подъём штанги на бицепс"] = MuscleGroup.Biceps,
        ["Молотковые сгибания"] = MuscleGroup.Biceps,

        ["Разгибание рук на блоке"] = MuscleGroup.Triceps,
        ["Французский жим"] = MuscleGroup.Triceps,

        ["Приседания со штангой"] = MuscleGroup.Quadriceps,
        ["Фронтальные приседания"] = MuscleGroup.Quadriceps,
        ["Жим ногами"] = MuscleGroup.Quadriceps,
        ["Выпады с гантелями"] = MuscleGroup.Quadriceps,
        ["Разгибание ног в тренажёре"] = MuscleGroup.Quadriceps,

        ["Румынская тяга"] = MuscleGroup.Hamstrings,
        ["Сгибание ног лёжа"] = MuscleGroup.Hamstrings,

        ["Подъём на носки стоя"] = MuscleGroup.Calves,
    };

    public static string ResolveMuscleGroupDisplayName(int muscleGroupValue, string exerciseName)
    {
        if (muscleGroupValue > 0 && Enum.IsDefined(typeof(MuscleGroup), (MuscleGroup)muscleGroupValue))
        {
            var mg = (MuscleGroup)muscleGroupValue;
            if (mg != MuscleGroup.None)
            {
                return mg.ToDisplayText();
            }
        }

        if (!string.IsNullOrWhiteSpace(exerciseName) &&
            CanonicalExerciseMuscleGroups.TryGetValue(exerciseName.Trim(), out var canonicalGroup))
        {
            return canonicalGroup.ToDisplayText();
        }

        return MuscleGroup.None.ToDisplayText();
    }

    private sealed class AnalyticsSetRow
    {
        public int SessionId { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        public int ExerciseId { get; set; }
        public string ExerciseName { get; set; } = string.Empty;
        public int ExerciseType { get; set; }
        public int MuscleGroup { get; set; }
        public int SetNumber { get; set; }
        public double Weight { get; set; }
        public int Reps { get; set; }
    }

    private sealed class ExerciseSessionHistoryRow
    {
        public int WorkoutExerciseId { get; set; }
        public int SessionId { get; set; }
        public string WorkoutTitle { get; set; } = string.Empty;
        public DateTime SessionStartedAt { get; set; }
    }

    private sealed class ExerciseAllTimeStatsRow
    {
        public int SessionsCount { get; set; }
        public int SetsCount { get; set; }
        public double? MaxWeight { get; set; }
    }

    private sealed class WorkoutExerciseRow
    {
        public int Id { get; set; }
        public int WorkoutSessionId { get; set; }
        public int ExerciseId { get; set; }
        public string ExerciseName { get; set; } = string.Empty;
        public int ExerciseType { get; set; }
        public int Order { get; set; }
        public int? PlannedSets { get; set; }
        public int? PlannedReps { get; set; }
        public int? PlannedRepsMax { get; set; }
        public double? PlannedWeight { get; set; }
        public double? PlannedRpe { get; set; }
        public double? PlannedRpeMax { get; set; }
        public string? Notes { get; set; }
    }
}
