using Myonic.Core.Calculators;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Time;

namespace Myonic.Data.Repositories;

public sealed class PersonalRecordRepository : IPersonalRecordRepository
{
    private readonly MyonicDatabase _database;

    public PersonalRecordRepository(MyonicDatabase database) => _database = database;

    public Task<int> GetCountAsync()
    {
        return _database.ReadAsync(db => db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM PersonalRecord"));
    }

    public async Task<IReadOnlyList<PersonalRecordItem>> GetAllAsync()
    {
        return await _database.ReadAsync(async db =>
        {
            var rows = await db.QueryAsync<PersonalRecordRow>(
                @"SELECT pr.Id, pr.ExerciseId, e.Name AS ExerciseName, pr.Type, pr.Weight, pr.Reps, pr.AchievedAt, pr.SetEntryId
                  FROM PersonalRecord pr
                  JOIN Exercise e ON pr.ExerciseId = e.Id
                  ORDER BY pr.AchievedAt DESC");

            return (IReadOnlyList<PersonalRecordItem>)rows.Select(Map).ToList();
        });
    }

    public async Task<IReadOnlyList<PersonalRecordItem>> GetByExerciseAsync(int exerciseId)
    {
        return await _database.ReadAsync(async db =>
        {
            var rows = await db.QueryAsync<PersonalRecordRow>(
                @"SELECT pr.Id, pr.ExerciseId, e.Name AS ExerciseName, pr.Type, pr.Weight, pr.Reps, pr.AchievedAt, pr.SetEntryId
                  FROM PersonalRecord pr
                  JOIN Exercise e ON pr.ExerciseId = e.Id
                  WHERE pr.ExerciseId = ?
                  ORDER BY pr.AchievedAt DESC",
                exerciseId);

            return (IReadOnlyList<PersonalRecordItem>)rows.Select(Map).ToList();
        });
    }

    public async Task<PersonalRecordItem?> GetBestRecordAsync(int exerciseId, RecordType type)
    {
        return await _database.ReadAsync(async db =>
        {
            var rows = await db.QueryAsync<PersonalRecordRow>(
                @"SELECT pr.Id, pr.ExerciseId, e.Name AS ExerciseName, pr.Type, pr.Weight, pr.Reps, pr.AchievedAt, pr.SetEntryId
                  FROM PersonalRecord pr
                  JOIN Exercise e ON pr.ExerciseId = e.Id
                  WHERE pr.ExerciseId = ? AND pr.Type = ?
                  ORDER BY pr.Weight DESC, pr.Reps DESC, pr.AchievedAt DESC
                  LIMIT 1",
                exerciseId,
                (int)type);

            var first = rows.FirstOrDefault();
            return first == null ? null : Map(first);
        });
    }

    public Task<int> AddManualRecordAsync(int exerciseId, RecordType type, double weight, int reps, DateTime achievedAt)
    {
        if (weight <= 0)
            throw new ArgumentException("Вес должен быть больше 0.", nameof(weight));
        if (reps <= 0)
            throw new ArgumentException("Количество повторений должно быть больше 0.", nameof(reps));

        var normalizedAchievedAt = DateTimeNormalization.NormalizeInputToUtc(achievedAt);

        return _database.WriteAsync(conn =>
        {
            var ex = conn.Find<Exercise>(exerciseId);
            if (ex == null)
                throw new InvalidOperationException($"Упражнение с ID {exerciseId} не найдено.");

            var record = new PersonalRecord
            {
                ExerciseId = exerciseId,
                Type = type,
                Weight = weight,
                Reps = reps,
                AchievedAt = normalizedAchievedAt,
                SetEntryId = null
            };

            conn.Insert(record);
            GoalSyncHelper.SyncAfterRecordMutation(conn, [exerciseId]);
            return record.Id;
        });
    }

    public Task DeleteRecordAsync(int id)
    {
        return _database.WriteAsync(conn =>
        {
            var pr = conn.Find<PersonalRecord>(id);
            if (pr == null) return;

            conn.Delete<PersonalRecord>(id);
            GoalSyncHelper.SyncAfterRecordMutation(conn, [pr.ExerciseId]);
        });
    }

    public Task<IReadOnlyList<PersonalRecordItem>> CheckAndRecordNewPrsAsync(
        int workoutExerciseId,
        int setEntryId,
        double weight,
        int reps)
    {
        if (weight <= 0 || reps <= 0)
            return Task.FromResult<IReadOnlyList<PersonalRecordItem>>([]);

        return _database.WriteAsync<IReadOnlyList<PersonalRecordItem>>(conn =>
        {
            var we = conn.Find<WorkoutExercise>(workoutExerciseId);
            if (we == null) return [];

            var exercise = conn.Find<Exercise>(we.ExerciseId);
            if (exercise == null) return [];

            var newPrs = new List<PersonalRecordItem>();
            var now = DateTime.UtcNow;

            // Защита от повторной фиксации рекорда тем же SetEntryId при гонке или повторе запроса
            if (setEntryId > 0)
            {
                var existingForSet = conn.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM PersonalRecord WHERE SetEntryId = ?",
                    setEntryId);
                if (existingForSet > 0)
                {
                    return [];
                }
            }

            // 1. Проверяем MaxWeight - максимальный поднятый рабочий вес в подходе
            var currentMaxWeight = conn.ExecuteScalar<double?>(
                "SELECT MAX(Weight) FROM PersonalRecord WHERE ExerciseId = ? AND Type = ?",
                we.ExerciseId,
                (int)RecordType.MaxWeight);

            if (currentMaxWeight == null || weight > currentMaxWeight.Value)
            {
                var pr = new PersonalRecord
                {
                    ExerciseId = we.ExerciseId,
                    Type = RecordType.MaxWeight,
                    Weight = weight,
                    Reps = reps,
                    AchievedAt = now,
                    SetEntryId = setEntryId
                };
                conn.Insert(pr);
                newPrs.Add(new PersonalRecordItem
                {
                    Id = pr.Id,
                    ExerciseId = pr.ExerciseId,
                    ExerciseName = exercise.Name,
                    Type = pr.Type,
                    Weight = pr.Weight,
                    Reps = pr.Reps,
                    AchievedAt = pr.AchievedAt,
                    SetEntryId = pr.SetEntryId
                });
            }

            // 2. Для «Большой тройки» (жим лёжа, приседания, становая тяга) автоматически
            // рассчитываем 1ПМ по всем 7 формулам и фиксируем среднее значение в Зале славы
            if (OneRepMaxCalculator.IsBigThree(exercise.Name))
            {
                var avg1Rm = OneRepMaxCalculator.CalculateBigThreeAverage1Rm(weight, reps);
                if (avg1Rm > 0)
                {
                    var currentBest1Rm = conn.ExecuteScalar<double?>(
                        "SELECT MAX(Weight) FROM PersonalRecord WHERE ExerciseId = ? AND Type = ?",
                        we.ExerciseId,
                        (int)RecordType.OneRepMax);

                    if (currentBest1Rm == null || avg1Rm > currentBest1Rm.Value)
                    {
                        var pr1Rm = new PersonalRecord
                        {
                            ExerciseId = we.ExerciseId,
                            Type = RecordType.OneRepMax,
                            Weight = avg1Rm,
                            Reps = reps,
                            AchievedAt = now,
                            SetEntryId = setEntryId
                        };
                        conn.Insert(pr1Rm);
                        newPrs.Add(new PersonalRecordItem
                        {
                            Id = pr1Rm.Id,
                            ExerciseId = pr1Rm.ExerciseId,
                            ExerciseName = exercise.Name,
                            Type = pr1Rm.Type,
                            Weight = pr1Rm.Weight,
                            Reps = pr1Rm.Reps,
                            AchievedAt = pr1Rm.AchievedAt,
                            SetEntryId = pr1Rm.SetEntryId
                        });
                    }
                }
            }

            if (newPrs.Count > 0)
            {
                GoalSyncHelper.SyncAfterRecordMutation(conn, [we.ExerciseId]);
            }

            return newPrs;
        });
    }

    private static PersonalRecordItem Map(PersonalRecordRow r) => new()
    {
        Id = r.Id,
        ExerciseId = r.ExerciseId,
        ExerciseName = r.ExerciseName,
        Type = (RecordType)r.Type,
        Weight = r.Weight,
        Reps = r.Reps,
        AchievedAt = DateTimeNormalization.NormalizeStorageToUtc(r.AchievedAt),
        SetEntryId = r.SetEntryId
    };

    private sealed class PersonalRecordRow
    {
        public int Id { get; set; }
        public int ExerciseId { get; set; }
        public string ExerciseName { get; set; } = string.Empty;
        public int Type { get; set; }
        public double Weight { get; set; }
        public int Reps { get; set; }
        public DateTime AchievedAt { get; set; }
        public int? SetEntryId { get; set; }
    }
}
