namespace Myonic.Data.Migrations;

public static class AddScheduledWorkoutUniqueConstraint
{
    public static readonly IReadOnlyList<string> Statements =
    [
        // 1. Перенаправляем ссылки WorkoutSession.ScheduledWorkoutId на выигрышную запись для каждой пары (ProgramWorkoutId, Date)
        """
        UPDATE WorkoutSession
        SET ScheduledWorkoutId = (
            SELECT keep.Id
            FROM ScheduledWorkout cur
            INNER JOIN ScheduledWorkout keep
                ON keep.ProgramWorkoutId = cur.ProgramWorkoutId
               AND keep.Date = cur.Date
            WHERE cur.Id = WorkoutSession.ScheduledWorkoutId
            ORDER BY CASE keep.Status WHEN 1 THEN 3 WHEN 2 THEN 2 ELSE 1 END DESC, keep.Id ASC
            LIMIT 1
        )
        WHERE ScheduledWorkoutId IN (SELECT Id FROM ScheduledWorkout)
        """,

        // 2. Удаляем дублирующиеся записи ScheduledWorkout для одинаковой пары (ProgramWorkoutId, Date)
        """
        DELETE FROM ScheduledWorkout
        WHERE Id NOT IN (
            SELECT keep.Id
            FROM ScheduledWorkout keep
            WHERE keep.Id = (
                SELECT candidate.Id
                FROM ScheduledWorkout candidate
                WHERE candidate.ProgramWorkoutId = keep.ProgramWorkoutId
                  AND candidate.Date = keep.Date
                ORDER BY CASE candidate.Status WHEN 1 THEN 3 WHEN 2 THEN 2 ELSE 1 END DESC, candidate.Id ASC
                LIMIT 1
            )
        )
        """,

        // 3. Добавляем уникальное ограничение на (ProgramWorkoutId, Date) для предотвращения гонок и дублей
        "CREATE UNIQUE INDEX IF NOT EXISTS UX_ScheduledWorkout_ProgramWorkoutId_Date ON ScheduledWorkout(ProgramWorkoutId, Date)"
    ];
}
