using System.Net;
using System.Text;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Services;
using Myonic.Core.Time;
using Myonic.Data;
using Myonic.Data.Repositories;
using Myonic.Data.Services;
using SQLite;

namespace Myonic.Tests;

public class ConcurrencyAndIntegrityTests : IAsyncLifetime
{
    private readonly string _path =
        Path.Combine(Path.GetTempPath(), $"myonic-concurrency-{Guid.NewGuid():N}.db3");

    private MyonicDatabase _db = null!;
    private WorkoutScheduleRepository _scheduleRepo = null!;
    private WorkoutSessionRepository _sessionRepo = null!;
    private PersonalRecordRepository _prRepo = null!;
    private ProgramExerciseRepository _programExerciseRepo = null!;
    private TrainingProgramRepository _programRepo = null!;
    private ExerciseRepository _exerciseRepo = null!;
    private BodyMeasurementRepository _bodyRepo = null!;
    private GoalRepository _goalRepo = null!;
    private DataBackupService _backupService = null!;

    private int _programId;
    private int _workoutId;
    private int _benchExerciseId;
    private int _secondExerciseId;

    public async Task InitializeAsync()
    {
        _db = new MyonicDatabase(_path);
        _scheduleRepo = new WorkoutScheduleRepository(_db);
        _sessionRepo = new WorkoutSessionRepository(_db);
        _prRepo = new PersonalRecordRepository(_db);
        _programExerciseRepo = new ProgramExerciseRepository(_db);
        _programRepo = new TrainingProgramRepository(_db);
        _exerciseRepo = new ExerciseRepository(_db);
        _bodyRepo = new BodyMeasurementRepository(_db);
        _goalRepo = new GoalRepository(_db);
        _backupService = new DataBackupService(_db);

        var conn = await _db.GetConnectionAsync();

        var program = new TrainingProgram { Name = "Concurrency Base Program" };
        await conn.InsertAsync(program);
        _programId = program.Id;

        var workout = new ProgramWorkout
        {
            ProgramId = _programId,
            Name = "Day 1",
            DefaultDayOfWeek = DayOfWeek.Monday,
            Order = 1
        };
        await conn.InsertAsync(workout);
        _workoutId = workout.Id;

        var exercises = await conn.Table<Exercise>().OrderBy(e => e.Id).ToListAsync();
        var bench = exercises.FirstOrDefault(e => e.Name.Contains("Жим лёжа", StringComparison.OrdinalIgnoreCase))
            ?? exercises[0];
        var second = exercises.First(e => e.Id != bench.Id);
        _benchExerciseId = bench.Id;
        _secondExerciseId = second.Id;
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        DeleteWithSidecars(_path);
    }

    private static void DeleteWithSidecars(string dbPath)
    {
        foreach (var path in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
        {
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { }
            }
        }
    }

    // ==================== B3: Schedule races & unique constraint ====================

    [Fact]
    public async Task B3_ConcurrentEnsureAndReadSchedule_DoesNotCreateDuplicatesOrThrow()
    {
        var start = new DateTime(2026, 6, 1);
        var end = new DateTime(2026, 7, 31);

        var tasks = new List<Task>();
        for (int i = 0; i < 16; i++)
        {
            var offset = i % 5;
            tasks.Add(_scheduleRepo.EnsureScheduledWorkoutsForRangeAsync(start.AddDays(offset), end.AddDays(offset)));
            tasks.Add(_scheduleRepo.GetPlannedWorkoutsForDateAsync(new DateTime(2026, 6, 8))); // Monday
            tasks.Add(_scheduleRepo.GetActiveScheduledDatesForRangeAsync(start, end));
        }

        await Task.WhenAll(tasks);

        var conn = await _db.GetConnectionAsync();
        var allRows = await conn.Table<ScheduledWorkout>()
            .Where(sw => sw.ProgramWorkoutId == _workoutId)
            .ToListAsync();

        var distinctKeys = allRows
            .Select(sw => (sw.ProgramWorkoutId, sw.Date.Date))
            .Distinct()
            .Count();

        Assert.NotEmpty(allRows);
        Assert.Equal(allRows.Count, distinctKeys);
        Assert.Equal("ok", await conn.ExecuteScalarAsync<string>("PRAGMA integrity_check"));
    }

