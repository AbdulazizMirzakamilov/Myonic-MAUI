namespace Myonic.Data.Migrations;

public static class AddProgramCycle
{
    public static readonly IReadOnlyList<string> Statements =
    [
        """
        CREATE TABLE IF NOT EXISTS ProgramCycle (
            Id               INTEGER PRIMARY KEY AUTOINCREMENT,
            ProgramId        INTEGER NOT NULL UNIQUE REFERENCES TrainingProgram(Id) ON DELETE CASCADE,
            CycleType        TEXT    NOT NULL,
            CurrentWeekIndex INTEGER NOT NULL DEFAULT 1,
            TotalWeeks       INTEGER NOT NULL DEFAULT 12,
            ConfigJson       TEXT    NOT NULL DEFAULT '',
            UpdatedAt        TEXT    NOT NULL
        )
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS UX_ProgramCycle_ProgramId ON ProgramCycle(ProgramId)"
    ];
}
