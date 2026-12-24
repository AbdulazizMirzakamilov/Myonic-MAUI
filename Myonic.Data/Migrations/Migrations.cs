namespace Myonic.Data.Migrations;

public static class Migrations
{
    public static readonly IReadOnlyList<Migration> All =
    [
        new Migration(1, "Initial schema", InitialSchema.Statements),
        new Migration(2, "Seed default exercises", SeedExercises.Statements),
        new Migration(3, "Add rep and rpe ranges", AddRepAndRpeRanges.Statements),
        new Migration(4, "Add reps to personal record", AddRepsToPersonalRecord.Statements),
        new Migration(5, "Add muscle groups to exercise", AddMuscleGroupsToExercise.Statements),
        new Migration(6, "Add body measurements and goals", AddBodyMeasurementsAndGoals.Statements),
        new Migration(7, "Add performance indexes", AddPerformanceIndexes.Statements),
        new Migration(8, "Add scheduled workout unique constraint", AddScheduledWorkoutUniqueConstraint.Statements),
        new Migration(9, "Add user profile", AddUserProfile.Statements),
        new Migration(10, "Add program cycle", AddProgramCycle.Statements),
        new Migration(11, "Add training program IsActive flag", AddTrainingProgramIsActive.Statements)
    ];

    public static int LatestVersion => All.Max(m => m.Version);
}
