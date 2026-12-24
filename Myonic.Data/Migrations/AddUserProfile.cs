namespace Myonic.Data.Migrations;

public static class AddUserProfile
{
    public static readonly IReadOnlyList<string> Statements =
    [
        """
        CREATE TABLE IF NOT EXISTS UserProfile (
            Id         INTEGER PRIMARY KEY CHECK (Id = 1),
            Name       TEXT    NOT NULL DEFAULT '',
            BirthDate  TEXT,
            HeightCm   REAL,
            UpdatedAt  TEXT    NOT NULL
        )
        """
    ];
}
