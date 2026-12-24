using System.Text.Json;
using Myonic.Core.Models;
using Myonic.Core.Programs;
using Myonic.Core.Repositories;
using Myonic.Core.Time;

namespace Myonic.Data.Repositories;

public sealed class ProgramCycleRepository : IProgramCycleRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly MyonicDatabase _database;

    public ProgramCycleRepository(MyonicDatabase database) => _database = database;

    public Task<ProgramCycle?> GetByProgramIdAsync(int programId)
    {
        return _database.ReadAsync<ProgramCycle?>(async db =>
        {
            var cycle = await db.Table<ProgramCycle>()
                .FirstOrDefaultAsync(c => c.ProgramId == programId);
            return cycle == null ? null : Normalize(cycle);
        });
    }

    public Task<IReadOnlyDictionary<int, ProgramCycle>> GetAllByProgramIdAsync()
    {
        return _database.ReadAsync<IReadOnlyDictionary<int, ProgramCycle>>(async db =>
        {
            var list = await db.Table<ProgramCycle>().ToListAsync();
            var dict = new Dictionary<int, ProgramCycle>(list.Count);
            foreach (var cycle in list)
            {
                dict[cycle.ProgramId] = Normalize(cycle);
            }
            return dict;
        });
    }

    public Task<CycleAdvancePromptInfo?> GetCyclePromptAfterSessionAsync(int sessionId)
    {
        return _database.ReadTransactionAsync<CycleAdvancePromptInfo?>(conn =>
        {
            var session = conn.Find<WorkoutSession>(sessionId);
            if (session == null) return null;

            ProgramCycle? matchedCycle = null;

            // 1. Точное совпадение через ScheduledWorkout -> ProgramWorkout -> ProgramId
            if (session.ScheduledWorkoutId.HasValue)
            {
                var sw = conn.Find<ScheduledWorkout>(session.ScheduledWorkoutId.Value);
                if (sw != null)
                {
                    var pw = conn.Find<ProgramWorkout>(sw.ProgramWorkoutId);
                    if (pw != null && pw.Order == 3)
                    {
                        matchedCycle = conn.Table<ProgramCycle>()
                            .FirstOrDefault(c => c.ProgramId == pw.ProgramId);
                    }
                }
            }

            // 2. Fallback для тренировок, запущенных прямо со страницы «Программы» (без ScheduledWorkoutId)
            if (matchedCycle == null && !string.IsNullOrWhiteSpace(session.Title))
            {
                var title = session.Title.Trim();
                var cycles = conn.Table<ProgramCycle>()
                    .Where(c => c.CycleType == ProgramCycle.TexasMethodType)
                    .ToList();

                foreach (var cycle in cycles)
                {
                    var day3 = conn.Table<ProgramWorkout>()
                        .FirstOrDefault(w => w.ProgramId == cycle.ProgramId && w.Order == 3);
                    if (day3 != null && string.Equals(day3.Name?.Trim(), title, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedCycle = cycle;
                        break;
                    }
                }
            }

            if (matchedCycle == null ||
                matchedCycle.CycleType != ProgramCycle.TexasMethodType ||
                matchedCycle.CurrentWeekIndex >= matchedCycle.TotalWeeks)
            {
                return null;
            }

            var program = conn.Find<TrainingProgram>(matchedCycle.ProgramId);
            if (program == null || program.IsArchived) return null;

            var nextLabel = $"Неделя {matchedCycle.CurrentWeekIndex + 1}";
            try
            {
                var options = JsonSerializer.Deserialize<TexasMethodOptions>(matchedCycle.ConfigJson, JsonOptions);
                if (options != null)
                {
                    var weeks = TexasMethodEngine.GenerateCycle(options);
                    var nextWeek = weeks.FirstOrDefault(w => w.Index == matchedCycle.CurrentWeekIndex + 1);
                    if (nextWeek != null)
                    {
                        nextLabel = nextWeek.DisplayLabel;
                    }
                }
            }
            catch
            {
                // Ignore deserialization errors and use fallback label
            }

            return new CycleAdvancePromptInfo(
                ProgramId: matchedCycle.ProgramId,
                ProgramName: program.Name,
                CurrentWeekIndex: matchedCycle.CurrentWeekIndex,
                NextWeekIndex: matchedCycle.CurrentWeekIndex + 1,
                TotalWeeks: matchedCycle.TotalWeeks,
                NextWeekLabel: nextLabel);
        });
    }

    private static ProgramCycle Normalize(ProgramCycle cycle)
    {
        cycle.UpdatedAt = DateTimeNormalization.NormalizeStorageToUtc(cycle.UpdatedAt);
        return cycle;
    }
}
