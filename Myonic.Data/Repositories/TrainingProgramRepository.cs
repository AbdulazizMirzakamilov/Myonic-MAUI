using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Time;
using SQLite;

namespace Myonic.Data.Repositories;

public sealed class TrainingProgramRepository : ITrainingProgramRepository
{
    private readonly MyonicDatabase _database;

    public TrainingProgramRepository(MyonicDatabase database) => _database = database;

    public Task<int> GetCountAsync()
    {
        return _database.ReadAsync(db =>
            db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM TrainingProgram WHERE IsArchived = 0"));
    }

    public async Task<IReadOnlyList<ProgramSummary>> GetSummariesAsync()
    {
        return await _database.ReadAsync<IReadOnlyList<ProgramSummary>>(async db =>
        {
            var items = await db.QueryAsync<ProgramSummary>(
                """
                SELECT p.Id, p.Name, p.Description, p.IsActive,
                       (SELECT COUNT(*) FROM ProgramWorkout w WHERE w.ProgramId = p.Id) AS WorkoutCount
                FROM TrainingProgram p
                WHERE p.IsArchived = 0
                """);

            // Сортировка в C#, потому что ORDER BY в SQLite не умеет кириллицу без учёта регистра
            return items.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        });
    }

    public Task<TrainingProgram?> GetProgramAsync(int id)
    {
        return _database.ReadAsync<TrainingProgram?>(db => db.FindAsync<TrainingProgram?>(id));
    }

    public Task<IReadOnlyList<ProgramDetailOverview>> GetAllProgramOverviewsAsync()
    {
        return _database.ReadTransactionAsync(db =>
        {
            var programs = db.Table<TrainingProgram>()
                .Where(p => !p.IsArchived)
                .ToList();

            if (programs.Count == 0)
                return [];

            var workouts = db.Query<ProgramWorkout>(
                """
                SELECT pw.* FROM ProgramWorkout pw
                INNER JOIN TrainingProgram p ON p.Id = pw.ProgramId
                WHERE p.IsArchived = 0
                ORDER BY pw."Order" ASC, pw.Id ASC
                """);

            var exerciseRows = db.Query<ProgramWorkoutExercisePreview>(
                """
                SELECT pe.Id, pe.ProgramWorkoutId, pe.ExerciseId, e.Name AS ExerciseName,
                       pe."Order", pe.Sets, pe.Reps, pe.RepsMax, pe.Weight, pe.Rpe, pe.RpeMax, pe.RestSeconds, pe.Notes
                FROM ProgramExercise pe
                INNER JOIN ProgramWorkout pw ON pw.Id = pe.ProgramWorkoutId
                INNER JOIN TrainingProgram p ON p.Id = pw.ProgramId
                INNER JOIN Exercise e ON e.Id = pe.ExerciseId
                WHERE p.IsArchived = 0
                ORDER BY pw."Order" ASC, pe."Order" ASC, pe.Id ASC
                """);

            return BuildProgramOverviews(programs, workouts, exerciseRows);
        });
    }

    public Task<ProgramDetailOverview?> GetProgramOverviewAsync(int programId)
    {
        return _database.ReadTransactionAsync(db =>
        {
            var program = db.Find<TrainingProgram>(programId);
            if (program is null) return null;

            var workouts = db.Table<ProgramWorkout>()
                .Where(w => w.ProgramId == programId)
                .OrderBy(w => w.Order)
                .ThenBy(w => w.Id)
                .ToList();

            var exerciseRows = db.Query<ProgramWorkoutExercisePreview>(
                """
                SELECT pe.Id, pe.ProgramWorkoutId, pe.ExerciseId, e.Name AS ExerciseName,
                       pe."Order", pe.Sets, pe.Reps, pe.RepsMax, pe.Weight, pe.Rpe, pe.RpeMax, pe.RestSeconds, pe.Notes
                FROM ProgramExercise pe
                INNER JOIN ProgramWorkout pw ON pw.Id = pe.ProgramWorkoutId
                INNER JOIN Exercise e ON e.Id = pe.ExerciseId
                WHERE pw.ProgramId = ?
                ORDER BY pw."Order" ASC, pe."Order" ASC, pe.Id ASC
                """,
                programId);

            return BuildProgramOverviews([program], workouts, exerciseRows).FirstOrDefault();
        });
    }

    private static IReadOnlyList<ProgramDetailOverview> BuildProgramOverviews(
        IEnumerable<TrainingProgram> programs,
        IEnumerable<ProgramWorkout> workouts,
        IReadOnlyList<ProgramWorkoutExercisePreview> exerciseRows)
    {
        foreach (var row in exerciseRows)
        {
            row.SummaryText = PlanTextFormatter.Format(row.Sets, row.Reps, row.RepsMax, row.Weight, row.Rpe, row.RpeMax);
        }

        var byWorkout = exerciseRows
            .GroupBy(r => r.ProgramWorkoutId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ProgramWorkoutExercisePreview>)g.ToList());

        var workoutsByProgram = workouts
            .GroupBy(w => w.ProgramId)
            .ToDictionary(g => g.Key, g => g.OrderBy(w => w.Order).ToList());

        var result = new List<ProgramDetailOverview>();
        foreach (var program in programs.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            workoutsByProgram.TryGetValue(program.Id, out var programWorkouts);
            programWorkouts ??= [];

            var workoutOverviews = new List<ProgramWorkoutOverview>(programWorkouts.Count);
            foreach (var w in programWorkouts)
            {
                byWorkout.TryGetValue(w.Id, out var list);
                list ??= [];

                workoutOverviews.Add(new ProgramWorkoutOverview
                {
                    Id = w.Id,
                    ProgramId = w.ProgramId,
                    Name = w.Name,
                    Order = w.Order,
                    DefaultDayOfWeek = w.DefaultDayOfWeek,
                    ExerciseCount = list.Count,
                    TotalSets = list.Sum(x => x.Sets),
                    Exercises = list
                });
            }

            result.Add(new ProgramDetailOverview
            {
                Id = program.Id,
                Name = program.Name,
                Description = program.Description,
                IsActive = program.IsActive,
                Workouts = workoutOverviews
            });
        }

        return result;
    }

