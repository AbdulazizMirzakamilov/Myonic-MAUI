using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Time;
using SQLite;

namespace Myonic.Data.Repositories;

public sealed class GoalRepository : IGoalRepository
{
    private readonly MyonicDatabase _database;

    public GoalRepository(MyonicDatabase database) => _database = database;

    public Task<int> AddAsync(Goal goal)
    {
        goal.CreatedAt = DateTime.UtcNow;
        goal.AchievedAt = DateTimeNormalization.NormalizeInputToUtc(goal.AchievedAt);
        goal.TargetDate = DateTimeNormalization.NormalizeCalendarDate(goal.TargetDate);

        if (goal.CurrentValue == 0)
        {
            goal.CurrentValue = goal.StartValue;
        }

        return _database.WriteAsync(conn =>
        {
            conn.Insert(goal);
            var changed = GoalSyncHelper.ApplyBatchedSync(conn, [goal]);
            if (changed.Count > 0)
            {
                conn.Update(goal);
            }
            return goal.Id;
        });
    }

    public Task UpdateAsync(Goal goal)
    {
        goal.CreatedAt = goal.CreatedAt == default
            ? DateTime.UtcNow
            : DateTimeNormalization.NormalizeInputToUtc(goal.CreatedAt);
        goal.AchievedAt = DateTimeNormalization.NormalizeInputToUtc(goal.AchievedAt);
        goal.TargetDate = DateTimeNormalization.NormalizeCalendarDate(goal.TargetDate);

        return _database.WriteAsync(conn => conn.Update(goal));
    }

    public Task DeleteAsync(int id)
    {
        return _database.WriteAsync(conn => conn.Delete<Goal>(id));
    }

    public async Task<Goal?> GetByIdAsync(int id)
    {
        return await _database.ReadAsync(async db =>
        {
            var found = await db.FindAsync<Goal?>(id);
            return found == null ? null : NormalizeLoaded(found);
        });
    }

    public async Task<IReadOnlyList<Goal>> GetActiveGoalsAsync()
    {
        return await GetGoalsWithLazySyncAsync(activeOnly: true);
    }

    public async Task<IReadOnlyList<Goal>> GetAllGoalsAsync()
    {
        return await GetGoalsWithLazySyncAsync(activeOnly: false);
    }

    private async Task<IReadOnlyList<Goal>> GetGoalsWithLazySyncAsync(bool activeOnly)
    {
        // 1. Читаем цели и вычисляем актуальный прогресс батчем без захвата _writeLock и без транзакции записи
        var (goals, needsPersist) = await _database.ReadTransactionAsync(db =>
        {
            var list = activeOnly
                ? db.Table<Goal>()
                    .Where(g => g.Status == GoalStatus.Active)
                    .OrderByDescending(g => g.CreatedAt)
                    .ToList()
                : db.Table<Goal>()
                    .OrderBy(g => g.Status)
                    .ThenByDescending(g => g.CreatedAt)
                    .ToList();

            var active = activeOnly ? list : list.Where(g => g.Status == GoalStatus.Active).ToList();
            var changed = active.Count > 0 ? GoalSyncHelper.ApplyBatchedSync(db, active) : [];

            foreach (var g in list)
            {
                NormalizeLoaded(g);
            }

            return (list, changed.Count > 0);
        });

        // 2. Сохраняем в БД только если значения действительно изменились (устраняем скрытую запись на каждом чтении)
        if (needsPersist)
        {
            await SyncCurrentValuesAsync();
            return await _database.ReadAsync<IReadOnlyList<Goal>>(async db =>
            {
                var refreshed = activeOnly
                    ? await db.Table<Goal>()
                        .Where(g => g.Status == GoalStatus.Active)
                        .OrderByDescending(g => g.CreatedAt)
                        .ToListAsync()
                    : await db.Table<Goal>()
                        .OrderBy(g => g.Status)
                        .ThenByDescending(g => g.CreatedAt)
                        .ToListAsync();

                foreach (var g in refreshed)
                {
                    NormalizeLoaded(g);
                }

                return refreshed;
            });
        }

        return goals;
    }

    public Task SyncCurrentValuesAsync()
    {
        return _database.WriteAsync(conn =>
        {
            var activeGoals = conn.Table<Goal>()
                .Where(g => g.Status == GoalStatus.Active)
                .ToList();

            if (activeGoals.Count == 0)
            {
                return;
            }

            var changed = GoalSyncHelper.ApplyBatchedSync(conn, activeGoals);
            foreach (var goal in changed)
            {
                conn.Update(goal);
            }
        });
    }

    private static Goal NormalizeLoaded(Goal goal)
    {
        goal.CreatedAt = DateTimeNormalization.NormalizeStorageToUtc(goal.CreatedAt);
        goal.AchievedAt = DateTimeNormalization.NormalizeStorageToUtc(goal.AchievedAt);
        goal.TargetDate = DateTimeNormalization.NormalizeCalendarDate(goal.TargetDate);
        return goal;
    }
}
