using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Validation;
using SQLite;

namespace Myonic.Data.Repositories;

public sealed class ProgramExerciseRepository : IProgramExerciseRepository
{
    private readonly MyonicDatabase _database;

    public ProgramExerciseRepository(MyonicDatabase database) => _database = database;

    public async Task<IReadOnlyList<ProgramExerciseDetail>> GetByWorkoutIdAsync(int workoutId)
    {
        return await _database.ReadAsync<IReadOnlyList<ProgramExerciseDetail>>(async db =>
            await db.QueryAsync<ProgramExerciseDetail>(
                """
                SELECT pe.Id, pe.ProgramWorkoutId, pe.ExerciseId, e.Name AS ExerciseName, e.Type AS ExerciseType,
                       pe."Order", pe.Sets, pe.Reps, pe.RepsMax, pe.Weight, pe.Rpe, pe.RpeMax, pe.RestSeconds, pe.Notes
                FROM ProgramExercise pe
                INNER JOIN Exercise e ON e.Id = pe.ExerciseId
                WHERE pe.ProgramWorkoutId = ?
                ORDER BY pe."Order" ASC, pe.Id ASC
                """,
                workoutId));
    }

    public Task<ProgramExercise?> GetByIdAsync(int id)
    {
        return _database.ReadAsync<ProgramExercise?>(db => db.FindAsync<ProgramExercise?>(id));
    }

    public Task<int> AddAsync(ProgramExercise exercise)
    {
        ProgramExerciseValidator.Validate(exercise);

        return _database.WriteAsync(conn =>
        {
            if (exercise.Order <= 0)
            {
                var maxOrder = conn.ExecuteScalar<int>(
                    "SELECT IFNULL(MAX(\"Order\"), 0) FROM ProgramExercise WHERE ProgramWorkoutId = ?",
                    exercise.ProgramWorkoutId);
                exercise.Order = maxOrder + 1;
            }

            conn.Insert(exercise);
            return exercise.Id;
        });
    }

    public Task UpdateAsync(ProgramExercise exercise)
    {
        ProgramExerciseValidator.Validate(exercise);

        return _database.WriteAsync(conn => conn.Update(exercise));
    }

    public Task DeleteAsync(int id)
    {
        return _database.WriteAsync(conn =>
        {
            var item = conn.Find<ProgramExercise>(id);
            if (item == null) return;

            conn.Delete(item);

            var remaining = conn.Table<ProgramExercise>()
                .Where(e => e.ProgramWorkoutId == item.ProgramWorkoutId)
                .OrderBy(e => e.Order)
                .ThenBy(e => e.Id)
                .ToList();

            NormalizeOrders(conn, remaining);
        });
    }

    public Task MoveUpAsync(int id) => MoveRelativeAsync(id, delta: -1);

    public Task MoveDownAsync(int id) => MoveRelativeAsync(id, delta: 1);

    private Task MoveRelativeAsync(int id, int delta)
    {
        return _database.WriteAsync(conn =>
        {
            var current = conn.Find<ProgramExercise>(id);
            if (current == null) return;

            var ordered = conn.Table<ProgramExercise>()
                .Where(e => e.ProgramWorkoutId == current.ProgramWorkoutId)
                .OrderBy(e => e.Order)
                .ThenBy(e => e.Id)
                .ToList();

            var index = ordered.FindIndex(e => e.Id == id);
            var targetIndex = index + delta;
            if (index < 0 || targetIndex < 0 || targetIndex >= ordered.Count)
                return;

            (ordered[index], ordered[targetIndex]) = (ordered[targetIndex], ordered[index]);
            NormalizeOrders(conn, ordered);
        });
    }

    private static void NormalizeOrders(SQLiteConnection conn, List<ProgramExercise> items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            var expectedOrder = i + 1;
            if (items[i].Order != expectedOrder)
            {
                items[i].Order = expectedOrder;
                conn.Update(items[i]);
            }
        }
    }
}
