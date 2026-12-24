using System.Text.Json;
using Myonic.Core.Models;
using Myonic.Core.Programs;
using Myonic.Core.Services;
using Myonic.Core.Validation;
using SQLite;

namespace Myonic.Data.Services;

public sealed class TexasMethodProgramBuilder : ITexasMethodProgramBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly MyonicDatabase _database;

    public TexasMethodProgramBuilder(MyonicDatabase database) => _database = database;

    public Task<int> CreateOrUpdateCycleProgramAsync(
        TexasMethodOptions options,
        int startWeekIndex = 1,
        int? existingProgramId = null)
    {
        var weeks = TexasMethodEngine.GenerateCycle(options);
        var selected = weeks.FirstOrDefault(w => w.Index == startWeekIndex)
            ?? throw new ArgumentOutOfRangeException(
                nameof(startWeekIndex),
                $"Неделя с индексом {startWeekIndex} не найдена в сгенерированном цикле.");

        var configJson = JsonSerializer.Serialize(options, JsonOptions);
        var totalWeeks = weeks.Count;

        return _database.WriteAsync(conn =>
        {
            var existingExercises = conn.Table<Exercise>()
                .Where(e => e.IsArchived == false)
                .ToList();

            TrainingProgram program;
            ProgramCycle? cycle = null;

            if (existingProgramId.HasValue && existingProgramId.Value > 0)
            {
                program = conn.Find<TrainingProgram>(existingProgramId.Value)
                    ?? throw new InvalidOperationException($"Программа с ID {existingProgramId.Value} не найдена.");
                cycle = conn.Table<ProgramCycle>()
                    .FirstOrDefault(c => c.ProgramId == program.Id);
            }
            else
            {
                var hasAnyActive = conn.ExecuteScalar<int>(
                    "SELECT EXISTS (SELECT 1 FROM TrainingProgram WHERE IsArchived = 0 AND IsActive = 1)") > 0;
                program = new TrainingProgram
                {
                    Name = "Техасский метод",
                    IsArchived = false,
                    IsActive = !hasAnyActive
                };
            }

            program.Description = BuildProgramDescription(options, selected, totalWeeks);
            if (program.Id == 0)
            {
                conn.Insert(program);
            }
            else
            {
                conn.Update(program);
            }

            ApplyWeekToProgramWorkouts(conn, existingExercises, program.Id, selected);

            if (cycle == null)
            {
                cycle = new ProgramCycle
                {
                    ProgramId = program.Id,
                    CycleType = ProgramCycle.TexasMethodType,
                    CurrentWeekIndex = selected.Index,
                    TotalWeeks = totalWeeks,
                    ConfigJson = configJson,
                    UpdatedAt = DateTime.UtcNow
                };
                conn.Insert(cycle);
            }
            else
            {
                cycle.CycleType = ProgramCycle.TexasMethodType;
                cycle.CurrentWeekIndex = selected.Index;
                cycle.TotalWeeks = totalWeeks;
                cycle.ConfigJson = configJson;
                cycle.UpdatedAt = DateTime.UtcNow;
                conn.Update(cycle);
            }

            return program.Id;
        });
    }

    public Task<TexasWeekPlan> SetCycleWeekAsync(int programId, int weekIndex)
    {
        return _database.WriteAsync(conn =>
        {
            var cycle = conn.Table<ProgramCycle>()
                .FirstOrDefault(c => c.ProgramId == programId)
                ?? throw new InvalidOperationException($"Для программы ID {programId} не найден цикл.");

            if (cycle.CycleType != ProgramCycle.TexasMethodType)
            {
                throw new InvalidOperationException($"Неподдерживаемый тип цикла: {cycle.CycleType}.");
            }

            var options = JsonSerializer.Deserialize<TexasMethodOptions>(cycle.ConfigJson, JsonOptions)
                ?? throw new InvalidOperationException("Не удалось прочитать настройки цикла программы.");

            var weeks = TexasMethodEngine.GenerateCycle(options);
            var selected = weeks.FirstOrDefault(w => w.Index == weekIndex)
                ?? throw new ArgumentOutOfRangeException(
                    nameof(weekIndex),
                    $"Неделя с индексом {weekIndex} не найдена в цикле (1–{weeks.Count}).");

            var program = conn.Find<TrainingProgram>(programId)
                ?? throw new InvalidOperationException($"Программа с ID {programId} не найдена.");

            program.Description = BuildProgramDescription(options, selected, weeks.Count);
            conn.Update(program);

            var existingExercises = conn.Table<Exercise>()
                .Where(e => e.IsArchived == false)
                .ToList();

            ApplyWeekToProgramWorkouts(conn, existingExercises, programId, selected);

            cycle.CurrentWeekIndex = selected.Index;
            cycle.TotalWeeks = weeks.Count;
            cycle.UpdatedAt = DateTime.UtcNow;
            conn.Update(cycle);

            return selected;
        });
    }

    private static string BuildProgramDescription(TexasMethodOptions options, TexasWeekPlan selected, int totalWeeks) =>
        $"{selected.DisplayLabel} из {totalWeeks} · {selected.PhaseDescription}\n" +
        $"Базовые 5ПМ: присед {options.Squat5Pm:0.#} кг, жим {options.Bench5Pm:0.#} кг, тяга {options.Deadlift5Pm:0.#} кг.";

    private static void ApplyWeekToProgramWorkouts(
        SQLiteConnection conn,
        List<Exercise> existingExercises,
        int programId,
        TexasWeekPlan selected)
    {
        var existingWorkouts = conn.Table<ProgramWorkout>()
            .Where(w => w.ProgramId == programId)
            .OrderBy(w => w.Order)
            .ThenBy(w => w.Id)
            .ToList();

        var days = new[] { selected.Day1, selected.Day2, selected.Day3 };
        for (int dayIndex = 0; dayIndex < days.Length; dayIndex++)
        {
            var day = days[dayIndex];
            var order = dayIndex + 1;

            // Обновляем существующий ProgramWorkout на месте, чтобы не рвать ссылки ScheduledWorkout
            var workout = existingWorkouts.FirstOrDefault(w => w.Order == order)
                ?? (dayIndex < existingWorkouts.Count ? existingWorkouts[dayIndex] : null);

            if (workout == null)
            {
                workout = new ProgramWorkout
                {
                    ProgramId = programId,
                    Name = day.ShortTitle,
                    Order = order,
                    DefaultDayOfWeek = day.DefaultDayOfWeek
                };
                conn.Insert(workout);
            }
            else
            {
                workout.Name = day.ShortTitle;
                workout.Order = order;
                workout.DefaultDayOfWeek = day.DefaultDayOfWeek;
                conn.Update(workout);
            }

            // Перезаписываем плановые упражнения этой недели (история WorkoutSession не затрагивается)
            conn.Execute("DELETE FROM ProgramExercise WHERE ProgramWorkoutId = ?", workout.Id);

            for (int exIndex = 0; exIndex < day.Exercises.Count; exIndex++)
            {
                var exPlan = day.Exercises[exIndex];
                var exerciseId = ResolveOrCreateExerciseId(conn, existingExercises, exPlan);

                var pe = new ProgramExercise
                {
                    ProgramWorkoutId = workout.Id,
                    ExerciseId = exerciseId,
                    Order = exIndex + 1,
                    Sets = exPlan.Sets,
                    Reps = exPlan.RepsMin,
                    RepsMax = exPlan.RepsMax,
                    Weight = exPlan.WeightKg,
                    Rpe = exPlan.RpeMin,
                    RpeMax = exPlan.RpeMax,
                    RestSeconds = exPlan.RestSeconds,
                    Notes = exPlan.Notes
                };

                ProgramExerciseValidator.Validate(pe);
                conn.Insert(pe);
            }
        }
    }

    private static int ResolveOrCreateExerciseId(
        SQLiteConnection conn,
        List<Exercise> existingExercises,
        TexasExercisePlan plan)
    {
        var match = existingExercises.FirstOrDefault(e =>
                string.Equals(e.Name, plan.CanonicalLookupName, StringComparison.OrdinalIgnoreCase))
            ?? existingExercises.FirstOrDefault(e =>
                string.Equals(e.Name, plan.Name, StringComparison.OrdinalIgnoreCase));

        if (match != null)
        {
            return match.Id;
        }

        var nameToCreate = string.IsNullOrWhiteSpace(plan.CanonicalLookupName)
            ? plan.Name.Trim()
            : plan.CanonicalLookupName.Trim();

        var created = new Exercise
        {
            Name = nameToCreate,
            Type = plan.Type,
            MuscleGroup = plan.PrimaryMuscleGroup,
            IsCustom = true,
            IsArchived = false
        };
        conn.Insert(created);
        existingExercises.Add(created);
        return created.Id;
    }
}
