using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Data;
using Myonic.Data.Repositories;

namespace Myonic.Tests;

public class ArchitectureAndBusinessLogicTests : IAsyncLifetime
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"myonic-stage6-{Guid.NewGuid():N}.db3");

    private MyonicDatabase _db = null!;
    private WorkoutSessionRepository _sessionRepo = null!;
    private PersonalRecordRepository _prRepo = null!;
    private GoalRepository _goalRepo = null!;
    private BodyMeasurementRepository _measurementRepo = null!;

    public async Task InitializeAsync()
    {
        _db = new MyonicDatabase(_dbPath);
        _sessionRepo = new WorkoutSessionRepository(_db);
        _prRepo = new PersonalRecordRepository(_db);
        _goalRepo = new GoalRepository(_db);
        _measurementRepo = new BodyMeasurementRepository(_db);
        await _db.GetConnectionAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    // ==================== E2: Canonical BodyPartCatalog ====================

    [Fact]
    public void BodyPartCatalog_ParsesCanonicalKeysAndLegacyRussianNamesWithoutCollision()
    {
        Assert.True(BodyPartCatalog.TryParse("Biceps", out var biceps));
        Assert.Equal(BodyPartMetric.Biceps, biceps);

        Assert.True(BodyPartCatalog.TryParse("Бёдра", out var hipsFromYo));
        Assert.True(BodyPartCatalog.TryParse("Бедра", out var hipsFromYe));
        Assert.True(BodyPartCatalog.TryParse("Hips", out var hipsCanonical));
        Assert.Equal(BodyPartMetric.Hips, hipsFromYo);
        Assert.Equal(BodyPartMetric.Hips, hipsFromYe);
        Assert.Equal(BodyPartMetric.Hips, hipsCanonical);

        Assert.True(BodyPartCatalog.TryParse("Бедро", out var thigh));
        Assert.True(BodyPartCatalog.TryParse("Thigh", out var thighCanonical));
        Assert.Equal(BodyPartMetric.Thigh, thigh);
        Assert.Equal(BodyPartMetric.Thigh, thighCanonical);

        Assert.True(BodyPartCatalog.TryParse("Голень", out var calfLegacy));
        Assert.True(BodyPartCatalog.TryParse("Икры", out var calfNew));
        Assert.True(BodyPartCatalog.TryParse("Calf", out var calfCanonical));
        Assert.Equal(BodyPartMetric.Calf, calfLegacy);
        Assert.Equal(BodyPartMetric.Calf, calfNew);
        Assert.Equal(BodyPartMetric.Calf, calfCanonical);

        Assert.Equal("Бицепс", BodyPartCatalog.GetDisplayName("Biceps"));
        Assert.Equal("Икры", BodyPartCatalog.GetDisplayName("Голень"));
    }

    [Fact]
    public async Task GoalRepository_SyncsCanonicalAndLegacyBodyPartGoalsAccurately()
    {
        await _measurementRepo.AddAsync(new BodyMeasurement
        {
            Date = DateTime.Today,
            WeightKg = 80,
            HipsCm = 102.5,
            ThighCm = 61.0,
            NeckCm = 40.5,
            CalfCm = 41.0,
            BodyFatPercentage = 15.0
        });

        await _goalRepo.AddAsync(new Goal { Title = "Таз_ключ", Type = GoalType.BodyMeasurement, BodyPart = "Hips", StartValue = 98, TargetValue = 105 });
        await _goalRepo.AddAsync(new Goal { Title = "Бедро_ключ", Type = GoalType.BodyMeasurement, BodyPart = "Thigh", StartValue = 58, TargetValue = 65 });
        await _goalRepo.AddAsync(new Goal { Title = "Икры_устар", Type = GoalType.BodyMeasurement, BodyPart = "Голень", StartValue = 38, TargetValue = 43 });
        await _goalRepo.AddAsync(new Goal { Title = "Жир_ключ", Type = GoalType.BodyMeasurement, BodyPart = "BodyFatPercentage", StartValue = 18, TargetValue = 12 });

        var goals = await _goalRepo.GetAllGoalsAsync();
        Assert.Equal(102.5, goals.First(g => g.Title == "Таз_ключ").CurrentValue);
        Assert.Equal(61.0, goals.First(g => g.Title == "Бедро_ключ").CurrentValue);
        Assert.Equal(41.0, goals.First(g => g.Title == "Икры_устар").CurrentValue);
        Assert.Equal(15.0, goals.First(g => g.Title == "Жир_ключ").CurrentValue);
    }

    // ==================== E3: PR & Goal Recalculation on Delete ====================

    [Fact]
    public async Task DeleteSet_RecalculatesPersonalRecordFromRemainingSets_AndRevertsAchievedGoal()
    {
        var conn = await _db.GetConnectionAsync();
        var bench = await conn.Table<Exercise>().FirstAsync(e => e.Name == "Жим лёжа");

        var goalId = await _goalRepo.AddAsync(new Goal
        {
            Title = "Жим 120",
            Type = GoalType.ExerciseWeight,
            ExerciseId = bench.Id,
            ExerciseName = bench.Name,
            StartValue = 80,
            TargetValue = 120,
            CurrentValue = 80
        });

        // Session 1: 100 kg x 5 (sets PR to 100), then Session 2: 125 kg x 1 (reaches 120 target),
        // plus an earlier 110 kg x 5 set added after manual/higher record was suppressed
        var s1 = await _sessionRepo.StartEmptySessionAsync("S1");
        var we1 = await _sessionRepo.AddExerciseToSessionAsync(s1, bench.Id);
        var set100 = await _sessionRepo.AddSetAsync(we1.WorkoutExerciseId, 100, 5, 8.0);
        await _prRepo.CheckAndRecordNewPrsAsync(we1.WorkoutExerciseId, set100.Id, 100, 5);
        await _sessionRepo.FinishSessionAsync(s1);

        // Session 2: typo 125 kg x 1 -> meets goal (120 kg) -> Goal becomes Achieved!
        var s2 = await _sessionRepo.StartEmptySessionAsync("S2");
        var we2 = await _sessionRepo.AddExerciseToSessionAsync(s2, bench.Id);
        var set125 = await _sessionRepo.AddSetAsync(we2.WorkoutExerciseId, 125, 1, 9.5);
        await _prRepo.CheckAndRecordNewPrsAsync(we2.WorkoutExerciseId, set125.Id, 125, 1);

        // Also add another set of 115 kg x 3 while 125 PR exists (115 < 125 so no PR row created yet)
        await _sessionRepo.AddSetAsync(we2.WorkoutExerciseId, 115, 3, 8.5);

        var achievedGoal = await _goalRepo.GetByIdAsync(goalId);
        Assert.NotNull(achievedGoal);
        Assert.Equal(GoalStatus.Achieved, achievedGoal.Status);
        Assert.Equal(125, achievedGoal.CurrentValue);

        // Now delete the 125 kg typo set -> PR must fall back to remaining best set (115 kg),
        // and Goal must revert from Achieved back to Active with CurrentValue = 115!
        await _sessionRepo.DeleteSetAsync(set125.Id);

        var bestMaxPr = await _prRepo.GetBestRecordAsync(bench.Id, RecordType.MaxWeight);
        Assert.NotNull(bestMaxPr);
        Assert.Equal(115, bestMaxPr.Weight);

        var revertedGoal = await _goalRepo.GetByIdAsync(goalId);
        Assert.NotNull(revertedGoal);
        Assert.Equal(GoalStatus.Active, revertedGoal.Status);
        Assert.Null(revertedGoal.AchievedAt);
        Assert.Equal(115, revertedGoal.CurrentValue);
    }

    [Fact]
    public async Task DiscardSession_RevertsWorkoutsFrequencyAndExerciseWeightGoalsAndRecalculatesPrs()
    {
        var conn = await _db.GetConnectionAsync();
        var ex = await conn.Table<Exercise>().FirstAsync(e => e.Name == "Жим лёжа");

        var freqGoalId = await _goalRepo.AddAsync(new Goal
        {
            Title = "2 тренировки в месяц",
            Type = GoalType.WorkoutsFrequency,
            StartValue = 0,
            TargetValue = 2,
            CurrentValue = 0
        });

        var strengthGoalId = await _goalRepo.AddAsync(new Goal
        {
            Title = "Жим 110",
            Type = GoalType.ExerciseWeight,
            ExerciseId = ex.Id,
            ExerciseName = ex.Name,
            StartValue = 80,
            TargetValue = 110,
            CurrentValue = 80
        });

        // Workout 1 (completed)
        var s1 = await _sessionRepo.StartEmptySessionAsync("W1");
        var we1 = await _sessionRepo.AddExerciseToSessionAsync(s1, ex.Id);
        var set95 = await _sessionRepo.AddSetAsync(we1.WorkoutExerciseId, 95, 5, 8.0);
        await _prRepo.CheckAndRecordNewPrsAsync(we1.WorkoutExerciseId, set95.Id, 95, 5);
        await _sessionRepo.FinishSessionAsync(s1);

        // Workout 2 (completed, reaches 2 workouts and 115 kg)
        var s2 = await _sessionRepo.StartEmptySessionAsync("W2");
        var we2 = await _sessionRepo.AddExerciseToSessionAsync(s2, ex.Id);
        var set115 = await _sessionRepo.AddSetAsync(we2.WorkoutExerciseId, 115, 3, 9.0);
        await _prRepo.CheckAndRecordNewPrsAsync(we2.WorkoutExerciseId, set115.Id, 115, 3);
        await _sessionRepo.FinishSessionAsync(s2);

        var freqAchieved = await _goalRepo.GetByIdAsync(freqGoalId);
        var strAchieved = await _goalRepo.GetByIdAsync(strengthGoalId);
        Assert.Equal(GoalStatus.Achieved, freqAchieved!.Status);
        Assert.Equal(GoalStatus.Achieved, strAchieved!.Status);

        // Discard W2 -> both goals must revert to Active with accurate recalculated values!
        await _sessionRepo.DiscardSessionAsync(s2);

        var freqReverted = await _goalRepo.GetByIdAsync(freqGoalId);
        var strReverted = await _goalRepo.GetByIdAsync(strengthGoalId);

        Assert.Equal(GoalStatus.Active, freqReverted!.Status);
        Assert.Null(freqReverted.AchievedAt);
        Assert.Equal(1, freqReverted.CurrentValue);

        Assert.Equal(GoalStatus.Active, strReverted!.Status);
        Assert.Null(strReverted.AchievedAt);
        Assert.Equal(95, strReverted.CurrentValue);
    }

    [Fact]
    public async Task DeleteBodyMeasurement_AndDeleteManualRecord_RevertAchievedGoals()
    {
        var conn = await _db.GetConnectionAsync();
        var ex = await conn.Table<Exercise>().FirstAsync(e => e.Name == "Подъём штанги на бицепс");

        var weightGoalId = await _goalRepo.AddAsync(new Goal
        {
            Title = "Похудеть до 75",
            Type = GoalType.BodyWeight,
            StartValue = 82,
            TargetValue = 75,
            CurrentValue = 82
        });

        await _measurementRepo.AddAsync(new BodyMeasurement { Date = DateTime.Today.AddDays(-2), WeightKg = 80 });
        var typoMeasurementId = await _measurementRepo.AddAsync(new BodyMeasurement { Date = DateTime.Today, WeightKg = 74 });

        var achievedWeightGoal = await _goalRepo.GetByIdAsync(weightGoalId);
        Assert.Equal(GoalStatus.Achieved, achievedWeightGoal!.Status);

        await _measurementRepo.DeleteAsync(typoMeasurementId);

        var revertedWeightGoal = await _goalRepo.GetByIdAsync(weightGoalId);
        Assert.Equal(GoalStatus.Active, revertedWeightGoal!.Status);
        Assert.Null(revertedWeightGoal.AchievedAt);
        Assert.Equal(80, revertedWeightGoal.CurrentValue);

        // Manual PR created -> Goal Achieved -> PR deleted -> Goal reverts to StartValue & Active
        var strengthGoalId = await _goalRepo.AddAsync(new Goal
        {
            Title = "Бицепс 50 кг",
            Type = GoalType.ExerciseWeight,
            ExerciseId = ex.Id,
            ExerciseName = ex.Name,
            StartValue = 35,
            TargetValue = 50,
            CurrentValue = 35
        });

        var prId = await _prRepo.AddManualRecordAsync(ex.Id, RecordType.MaxWeight, 52, 5, DateTime.UtcNow);
        var achievedStrengthGoal = await _goalRepo.GetByIdAsync(strengthGoalId);
        Assert.Equal(GoalStatus.Achieved, achievedStrengthGoal!.Status);

        await _prRepo.DeleteRecordAsync(prId);
        var revertedStrengthGoal = await _goalRepo.GetByIdAsync(strengthGoalId);
        Assert.Equal(GoalStatus.Active, revertedStrengthGoal!.Status);
        Assert.Equal(35, revertedStrengthGoal.CurrentValue);
    }

    // ==================== E4: AI Models, Parsing & Formatting ====================

    [Fact]
    public void AiProviderDefaults_UseUpToDateModelsAndMigrateLegacyIds()
    {
        var geminiModels = AiProviderDefaults.GetDefaultModels(AiProviderType.Gemini);

        Assert.Contains("gemini-4-hydrogen", geminiModels);
        Assert.Contains("gemini-4-argon", geminiModels);
        Assert.DoesNotContain("gemini-1.5-flash", geminiModels);
        Assert.DoesNotContain("gemini-1.5-pro", geminiModels);
        Assert.DoesNotContain("gemini-2.0-flash", geminiModels);
        Assert.Contains("gemini-3.8-flash", geminiModels);

        Assert.Equal("gemini-4-hydrogen", AiProviderDefaults.GetDefaultModel(AiProviderType.Gemini));
        Assert.Equal("gemini-4-argon", AiProviderDefaults.NormalizeModel(AiProviderType.Gemini, "gemini-4-argon"));
        Assert.Equal("gemini-3.8-flash", AiProviderDefaults.NormalizeModel(AiProviderType.Gemini, "gemini-1.5-flash"));
        Assert.Equal("gemini-3.1-pro-preview", AiProviderDefaults.NormalizeModel(AiProviderType.Gemini, "gemini-2.5-pro"));
        Assert.Equal("gemini-3.5-flash-lite", AiProviderDefaults.NormalizeModel(AiProviderType.Gemini, "gemini-2.5-flash-lite"));
    }

    [Fact]
    public void SharedParsingAndPluralHelpers_HandleEdgeCasesConsistently()
    {
        Assert.True(NumberParsingHelper.TryParseDouble(" 82,5 ", out var v1) && v1 == 82.5);
        Assert.True(NumberParsingHelper.TryParseDouble("82.5", out var v2) && v2 == 82.5);
        Assert.False(NumberParsingHelper.TryParseDouble("NaN", out _));
        Assert.False(NumberParsingHelper.TryParseDouble("Infinity", out _));
        Assert.False(NumberParsingHelper.TryParseDouble(" ", out _));
        Assert.Null(NumberParsingHelper.ParseNullableDouble(""));
        Assert.True(NumberParsingHelper.TryParsePositiveInt("12", out var reps) && reps == 12);
        Assert.False(NumberParsingHelper.TryParsePositiveInt("0", out _));

        Assert.Equal("1 замер", RussianPluralHelper.Measurements(1));
        Assert.Equal("3 замера", RussianPluralHelper.Measurements(3));
        Assert.Equal("12 замеров", RussianPluralHelper.Measurements(12));
        Assert.Equal("1 активная цель", RussianPluralHelper.ActiveGoals(1));
        Assert.Equal("2 активные цели", RussianPluralHelper.ActiveGoals(2));
        Assert.Equal("5 активных целей", RussianPluralHelper.ActiveGoals(5));

        Assert.Equal($"+{1.5:F1} кг (30 дн)", SummaryFormatHelper.FormatWeightDeltaDays(1.5, 4, 30));
        Assert.Null(SummaryFormatHelper.FormatWeightDeltaDays(0, 1, 30));
    }
}
