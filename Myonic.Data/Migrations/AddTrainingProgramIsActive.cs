namespace Myonic.Data.Migrations;

public static class AddTrainingProgramIsActive
{
    public static readonly IReadOnlyList<string> Statements =
    [
        "ALTER TABLE TrainingProgram ADD COLUMN IsActive INTEGER NOT NULL DEFAULT 0"
    ];
}
