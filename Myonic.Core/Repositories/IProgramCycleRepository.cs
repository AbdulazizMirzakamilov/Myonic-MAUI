using Myonic.Core.Models;

namespace Myonic.Core.Repositories;

public sealed record CycleAdvancePromptInfo(
    int ProgramId,
    string ProgramName,
    int CurrentWeekIndex,
    int NextWeekIndex,
    int TotalWeeks,
    string NextWeekLabel);

public interface IProgramCycleRepository
{
    Task<ProgramCycle?> GetByProgramIdAsync(int programId);
    Task<IReadOnlyDictionary<int, ProgramCycle>> GetAllByProgramIdAsync();
    Task<CycleAdvancePromptInfo?> GetCyclePromptAfterSessionAsync(int sessionId);
}