    [Fact]
    public async Task B3_DatabaseEnforcesUniqueConstraintOnScheduledWorkoutProgramWorkoutIdAndDate()
    {
        var date = new DateTime(2026, 8, 3);
        await _scheduleRepo.ScheduleWorkoutAsync(_workoutId, date);

        var conn = await _db.GetConnectionAsync();
        await Assert.ThrowsAsync<SQLiteException>(() => conn.InsertAsync(new ScheduledWorkout
        {
            ProgramWorkoutId = _workoutId,
            Date = date,
            OriginalDate = date,
            Status = ScheduledWorkoutStatus.Planned
        }));
    }

    [Fact]
    public async Task B3_ConcurrentRescheduleAndScheduleOnSameTargetDate_MergesCleanlyWithoutDuplicates()
    {
        var monday1 = new DateTime(2026, 9, 7);
        var monday2 = new DateTime(2026, 9, 14);
        var wednesday = new DateTime(2026, 9, 9);

        await _scheduleRepo.EnsureScheduledWorkoutsForRangeAsync(monday1, monday2);

        // Pre-create cancelled entry on wednesday for the same workout, then race reschedules onto wednesday
        await _scheduleRepo.CancelScheduledWorkoutAsync(_workoutId, wednesday);

        await Task.WhenAll(
            _scheduleRepo.RescheduleWorkoutAsync(_workoutId, monday1, wednesday),
            _scheduleRepo.ScheduleWorkoutAsync(_workoutId, wednesday),
            _scheduleRepo.RescheduleWorkoutAsync(_workoutId, monday2, wednesday));

        var conn = await _db.GetConnectionAsync();
        var wednesdayRows = await conn.Table<ScheduledWorkout>()
            .Where(sw => sw.ProgramWorkoutId == _workoutId && sw.Date == wednesday)
            .ToListAsync();

        Assert.Single(wednesdayRows);
        Assert.Equal(ScheduledWorkoutStatus.Planned, wednesdayRows[0].Status);
    }

    [Fact]
    public async Task B3_Migration8_DeduplicatesLegacyV7ScheduledWorkoutsAndPreservesSessionLink()
    {
        var legacyPath = Path.Combine(Path.GetTempPath(), $"myonic-mig8-{Guid.NewGuid():N}.db3");
        try
        {
            // Создаём базу на схеме v7 и намеренно вставляем дубли в ScheduledWorkout + ссылку из WorkoutSession
            var raw = new SQLiteAsyncConnection(legacyPath, storeDateTimeAsTicks: false);
            await raw.ExecuteAsync("PRAGMA foreign_keys = ON");
            await raw.RunInTransactionAsync(conn =>
            {
                foreach (var sql in Myonic.Data.Migrations.Migrations.All.Where(m => m.Version <= 7).OrderBy(m => m.Version).SelectMany(m => m.Statements))
                {
                    conn.Execute(sql);
                }
                conn.Execute("PRAGMA user_version = 7");

                conn.Execute("INSERT INTO TrainingProgram (Id, Name, IsArchived) VALUES (1, 'Legacy', 0)");
                conn.Insert(new ProgramWorkout { Id = 1, ProgramId = 1, Name = "Leg Day", Order = 1, DefaultDayOfWeek = DayOfWeek.Tuesday });

                var targetDate = new DateTime(2026, 5, 5);
                var dup1 = new ScheduledWorkout { ProgramWorkoutId = 1, Date = targetDate, OriginalDate = targetDate, Status = ScheduledWorkoutStatus.Planned };
                var dup2 = new ScheduledWorkout { ProgramWorkoutId = 1, Date = targetDate, OriginalDate = targetDate, Status = ScheduledWorkoutStatus.Completed };
                var dup3 = new ScheduledWorkout { ProgramWorkoutId = 1, Date = targetDate, OriginalDate = targetDate, Status = ScheduledWorkoutStatus.Planned };
                conn.Insert(dup1);
                conn.Insert(dup2);
                conn.Insert(dup3);

                conn.Insert(new WorkoutSession
                {
                    ScheduledWorkoutId = dup3.Id,
                    Title = "Leg Day",
                    StartedAt = new DateTime(2026, 5, 5, 10, 0, 0, DateTimeKind.Utc),
                    FinishedAt = new DateTime(2026, 5, 5, 11, 0, 0, DateTimeKind.Utc)
                });
            });
            await raw.CloseAsync();

            await using var migratedDb = new MyonicDatabase(legacyPath);
            var migratedConn = await migratedDb.GetConnectionAsync();

            var version = await migratedConn.ExecuteScalarAsync<int>("PRAGMA user_version");
            Assert.Equal(Myonic.Data.Migrations.Migrations.LatestVersion, version);

            var rows = await migratedConn.Table<ScheduledWorkout>().ToListAsync();
            Assert.Single(rows);
            Assert.Equal(ScheduledWorkoutStatus.Completed, rows[0].Status);

            var session = await migratedConn.Table<WorkoutSession>().FirstAsync();
            Assert.Equal(rows[0].Id, session.ScheduledWorkoutId);

            Assert.Equal("ok", await migratedConn.ExecuteScalarAsync<string>("PRAGMA integrity_check"));
            Assert.Empty(await migratedConn.QueryScalarsAsync<string>("PRAGMA foreign_key_check"));
        }
        finally
        {
            DeleteWithSidecars(legacyPath);
        }
    }

