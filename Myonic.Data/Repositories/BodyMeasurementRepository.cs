using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Time;

namespace Myonic.Data.Repositories;

public sealed class BodyMeasurementRepository : IBodyMeasurementRepository
{
    private readonly MyonicDatabase _database;

    public BodyMeasurementRepository(MyonicDatabase database) => _database = database;

    public Task<int> AddAsync(BodyMeasurement measurement)
    {
        measurement.Date = DateTimeNormalization.NormalizeCalendarDate(measurement.Date);
        measurement.CreatedAt = DateTime.UtcNow;

        return _database.WriteAsync(conn =>
        {
            conn.Insert(measurement);
            GoalSyncHelper.SyncAfterMeasurementMutation(conn);
            return measurement.Id;
        });
    }

    public Task UpdateAsync(BodyMeasurement measurement)
    {
        measurement.Date = DateTimeNormalization.NormalizeCalendarDate(measurement.Date);
        measurement.CreatedAt = measurement.CreatedAt == default
            ? DateTime.UtcNow
            : DateTimeNormalization.NormalizeInputToUtc(measurement.CreatedAt);

        return _database.WriteAsync(conn =>
        {
            conn.Update(measurement);
            GoalSyncHelper.SyncAfterMeasurementMutation(conn);
        });
    }

    public Task DeleteAsync(int id)
    {
        return _database.WriteAsync(conn =>
        {
            conn.Delete<BodyMeasurement>(id);
            GoalSyncHelper.SyncAfterMeasurementMutation(conn);
        });
    }

    public async Task<BodyMeasurement?> GetByIdAsync(int id)
    {
        return await _database.ReadAsync(async db =>
        {
            var found = await db.FindAsync<BodyMeasurement?>(id);
            return found == null ? null : NormalizeLoaded(found);
        });
    }

    public async Task<BodyMeasurement?> GetLatestAsync()
    {
        return await _database.ReadAsync(async db =>
        {
            var found = await db.Table<BodyMeasurement>()
                .OrderByDescending(m => m.Date)
                .FirstOrDefaultAsync();
            return found == null ? null : NormalizeLoaded(found);
        });
    }

    public async Task<BodyMeasurement?> GetByDateAsync(DateTime date)
    {
        var dateStr = DateTimeNormalization.NormalizeCalendarDate(date).ToString("yyyy-MM-dd");
        return await _database.ReadAsync(async db =>
        {
            var results = await db.QueryAsync<BodyMeasurement>(
                "SELECT * FROM BodyMeasurement WHERE date(Date) = ? ORDER BY Date DESC LIMIT 1",
                dateStr);
            var first = results.FirstOrDefault();
            return first == null ? null : NormalizeLoaded(first);
        });
    }

    public async Task<List<BodyMeasurement>> GetAllAsync(int limit = 50)
    {
        return await _database.ReadAsync(async db =>
        {
            var items = await db.Table<BodyMeasurement>()
                .OrderByDescending(m => m.Date)
                .Take(limit)
                .ToListAsync();
            foreach (var item in items) NormalizeLoaded(item);
            return items;
        });
    }

    public async Task<List<BodyMeasurement>> GetWeightHistoryAsync(DateTime? fromDate = null, int limit = 60)
    {
        DateTime? normalizedFrom = fromDate.HasValue
            ? DateTimeNormalization.NormalizeCalendarDate(
                fromDate.Value.Kind == DateTimeKind.Utc && fromDate.Value.TimeOfDay != TimeSpan.Zero
                    ? fromDate.Value.ToLocalTime()
                    : fromDate.Value)
            : null;

        return await _database.ReadAsync(async db =>
        {
            if (normalizedFrom.HasValue)
            {
                var from = normalizedFrom.Value;
                var recentItems = await db.Table<BodyMeasurement>()
                    .Where(m => m.Date >= from)
                    .OrderByDescending(m => m.Date)
                    .Take(limit)
                    .ToListAsync();
                foreach (var item in recentItems) NormalizeLoaded(item);
                return recentItems.OrderBy(m => m.Date).ToList();
            }

            var items = await db.Table<BodyMeasurement>()
                .OrderByDescending(m => m.Date)
                .Take(limit)
                .ToListAsync();
            foreach (var item in items) NormalizeLoaded(item);
            return items.OrderBy(m => m.Date).ToList();
        });
    }

    public async Task<WeightTrendStats> GetWeightTrendStatsAsync(int days = 30)
    {
        var fromDate = DateTimeNormalization.NormalizeCalendarDate(DateTime.Today.AddDays(-days));

        return await _database.ReadAsync(async db =>
        {
            var measurements = await db.Table<BodyMeasurement>()
                .Where(m => m.Date >= fromDate && m.WeightKg > 0)
                .OrderBy(m => m.Date)
                .ToListAsync();

            if (measurements.Count == 0)
            {
                return new WeightTrendStats(0, 0, 0, 0, 0, 0);
            }

            var current = measurements[^1].WeightKg;
            var start = measurements[0].WeightKg;
            var delta = Math.Round(current - start, 1);
            var min = measurements.Min(m => m.WeightKg);
            var max = measurements.Max(m => m.WeightKg);

            return new WeightTrendStats(current, start, delta, min, max, measurements.Count);
        });
    }

    private static BodyMeasurement NormalizeLoaded(BodyMeasurement m)
    {
        m.Date = DateTimeNormalization.NormalizeCalendarDate(m.Date);
        m.CreatedAt = DateTimeNormalization.NormalizeStorageToUtc(m.CreatedAt);
        return m;
    }
}
