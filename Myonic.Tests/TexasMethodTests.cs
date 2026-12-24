using Myonic.Core.Models;
using Myonic.Core.Programs;
using Myonic.Core.Validation;
using Myonic.Data;
using Myonic.Data.Repositories;
using Myonic.Data.Services;

namespace Myonic.Tests;

public class TexasMethodTests : IAsyncLifetime
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"myonic-texas-{Guid.NewGuid():N}.db3");

    private MyonicDatabase _db = null!;
    private TexasMethodProgramBuilder _builder = null!;
    private TrainingProgramRepository _programRepo = null!;
    private ProgramCycleRepository _cycleRepo = null!;
    private WorkoutSessionRepository _sessionRepo = null!;
    private DataBackupService _backupService = null!;

    public async Task InitializeAsync()
    {
        _db = new MyonicDatabase(_dbPath);
        _builder = new TexasMethodProgramBuilder(_db);
        _programRepo = new TrainingProgramRepository(_db);
        _cycleRepo = new ProgramCycleRepository(_db);
        _sessionRepo = new WorkoutSessionRepository(_db);
        _backupService = new DataBackupService(_db);
        await _db.GetConnectionAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        foreach (var path in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
        {
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { }
            }
        }
    }

    [Theory]
    [InlineData(100.0, 100.0)]
    [InlineData(101.25, 102.5)] // MidpointRounding.AwayFromZero
    [InlineData(101.2, 100.0)]
    [InlineData(98.75, 100.0)]
    public void RoundWeight_UsesAwayFromZeroWith2_5KgStep(double input, double expected)
    {
        Assert.Equal(expected, TexasMethodEngine.RoundWeight(input));
    }

    [Fact]
    public void GenerateCycle_Produces12WeeksWithExactProgressionMath()
    {
        var options = new TexasMethodOptions
        {
            Squat5Pm = 120,
            Bench5Pm = 90,
            Deadlift5Pm = 150
        };

        var weeks = TexasMethodEngine.GenerateCycle(options);

        Assert.Equal(12, weeks.Count);

        // Week 1: D3 = 5PM - 10
        var w1 = weeks[0];
        Assert.Equal(TexasCyclePhase.Adaptation, w1.Phase);
        Assert.Equal(110.0, w1.Day3.Exercises[0].WeightKg); // Squat D3
        Assert.Equal(80.0, w1.Day3.Exercises[1].WeightKg);  // Bench D3
        Assert.Equal(140.0, w1.Day3.Exercises[2].WeightKg); // Deadlift D3
        Assert.Equal(TexasMethodEngine.RoundWeight(110.0 * 0.90), w1.Day1.Exercises[0].WeightKg);
        Assert.Equal(TexasMethodEngine.RoundWeight(TexasMethodEngine.RoundWeight(110.0 * 0.90) * 0.80), w1.Day2.Exercises[0].WeightKg);

        // Week 5: D3 == baseline 5PM
        var w5 = weeks[4];
        Assert.Equal(TexasCyclePhase.Baseline5Pm, w5.Phase);
        Assert.Equal(120.0, w5.Day3.Exercises[0].WeightKg);
        Assert.Equal(90.0, w5.Day3.Exercises[1].WeightKg);
        Assert.Equal(150.0, w5.Day3.Exercises[2].WeightKg);

        // Week 12: D3 == baseline 5PM + 17.5 kg
        var w12 = weeks[11];
        Assert.Equal(TexasCyclePhase.PrBreakthrough, w12.Phase);
        Assert.Equal(137.5, w12.Day3.Exercises[0].WeightKg);
        Assert.Equal(107.5, w12.Day3.Exercises[1].WeightKg);
        Assert.Equal(167.5, w12.Day3.Exercises[2].WeightKg);
    }

    [Fact]
    public void GenerateCycle_WithPeakingBlock_Produces15WeeksAndUsesCustomSelectors()
    {
        var options = new TexasMethodOptions
        {
            Squat5Pm = 120,
            Bench5Pm = 100,
            Deadlift5Pm = 160,
            AuxPull = "Тяга трэп-грифа",
            AuxArms = "Бицепс + трицепс",
            AuxBack = "Подтягивания",
            AuxVertPress = "Жим штанги стоя",
            AuxCore = "Подъем ног в висе",
            IncludePeakingBlock = true
        };

        var weeks = TexasMethodEngine.GenerateCycle(options);

        Assert.Equal(15, weeks.Count);
        Assert.Equal("Тяга трэп-грифа", weeks[0].Day1.Exercises[2].Name);
        Assert.Equal("Бицепс + трицепс", weeks[0].Day1.Exercises[3].Name);
        Assert.Equal("Подъем ног в висе", weeks[0].Day1.Exercises[4].Name);
        Assert.Equal("Подтягивания", weeks[0].Day2.Exercises[2].Name);
        Assert.Equal("Жим штанги стоя", weeks[0].Day2.Exercises[3].Name);

        // Peaking Week 1: Peak5Pm = 5PM + 17.5; D3 = Peak5Pm + 2.5 = 5PM + 20
        var p1 = weeks[12];
        Assert.True(p1.IsPeakingWeek);
        Assert.Equal(TexasCyclePhase.Peaking1, p1.Phase);
        Assert.Equal(140.0, p1.Day3.Exercises[0].WeightKg);
        Assert.Equal(2, p1.Day3.Exercises[0].Sets);
        Assert.Equal(3, p1.Day3.Exercises[0].RepsMin);

        // Peaking Week 2: Aux pruned for CNS recovery
        var p2 = weeks[13];
        Assert.Equal(TexasCyclePhase.Peaking2, p2.Phase);
        Assert.Equal(3, p2.Day1.Exercises.Count);
        Assert.Equal(2, p2.Day2.Exercises.Count);
        Assert.Equal(3, p2.Day3.Exercises.Count);
        Assert.Equal(142.5, p2.Day3.Exercises[0].WeightKg);

        // Peaking Week 3: 1RM test day
        var p3 = weeks[14];
        Assert.Equal(TexasCyclePhase.Peaking3, p3.Phase);
        Assert.Equal(145.0, p3.Day1.Exercises[0].WeightKg);
        Assert.Equal(TexasMethodEngine.RoundWeight(145.0 * 0.80), p3.Day2.Exercises[0].WeightKg);
        Assert.Null(p3.Day3.Exercises[0].WeightKg);
    }

    [Fact]
    public void GenerateCycle_InvalidFivePm_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TexasMethodEngine.GenerateCycle(new TexasMethodOptions { Squat5Pm = 10 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TexasMethodEngine.GenerateCycle(new TexasMethodOptions { Bench5Pm = 600 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TexasMethodEngine.GenerateCycle(new TexasMethodOptions { Deadlift5Pm = double.NaN }));
    }

    [Fact]
    public void GenerateCycle_AllGeneratedExercisesPassProgramExerciseValidator()
    {
        var weeks = TexasMethodEngine.GenerateCycle(new TexasMethodOptions
        {
            Squat5Pm = 120,
            Bench5Pm = 90,
            Deadlift5Pm = 140,
            IncludePeakingBlock = true
        });

        foreach (var week in weeks)
        {
            foreach (var day in new[] { week.Day1, week.Day2, week.Day3 })
            {
                foreach (var ex in day.Exercises)
                {
                    var pe = new ProgramExercise
                    {
                        Sets = ex.Sets,
                        Reps = ex.RepsMin,
                        RepsMax = ex.RepsMax,
                        Weight = ex.WeightKg,
                        Rpe = ex.RpeMin,
                        RpeMax = ex.RpeMax,
                        RestSeconds = ex.RestSeconds,
                        Notes = ex.Notes
                    };
                    ProgramExerciseValidator.Validate(pe);
                }
            }
        }
    }

    [Fact]
    public async Task Builder_CreatesSingleCycleProgram_SwitchesWeeksInPlace_AndPreservesWorkoutIdsAndHistory()
    {
        var conn = await _db.GetConnectionAsync();
        var options = new TexasMethodOptions
        {
            Squat5Pm = 120,
            Bench5Pm = 90,
            Deadlift5Pm = 150,
            IncludePeakingBlock = true
        };

        // 1. Create single holistic cycle starting at Week 5
        var programId = await _builder.CreateOrUpdateCycleProgramAsync(options, startWeekIndex: 5);
        Assert.True(programId > 0);

        var overview = await _programRepo.GetProgramOverviewAsync(programId);
        Assert.NotNull(overview);
        Assert.Equal("Техасский метод", overview!.Name);
        Assert.Equal(3, overview.Workouts.Count);
        Assert.Equal(DayOfWeek.Monday, overview.Workouts[0].DefaultDayOfWeek);
        Assert.Equal(DayOfWeek.Wednesday, overview.Workouts[1].DefaultDayOfWeek);
        Assert.Equal(DayOfWeek.Friday, overview.Workouts[2].DefaultDayOfWeek);
        Assert.Equal(120.0, overview.Workouts[2].Exercises[0].Weight);
        Assert.Equal(90.0, overview.Workouts[2].Exercises[1].Weight);
        Assert.Equal(150.0, overview.Workouts[2].Exercises[2].Weight);

        var originalWorkoutIds = overview.Workouts.Select(w => w.Id).ToList();
        var countAfterFirst = await conn.Table<Exercise>().CountAsync();

        // 2. Start & finish Day 3 session to simulate completed history
        var sessionId = await _sessionRepo.StartSessionFromProgramWorkoutAsync(originalWorkoutIds[2]);
        await _sessionRepo.FinishSessionAsync(sessionId);

        // Prompt should offer advancing to Week 6
        var prompt = await _cycleRepo.GetCyclePromptAfterSessionAsync(sessionId);
        Assert.NotNull(prompt);
        Assert.Equal(programId, prompt!.ProgramId);
        Assert.Equal(5, prompt.CurrentWeekIndex);
        Assert.Equal(6, prompt.NextWeekIndex);
        Assert.Equal(15, prompt.TotalWeeks);
        Assert.Equal("Неделя 6", prompt.NextWeekLabel);

        // 3. Advance cycle to Week 6 IN PLACE
        var week6 = await _builder.SetCycleWeekAsync(programId, weekIndex: 6);
        Assert.Equal(6, week6.Index);

        var updatedOverview = await _programRepo.GetProgramOverviewAsync(programId);
        Assert.NotNull(updatedOverview);
        Assert.Equal(originalWorkoutIds, updatedOverview!.Workouts.Select(w => w.Id).ToList());
        Assert.Equal(122.5, updatedOverview.Workouts[2].Exercises[0].Weight);
        Assert.Equal(92.5, updatedOverview.Workouts[2].Exercises[1].Weight);
        Assert.Equal(152.5, updatedOverview.Workouts[2].Exercises[2].Weight);

        // Completed session snapshot must remain unchanged (Week 5 weights)
        var historyDetail = await _sessionRepo.GetSessionDetailAsync(sessionId);
        Assert.NotNull(historyDetail);
        Assert.Equal(120.0, historyDetail!.Exercises[0].PlannedWeight);

        // No duplicate programs or duplicate exercises created
        Assert.Equal(1, await _programRepo.GetCountAsync());
        Assert.Equal(countAfterFirst, await conn.Table<Exercise>().CountAsync());

        // 4. Updating options via existingProgramId keeps the same program and updates cycle
        var updatedOptions = options with { Squat5Pm = 130, IncludePeakingBlock = false };
        var updatedId = await _builder.CreateOrUpdateCycleProgramAsync(updatedOptions, startWeekIndex: 1, existingProgramId: programId);
        Assert.Equal(programId, updatedId);
        var cycle = await _cycleRepo.GetByProgramIdAsync(programId);
        Assert.NotNull(cycle);
        Assert.Equal(1, cycle!.CurrentWeekIndex);
        Assert.Equal(12, cycle.TotalWeeks);

        // 5. JSON backup preserves ProgramCycle state
        var exportPath = Path.Combine(Path.GetTempPath(), $"myonic-cycle-{Guid.NewGuid():N}.json");
        try
        {
            await _backupService.ExportToJsonAsync(exportPath);
            var json = await File.ReadAllTextAsync(exportPath);
            await _backupService.ClearAllUserDataAsync(keepDefaultExercises: true);
            Assert.Null(await _cycleRepo.GetByProgramIdAsync(programId));

            var summary = await _backupService.ImportFromJsonAsync(json);
            Assert.True(summary.Success, summary.ErrorMessage);

            var restoredCycle = await _cycleRepo.GetByProgramIdAsync(programId);
            Assert.NotNull(restoredCycle);
            Assert.Equal(1, restoredCycle!.CurrentWeekIndex);
            Assert.Equal(12, restoredCycle.TotalWeeks);
        }
        finally
        {
            if (File.Exists(exportPath)) File.Delete(exportPath);
        }
    }

    [Fact]
    public async Task ActiveProgram_FiltersScheduleToOnlySelectedPrimaryProgram()
    {
        var scheduleRepo = new WorkoutScheduleRepository(_db);

        // Create two programs that both have Monday workouts
        var prog1Id = await _programRepo.AddProgramAsync(new TrainingProgram { Name = "Программа А" });
        await _programRepo.AddWorkoutAsync(new ProgramWorkout
        {
            ProgramId = prog1Id,
            Name = "Пн — Программа А",
            Order = 1,
            DefaultDayOfWeek = DayOfWeek.Monday
        });

        var prog2Id = await _programRepo.AddProgramAsync(new TrainingProgram { Name = "Программа Б" });
        await _programRepo.AddWorkoutAsync(new ProgramWorkout
        {
            ProgramId = prog2Id,
            Name = "Пн — Программа Б",
            Order = 1,
            DefaultDayOfWeek = DayOfWeek.Monday
        });

        var monday = new DateTime(2026, 12, 28); // Monday

        // When neither program is explicitly active, both appear (backward compatible)
        var both = await scheduleRepo.GetPlannedWorkoutsForDateAsync(monday);
        Assert.Equal(2, both.Count);

        // Mark Program A as active -> only Program A shows up on Monday
        await _programRepo.SetActiveProgramAsync(prog1Id);
        var onlyA = await scheduleRepo.GetPlannedWorkoutsForDateAsync(monday);
        Assert.Single(onlyA);
        Assert.Equal("Пн — Программа А", onlyA[0].WorkoutName);

        // Switch active to Program B -> only Program B shows up on Monday
        await _programRepo.SetActiveProgramAsync(prog2Id);
        var onlyB = await scheduleRepo.GetPlannedWorkoutsForDateAsync(monday);
        Assert.Single(onlyB);
        Assert.Equal("Пн — Программа Б", onlyB[0].WorkoutName);

        var overviewA = await _programRepo.GetProgramOverviewAsync(prog1Id);
        var overviewB = await _programRepo.GetProgramOverviewAsync(prog2Id);
        Assert.False(overviewA!.IsActive);
        Assert.True(overviewB!.IsActive);
    }
}