    // ==================== B4: Concurrent inserts, ordering & PRs ====================

    [Fact]
    public async Task B4_ConcurrentAddSet_AssignsContiguousUniqueSetNumbers()
    {
        var sessionId = await _sessionRepo.StartEmptySessionAsync("Concurrent Sets");
        var addedEx = await _sessionRepo.AddExerciseToSessionAsync(sessionId, _benchExerciseId);

        var tasks = Enumerable.Range(1, 20)
            .Select(i => _sessionRepo.AddSetAsync(addedEx.WorkoutExerciseId, 80 + i, 5, 8.0))
            .ToList();

        var created = await Task.WhenAll(tasks);

        var detail = await _sessionRepo.GetSessionDetailAsync(sessionId);
        Assert.NotNull(detail);
        var sets = detail.Exercises[0].Sets;

        Assert.Equal(20, sets.Count);
        Assert.Equal(Enumerable.Range(1, 20), sets.Select(s => s.SetNumber).OrderBy(n => n));
        Assert.Equal(Enumerable.Range(1, 20), created.Select(s => s.SetNumber).OrderBy(n => n));
    }

    [Fact]
    public async Task B4_ConcurrentCheckAndRecordNewPrs_PreventsDuplicatePrsForSameSetOrWeight()
    {
        var sessionId = await _sessionRepo.StartEmptySessionAsync("Concurrent PRs");
        var addedEx = await _sessionRepo.AddExerciseToSessionAsync(sessionId, _benchExerciseId);

        // 1. Повторный конкурентный вызов с тем же setEntryId и одинаковым весом
        var set1 = await _sessionRepo.AddSetAsync(addedEx.WorkoutExerciseId, 100, 5, 8.5);
        var sameSetResults = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => _prRepo.CheckAndRecordNewPrsAsync(addedEx.WorkoutExerciseId, set1.Id, 100, 5)));

        Assert.Single(sameSetResults, r => r.Count > 0);

        // 2. Конкурентный вызов с разными сетами одинакового веса 110 кг
        var extraSets = await Task.WhenAll(
            Enumerable.Range(0, 6).Select(_ => _sessionRepo.AddSetAsync(addedEx.WorkoutExerciseId, 110, 5, 9.0)));

        var equalWeightResults = await Task.WhenAll(
            extraSets.Select(s => _prRepo.CheckAndRecordNewPrsAsync(addedEx.WorkoutExerciseId, s.Id, 110, 5)));

        var winningCount = equalWeightResults.Count(r => r.Any(p => p.Type == RecordType.MaxWeight));
        Assert.Equal(1, winningCount);

        var allPrs = await _prRepo.GetByExerciseAsync(_benchExerciseId);
        Assert.Equal(1, allPrs.Count(p => p.Type == RecordType.MaxWeight && Math.Abs(p.Weight - 110) < 0.001));
    }

    [Fact]
    public async Task B4_ConcurrentProgramExerciseAddsMovesDeletes_KeepContiguousOrders()
    {
        var addTasks = Enumerable.Range(1, 12)
            .Select(i => _programExerciseRepo.AddAsync(new ProgramExercise
            {
                ProgramWorkoutId = _workoutId,
                ExerciseId = i % 2 == 0 ? _benchExerciseId : _secondExerciseId,
                Sets = 3,
                Reps = 8
            }))
            .ToList();

        var ids = await Task.WhenAll(addTasks);

        var afterAdds = await _programExerciseRepo.GetByWorkoutIdAsync(_workoutId);
        Assert.Equal(12, afterAdds.Count);
        Assert.Equal(Enumerable.Range(1, 12), afterAdds.Select(x => x.Order));

        // Параллельные перемещения и удаления
        var mutTasks = new List<Task>
        {
            _programExerciseRepo.MoveUpAsync(ids[3]),
            _programExerciseRepo.MoveDownAsync(ids[1]),
            _programExerciseRepo.MoveUpAsync(ids[7]),
            _programExerciseRepo.DeleteAsync(ids[0]),
            _programExerciseRepo.DeleteAsync(ids[5]),
            _programExerciseRepo.MoveDownAsync(ids[9])
        };
        await Task.WhenAll(mutTasks);

        var afterMut = await _programExerciseRepo.GetByWorkoutIdAsync(_workoutId);
        Assert.Equal(10, afterMut.Count);
        Assert.Equal(Enumerable.Range(1, 10), afterMut.Select(x => x.Order));
    }

    [Fact]
    public async Task B4_ConcurrentProgramAndExerciseNameUniqueness_AllowsExactlyOne()
    {
        var programTasks = Enumerable.Range(0, 10)
            .Select(i => _programRepo.AddProgramAsync(new TrainingProgram
            {
                Name = i % 2 == 0 ? "Push Pull Legs" : "  push pull legs  "
            }))
            .ToList();

        int progSuccess = 0;
        int progConflicts = 0;
        foreach (var t in programTasks)
        {
            try
            {
                await t;
                progSuccess++;
            }
            catch (InvalidOperationException)
            {
                progConflicts++;
            }
        }

        Assert.Equal(1, progSuccess);
        Assert.Equal(9, progConflicts);

        var exTasks = Enumerable.Range(0, 10)
            .Select(i => _exerciseRepo.AddAsync(new Exercise
            {
                Name = i % 2 == 0 ? "Уникальный жим" : "  уникальный жим ",
                Type = ExerciseType.Compound
            }))
            .ToList();

        int exSuccess = 0;
        int exConflicts = 0;
        foreach (var t in exTasks)
        {
            try
            {
                await t;
                exSuccess++;
            }
            catch (InvalidOperationException)
            {
                exConflicts++;
            }
        }

        Assert.Equal(1, exSuccess);
        Assert.Equal(9, exConflicts);
    }

    [Fact]
    public async Task B4_ConcurrentStartSessionAndAddExercises_KeepsSingleActiveSessionAndContiguousOrder()
    {
        var startTasks = Enumerable.Range(1, 8)
            .Select(i => _sessionRepo.StartEmptySessionAsync($"Session {i}"))
            .ToList();

        var sessionIds = await Task.WhenAll(startTasks);

        var conn = await _db.GetConnectionAsync();
        var activeSessions = await conn.Table<WorkoutSession>()
            .Where(s => s.FinishedAt == null)
            .ToListAsync();

        Assert.Single(activeSessions);

        var activeId = activeSessions[0].Id;
        Assert.Contains(activeId, sessionIds);

        var addExTasks = Enumerable.Range(1, 10)
            .Select(i => _sessionRepo.AddExerciseToSessionAsync(activeId, i % 2 == 0 ? _benchExerciseId : _secondExerciseId))
            .ToList();

        var added = await Task.WhenAll(addExTasks);
        Assert.Equal(Enumerable.Range(1, 10), added.Select(a => a.Order).OrderBy(o => o));
    }

    [Fact]
    public async Task B3_ImportLegacyV1JsonWithDuplicateSchedules_DeduplicatesAndRemapsSessionLinks()
    {
        var conn = await _db.GetConnectionAsync();
        var ex = await conn.Table<Exercise>().FirstAsync();

        var legacyJson = $$"""
        {
          "metadata": { "schemaVersion": 1, "appName": "Myonic", "exportedAt": "2026-05-01T12:00:00Z" },
          "exercises": [
            { "id": {{ex.Id}}, "name": "{{ex.Name}}", "type": {{(int)ex.Type}}, "isCustom": false, "isArchived": false }
          ],
          "programs": [
            { "id": 1, "name": "Imported Prog", "isArchived": false }
          ],
          "workouts": [
            { "id": 1, "programId": 1, "name": "Day 1", "order": 1, "defaultDayOfWeek": 1 }
          ],
          "schedules": [
            { "id": 10, "programWorkoutId": 1, "date": "2026-05-04T00:00:00", "originalDate": "2026-05-04T00:00:00", "status": 0 },
            { "id": 11, "programWorkoutId": 1, "date": "2026-05-04T00:00:00", "originalDate": "2026-05-04T00:00:00", "status": 1 }
          ],
          "sessions": [
            { "id": 20, "scheduledWorkoutId": 10, "title": "Day 1", "startedAt": "2026-05-04T09:00:00", "finishedAt": "2026-05-04T10:00:00" }
          ]
        }
        """;

        var summary = await _backupService.ImportFromJsonAsync(legacyJson);
        Assert.True(summary.Success, summary.ErrorMessage);

        var importedSchedules = await conn.Table<ScheduledWorkout>().ToListAsync();
        Assert.Single(importedSchedules);
        Assert.Equal(11, importedSchedules[0].Id);
        Assert.Equal(ScheduledWorkoutStatus.Completed, importedSchedules[0].Status);

        var session = await conn.FindAsync<WorkoutSession>(20);
        Assert.NotNull(session);
        Assert.Equal(11, session.ScheduledWorkoutId);
    }

    [Fact]
    public async Task B4_ConcurrentExerciseRemoveAndReference_NeverViolatesForeignKey()
    {
        for (int round = 0; round < 5; round++)
        {
            var customExId = await _exerciseRepo.AddAsync(new Exercise
            {
                Name = $"RaceExercise_{round}_{Guid.NewGuid():N}",
                Type = ExerciseType.Isolation
            });

            var removeTask = _exerciseRepo.RemoveAsync(customExId);
            var addToProgramTask = Task.Run(async () =>
            {
                try
                {
                    await _programExerciseRepo.AddAsync(new ProgramExercise
                    {
                        ProgramWorkoutId = _workoutId,
                        ExerciseId = customExId,
                        Sets = 3,
                        Reps = 10
                    });
                }
                catch (SQLiteException)
                {
                    // Ожидаемо, если RemoveAsync успел удалить до вставки (FK RESTRICT)
                }
            });

            await Task.WhenAll(removeTask, addToProgramTask);
        }

        var conn = await _db.GetConnectionAsync();
        Assert.Equal("ok", await conn.ExecuteScalarAsync<string>("PRAGMA integrity_check"));
        Assert.Empty(await conn.QueryScalarsAsync<string>("PRAGMA foreign_key_check"));
    }

    // ==================== B6: Concurrent SQLite restore vs active DB traffic ====================

    [Fact]
    public async Task B6_ConcurrentRestoreSqliteBackup_UnderActiveReadsAndWrites_CompletesWithoutConnectionErrors()
    {
        // Готовим состояние A в резервной копии
        var backupProgramId = await _programRepo.AddProgramAsync(new TrainingProgram { Name = "State A Program" });
        Assert.True(backupProgramId > 0);
        var backupInfo = await _backupService.CreateSqliteBackupAsync();

        try
        {
            // Добавляем данные состояния B, которые будут откачены восстановлением
            await _programRepo.AddProgramAsync(new TrainingProgram { Name = "State B Ephemeral Program" });

            using var cts = new CancellationTokenSource();
            var workers = Enumerable.Range(0, 6).Select(workerIdx => Task.Run(async () =>
            {
                for (int step = 0; step < 25 && !cts.IsCancellationRequested; step++)
                {
                    if (workerIdx % 2 == 0)
                    {
                        _ = await _programRepo.GetSummariesAsync();
                        _ = await _scheduleRepo.GetPlannedWorkoutsForDateAsync(DateTime.Today.AddDays(step % 7));
                    }
                    else
                    {
                        await _scheduleRepo.EnsureScheduledWorkoutsForRangeAsync(
                            DateTime.Today.AddDays(step),
                            DateTime.Today.AddDays(step + 3));
                    }
                }
            })).ToList();

            // Запускаем восстановление параллельно с активной нагрузкой чтения и записи
            await Task.Delay(15);
        var restored = await _backupService.RestoreSqliteBackupAsync(backupInfo.FilePath);
        Assert.True(restored);

            await Task.WhenAll(workers);

            var summariesAfter = await _programRepo.GetSummariesAsync();
            Assert.Contains(summariesAfter, p => p.Name == "State A Program");

            var conn = await _db.GetConnectionAsync();
            Assert.Equal("ok", await conn.ExecuteScalarAsync<string>("PRAGMA integrity_check"));
            Assert.Empty(await conn.QueryScalarsAsync<string>("PRAGMA foreign_key_check"));
        }
        finally
        {
            if (File.Exists(backupInfo.FilePath))
            {
                File.Delete(backupInfo.FilePath);
            }
        }
    }

    // ==================== B8: UTC / Local DateTime & DateTimeKind preservation ====================

    [Fact]
    public async Task B8_AllRepositories_PreserveUtcKindForInstantsAndUnspecifiedForCalendarDates()
    {
        var sessionId = await _sessionRepo.StartSessionFromProgramWorkoutAsync(_workoutId);
        var addedEx = await _sessionRepo.AddExerciseToSessionAsync(sessionId, _benchExerciseId);
        var weId = addedEx.WorkoutExerciseId;

        var set = await _sessionRepo.AddSetAsync(weId, 100, 5, 8.0);
        await _prRepo.CheckAndRecordNewPrsAsync(weId, set.Id, 100, 5);
        await _sessionRepo.FinishSessionAsync(sessionId);

        // Проверяем все timestamp-поля на DateTimeKind.Utc после чтения из SQLite
        var loadedDetail = await _sessionRepo.GetSessionDetailAsync(sessionId);
        Assert.NotNull(loadedDetail);
        Assert.Equal(DateTimeKind.Utc, loadedDetail.StartedAt.Kind);
        Assert.NotNull(loadedDetail.FinishedAt);
        Assert.Equal(DateTimeKind.Utc, loadedDetail.FinishedAt.Value.Kind);
        Assert.Equal(DateTimeKind.Utc, loadedDetail.Exercises[0].Sets[0].CompletedAt.Kind);

        var past = await _sessionRepo.GetPastSessionsAsync();
        Assert.All(past, p =>
        {
            Assert.Equal(DateTimeKind.Utc, p.StartedAt.Kind);
            Assert.Equal(DateTimeKind.Utc, p.FinishedAt.Kind);
        });

        var prs = await _prRepo.GetAllAsync();
        Assert.All(prs, pr => Assert.Equal(DateTimeKind.Utc, pr.AchievedAt.Kind));

        // Проверяем конвертацию Local DateTime -> UTC при ручном добавлении PR
        var localTime = new DateTime(2026, 4, 15, 18, 30, 0, DateTimeKind.Local);
        var manualPrId = await _prRepo.AddManualRecordAsync(_secondExerciseId, RecordType.MaxWeight, 55, 8, localTime);
        var loadedPrs = await _prRepo.GetByExerciseAsync(_secondExerciseId);
        var savedPr = loadedPrs.First(p => p.Id == manualPrId);
        Assert.Equal(DateTimeKind.Utc, savedPr.AchievedAt.Kind);
        Assert.Equal(localTime.ToUniversalTime(), savedPr.AchievedAt);

        // Проверяем календарные даты (BodyMeasurement.Date / Goal.TargetDate / ScheduledWorkout.Date)
        var targetDate = new DateTime(2026, 6, 15, 14, 25, 0, DateTimeKind.Local);
        var bmId = await _bodyRepo.AddAsync(new BodyMeasurement { Date = targetDate, WeightKg = 80 });
        var loadedBm = await _bodyRepo.GetByIdAsync(bmId);
        Assert.NotNull(loadedBm);
        Assert.Equal(new DateTime(2026, 6, 15), loadedBm.Date);
        Assert.Equal(DateTimeKind.Unspecified, loadedBm.Date.Kind);
        Assert.Equal(DateTimeKind.Utc, loadedBm.CreatedAt.Kind);

        var goalId = await _goalRepo.AddAsync(new Goal
        {
            Title = "Date Kind Goal",
            Type = GoalType.BodyWeight,
            StartValue = 82,
            TargetValue = 78,
            TargetDate = targetDate
        });
        var loadedGoal = await _goalRepo.GetByIdAsync(goalId);
        Assert.NotNull(loadedGoal);
        Assert.Equal(new DateTime(2026, 6, 15), loadedGoal.TargetDate);
        Assert.Equal(DateTimeKind.Unspecified, loadedGoal.TargetDate!.Value.Kind);
        Assert.Equal(DateTimeKind.Utc, loadedGoal.CreatedAt.Kind);

        var scheduled = await _scheduleRepo.ScheduleWorkoutAsync(_workoutId, targetDate);
        Assert.Equal(new DateTime(2026, 6, 15), scheduled.Date);
        Assert.Equal(DateTimeKind.Unspecified, scheduled.Date.Kind);

        // JSON экспорт -> импорт сохраняет консистентность DateTime
        var exportPath = await _backupService.ExportToJsonAsync();
        try
        {
            var json = await File.ReadAllTextAsync(exportPath);
            Assert.Contains("Z\"", json); // UTC timestamps serialize with explicit Z suffix

            await using var stream = File.OpenRead(exportPath);
            var importSummary = await _backupService.ImportFromJsonStreamAsync(stream);
            Assert.True(importSummary.Success, importSummary.ErrorMessage);

            var reimportedDetail = await _sessionRepo.GetSessionDetailAsync(sessionId);
            Assert.NotNull(reimportedDetail);
            Assert.Equal(DateTimeKind.Utc, reimportedDetail.StartedAt.Kind);
            Assert.Equal(loadedDetail.StartedAt, reimportedDetail.StartedAt);
        }
        finally
        {
            if (File.Exists(exportPath)) File.Delete(exportPath);
        }
    }

    [Fact]
    public async Task B8_GeminiFilterHistoryByDays_DoesNotMisshiftUnspecifiedUtcTimestamp()
    {
        // Эмулируем историю, где Date имеет Kind == Unspecified (как могло прийти из SQLite),
        // но фактическое значение — 1 час назад в UTC. Старый код вызывал ToUniversalTime(),
        // сдвигая время в положительных часовых поясах на смещение назад.
        var oneHourAgoUtc = DateTime.UtcNow.AddHours(-1);
        var unspecifiedUtc = DateTime.SpecifyKind(oneHourAgoUtc, DateTimeKind.Unspecified);

        string capturedPrompt = string.Empty;
        var handler = new StubHttpHandler(async req =>
        {
            capturedPrompt = await req.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                {"candidates":[{"content":{"parts":[{"text":"OK"}]},"finishReason":"STOP"}]}
                """, Encoding.UTF8, "application/json")
            };
        });

        var settings = new StubAiSettingsService();
        var fakeSessionRepo = new StubSessionRepository
        {
            History = new ExerciseHistorySummary
            {
                ExerciseId = 1,
                ExerciseName = "Жим лёжа",
                TotalSessionsCount = 2,
                TotalSetsCount = 2,
                Sessions =
                [
                    new ExerciseHistoryItem
                    {
                        SessionId = 101,
                        WorkoutTitle = "Recent Session",
                        Date = unspecifiedUtc,
                        MaxWeight = 100,
                        TotalVolume = 500,
                        Sets = [new ExerciseHistorySetItem { SetNumber = 1, Weight = 100, Reps = 5 }]
                    },
                    new ExerciseHistoryItem
                    {
                        SessionId = 100,
                        WorkoutTitle = "Old Session",
                        Date = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(-60), DateTimeKind.Unspecified),
                        MaxWeight = 80,
                        TotalVolume = 400,
                        Sets = [new ExerciseHistorySetItem { SetNumber = 1, Weight = 80, Reps = 5 }]
                    }
                ]
            }
        };

        using var client = new HttpClient(handler);
        var service = new GeminiAiAnalysisService(settings, fakeSessionRepo, client);

        // Фильтрация за 1 день (days = 1) должна сохранить Recent Session, не потеряв её из-за Kind == Unspecified
        var result = await service.AnalyzeExerciseProgressAsync(1, days: 1);

        Assert.True(result.IsSuccess);
        Assert.Contains("Recent Session", capturedPrompt);
        Assert.DoesNotContain("Old Session", capturedPrompt);
    }

    [Fact]
    public async Task B8_DateTimeNormalization_NormalizesLocalUtcAndUnspecifiedCorrectly()
    {
        var utc = new DateTime(2026, 7, 10, 12, 0, 0, DateTimeKind.Utc);
        var local = utc.ToLocalTime();
        var unspec = DateTime.SpecifyKind(utc, DateTimeKind.Unspecified);

        Assert.Equal(utc, DateTimeNormalization.NormalizeInputToUtc(utc));
        Assert.Equal(utc, DateTimeNormalization.NormalizeInputToUtc(local));
        Assert.Equal(utc, DateTimeNormalization.NormalizeInputToUtc(unspec));
        Assert.Equal(DateTimeKind.Utc, DateTimeNormalization.NormalizeStorageToUtc(unspec).Kind);

        var calDate = DateTimeNormalization.NormalizeCalendarDate(new DateTime(2026, 7, 10, 23, 55, 0, DateTimeKind.Local));
        Assert.Equal(new DateTime(2026, 7, 10), calDate);
        Assert.Equal(DateTimeKind.Unspecified, calDate.Kind);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request);
    }

    private sealed class StubAiSettingsService : IAiSettingsService
    {
        public AiProviderType Provider { get; set; } = AiProviderType.Gemini;
        public Task<string?> GetApiKeyAsync() => Task.FromResult<string?>("test-key");
        public Task SaveApiKeyAsync(string? apiKey) => Task.CompletedTask;
        public string GetSelectedModel() => "gemini-2.5-flash";
        public void SaveSelectedModel(string modelName) { }
        public string GetBaseUrl() => "https://generativelanguage.googleapis.com";
        public void SaveBaseUrl(string baseUrl) { }
        public Task<bool> IsConfiguredAsync() => Task.FromResult(true);
        public IReadOnlyList<string> GetModelsForProvider(AiProviderType provider) => AiProviderDefaults.GetDefaultModels(provider);
    }

    private sealed class StubSessionRepository : IWorkoutSessionRepository
    {
        public ExerciseHistorySummary History { get; set; } = new();
        public Task<ExerciseHistorySummary> GetExerciseHistoryAsync(int exerciseId) => Task.FromResult(History);
        public Task<ActiveSessionSummary?> GetActiveSessionSummaryAsync() => Task.FromResult<ActiveSessionSummary?>(null);
        public Task<int> StartSessionFromProgramWorkoutAsync(int programWorkoutId, int? scheduledWorkoutId = null) => Task.FromResult(0);
        public Task<int> StartEmptySessionAsync(string title) => Task.FromResult(0);
        public Task<SessionExerciseDetail> AddExerciseToSessionAsync(int sessionId, int exerciseId) => throw new NotImplementedException();
        public Task DeleteExerciseFromSessionAsync(int workoutExerciseId) => Task.CompletedTask;
        public Task<WorkoutSessionDetail?> GetSessionDetailAsync(int sessionId) => Task.FromResult<WorkoutSessionDetail?>(null);
        public Task<SetEntry> AddSetAsync(int workoutExerciseId, double weight, int reps, double? rpe, string? comment = null) => throw new NotImplementedException();
        public Task DeleteSetAsync(int setId) => Task.CompletedTask;
        public Task FinishSessionAsync(int sessionId, string? comment = null) => Task.CompletedTask;
        public Task DiscardSessionAsync(int sessionId) => Task.CompletedTask;
        public Task<IReadOnlyList<PastWorkoutSummary>> GetPastSessionsAsync() => Task.FromResult<IReadOnlyList<PastWorkoutSummary>>([]);
        public Task<int> GetCompletedSessionsCountAsync() => Task.FromResult(0);
        public Task<IReadOnlyList<DateTime>> GetCompletedSessionDatesAsync(DateTime fromDate, DateTime toDate) => Task.FromResult<IReadOnlyList<DateTime>>([]);
        public Task<IReadOnlyList<WorkoutSessionDetail>> GetSessionsForDateAsync(DateTime date) => Task.FromResult<IReadOnlyList<WorkoutSessionDetail>>([]);
        public Task<AnalyticsSummary> GetAnalyticsSummaryAsync(AnalyticsPeriod period = AnalyticsPeriod.Days30) => Task.FromResult(new AnalyticsSummary());
    }
}
