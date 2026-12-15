using Myonic.Core.Models;
using Myonic.Core.Repositories;
using SQLite;

namespace Myonic.Data.Repositories;

public sealed class ExerciseRepository : IExerciseRepository
{
    private readonly MyonicDatabase _database;

    public ExerciseRepository(MyonicDatabase database) => _database = database;

    public async Task<IReadOnlyList<Exercise>> GetAllAsync(
        string? search = null,
        MuscleGroup? muscleGroup = null,
        ExerciseType? type = null,
        bool includeArchived = false)
    {
        return await _database.ReadAsync<IReadOnlyList<Exercise>>(async db =>
        {
            var query = db.Table<Exercise>();
            if (!includeArchived)
                query = query.Where(e => e.IsArchived == false);

            if (type.HasValue)
            {
                var t = type.Value;
                query = query.Where(e => e.Type == t);
            }

            var items = await query.ToListAsync();

            if (muscleGroup.HasValue && muscleGroup.Value != MuscleGroup.None)
            {
                var mg = muscleGroup.Value;
                items = items.Where(e => e.MuscleGroup == mg || e.SecondaryMuscleGroup == mg).ToList();
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var text = search.Trim();
                items = items.Where(e => e.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            return items.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        });
    }

    public Task<Exercise?> GetByIdAsync(int id)
    {
        return _database.ReadAsync<Exercise?>(db => db.FindAsync<Exercise?>(id));
    }

    public Task<int> AddAsync(Exercise exercise)
    {
        exercise.Name = NormalizeName(exercise.Name);
        exercise.IsCustom = true;
        exercise.IsArchived = false;

        return _database.WriteAsync(conn =>
        {
            EnsureNameIsUnique(conn, exercise.Name, exceptId: 0);
            conn.Insert(exercise);
            return exercise.Id;
        });
    }

    public Task UpdateAsync(Exercise exercise)
    {
        exercise.Name = NormalizeName(exercise.Name);

        return _database.WriteAsync(conn =>
        {
            EnsureNameIsUnique(conn, exercise.Name, exceptId: exercise.Id);
            conn.Update(exercise);
        });
    }

    public Task<ExerciseRemoval> RemoveAsync(int id)
    {
        return _database.WriteAsync(conn =>
        {
            var used = conn.ExecuteScalar<int>(
                """
                SELECT EXISTS (
                    SELECT 1 FROM ProgramExercise WHERE ExerciseId = ?
                    UNION ALL SELECT 1 FROM WorkoutExercise WHERE ExerciseId = ?
                    UNION ALL SELECT 1 FROM PersonalRecord WHERE ExerciseId = ?
                )
                """, id, id, id) > 0;

            if (used)
            {
                conn.Execute("UPDATE Exercise SET IsArchived = 1 WHERE Id = ?", id);
                return ExerciseRemoval.Archived;
            }

            conn.Execute("DELETE FROM Exercise WHERE Id = ?", id);
            return ExerciseRemoval.Deleted;
        });
    }

    private static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Название упражнения не может быть пустым.", nameof(name));
        return name.Trim();
    }

    private static void EnsureNameIsUnique(SQLiteConnection conn, string name, int exceptId)
    {
        var existing = conn.Query<Exercise>(
            "SELECT Id, Name FROM Exercise WHERE IsArchived = 0 AND Id != ?", exceptId);
        if (existing.Any(e => e.Id != exceptId && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Упражнение «{name}» уже существует.");
    }
}
