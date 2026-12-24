using Myonic.Core.Models;

namespace Myonic.Core.Repositories;

public class ProgramSummary
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public int WorkoutCount { get; set; }
}

public class ProgramWorkoutExercisePreview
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
    public int? RestSeconds { get; set; }
    public string? Notes { get; set; }
    public string SummaryText { get; set; } = string.Empty;
}

public class ProgramWorkoutOverview
{
    public int Id { get; set; }
    public int ProgramId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Order { get; set; }
    public DayOfWeek? DefaultDayOfWeek { get; set; }
    public int ExerciseCount { get; set; }
    public int TotalSets { get; set; }
    public IReadOnlyList<ProgramWorkoutExercisePreview> Exercises { get; set; } = [];
}

public class ProgramDetailOverview
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public IReadOnlyList<ProgramWorkoutOverview> Workouts { get; set; } = [];
    public int TotalExercises => Workouts.Sum(w => w.ExerciseCount);
    public int TotalSets => Workouts.Sum(w => w.TotalSets);
}

public interface ITrainingProgramRepository
{
    // Программы
    Task<int> GetCountAsync();
    Task<IReadOnlyList<ProgramSummary>> GetSummariesAsync();
    Task<IReadOnlyList<ProgramDetailOverview>> GetAllProgramOverviewsAsync();
    Task<TrainingProgram?> GetProgramAsync(int id);
    Task<ProgramDetailOverview?> GetProgramOverviewAsync(int programId);
    Task<int> AddProgramAsync(TrainingProgram program);
    Task UpdateProgramAsync(TrainingProgram program);
    Task DeleteProgramAsync(int id);
    Task SetActiveProgramAsync(int programId);

    // Тренировки внутри программы
    Task<IReadOnlyList<ProgramWorkout>> GetWorkoutsAsync(int programId);
    Task<ProgramWorkout?> GetWorkoutAsync(int id);
    Task<int> AddWorkoutAsync(ProgramWorkout workout);
    Task UpdateWorkoutAsync(ProgramWorkout workout);
    Task DeleteWorkoutAsync(int id);
}