    public Task<int> AddProgramAsync(TrainingProgram program)
    {
        program.Name = NormalizeName(program.Name, "Название программы");

        return _database.WriteAsync(conn =>
        {
            EnsureProgramNameIsUnique(conn, program.Name, exceptId: 0);
            conn.Insert(program);
            return program.Id;
        });
    }

    public Task UpdateProgramAsync(TrainingProgram program)
    {
        program.Name = NormalizeName(program.Name, "Название программы");

        return _database.WriteAsync(conn =>
        {
            EnsureProgramNameIsUnique(conn, program.Name, exceptId: program.Id);
            conn.Update(program);
        });
    }

    public Task DeleteProgramAsync(int id)
    {
        return _database.WriteAsync(conn =>
        {
            // Тренировки и расписание удалятся каскадом, история сохранится
            conn.Execute("DELETE FROM TrainingProgram WHERE Id = ?", id);
        });
    }

    public Task SetActiveProgramAsync(int programId)
    {
        return _database.WriteAsync(conn =>
        {
            var target = conn.Find<TrainingProgram>(programId)
                ?? throw new InvalidOperationException($"Программа с ID {programId} не найдена.");
            if (target.IsArchived)
            {
                throw new InvalidOperationException("Нельзя сделать архивную программу основной.");
            }

            conn.Execute("UPDATE TrainingProgram SET IsActive = 0");
            conn.Execute("UPDATE TrainingProgram SET IsActive = 1 WHERE Id = ?", programId);
        });
    }

    public async Task<IReadOnlyList<ProgramWorkout>> GetWorkoutsAsync(int programId)
    {
        return await _database.ReadAsync<IReadOnlyList<ProgramWorkout>>(async db =>
            await db.Table<ProgramWorkout>()
                .Where(w => w.ProgramId == programId)
                .OrderBy(w => w.Order)
                .ThenBy(w => w.Id)
                .ToListAsync());
    }

    public Task<ProgramWorkout?> GetWorkoutAsync(int id)
    {
        return _database.ReadAsync<ProgramWorkout?>(db => db.FindAsync<ProgramWorkout?>(id));
    }

    public Task<int> AddWorkoutAsync(ProgramWorkout workout)
    {
        workout.Name = NormalizeName(workout.Name, "Название тренировки");

        return _database.WriteAsync(conn =>
        {
            var maxOrder = conn.ExecuteScalar<int>(
                """SELECT COALESCE(MAX("Order"), 0) FROM ProgramWorkout WHERE ProgramId = ?""",
                workout.ProgramId);

            workout.Order = maxOrder + 1;
            conn.Insert(workout);
            return workout.Id;
        });
    }

    public Task UpdateWorkoutAsync(ProgramWorkout workout)
    {
        workout.Name = NormalizeName(workout.Name, "Название тренировки");

        return _database.WriteAsync(conn =>
        {
            conn.Update(workout);

            var today = DateTimeNormalization.NormalizeCalendarDate(DateTime.Today);
            var futurePlanned = conn.Table<ScheduledWorkout>()
                .Where(sw => sw.ProgramWorkoutId == workout.Id
                    && sw.Status == ScheduledWorkoutStatus.Planned
                    && sw.Date >= today)
                .ToList();

            var activeScheduledIds = conn.Table<WorkoutSession>()
                .Where(ws => ws.FinishedAt == null && ws.ScheduledWorkoutId != null)
                .ToList()
                .Select(ws => ws.ScheduledWorkoutId!.Value)
                .ToHashSet();

            foreach (var sw in futurePlanned)
            {
                // Удаляем только автоматически сгенерированные немодифицированные записи,
                // чей день недели больше не совпадает с DefaultDayOfWeek
                if (sw.OriginalDate.HasValue
                    && sw.OriginalDate.Value.Date == sw.Date.Date
                    && !activeScheduledIds.Contains(sw.Id)
                    && sw.Date.DayOfWeek != workout.DefaultDayOfWeek)
                {
                    conn.Delete(sw);
                }
            }
        });
    }

    public Task DeleteWorkoutAsync(int id)
    {
        return _database.WriteAsync(conn =>
        {
            conn.Execute("DELETE FROM ProgramWorkout WHERE Id = ?", id);
        });
    }

    private static string NormalizeName(string name, string fieldTitle)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException($"{fieldTitle} не может быть пустым.", nameof(name));
        return name.Trim();
    }

    private static void EnsureProgramNameIsUnique(SQLiteConnection conn, string name, int exceptId)
    {
        var existing = conn.Query<TrainingProgram>(
            "SELECT Id, Name FROM TrainingProgram WHERE IsArchived = 0 AND Id != ?", exceptId);
        if (existing.Any(p => p.Id != exceptId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Программа «{name}» уже существует.");
    }
}
