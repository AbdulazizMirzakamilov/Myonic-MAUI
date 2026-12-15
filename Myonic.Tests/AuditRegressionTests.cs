using System.Net;
using System.Text;
using System.Text.Json;
using Myonic.Core.Analysis;
using Myonic.Core.Calendar;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Services;
using Myonic.Data;
using Myonic.Data.Repositories;
using Myonic.Data.Services;

namespace Myonic.Tests;

public class AuditRegressionTests : IAsyncLifetime
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"myonic-audit-test-{Guid.NewGuid():N}.db3");
    private MyonicDatabase _db = null!;

    public async Task InitializeAsync()
    {
        _db = new MyonicDatabase(_dbPath);
        await _db.GetConnectionAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }

    [Fact]
    public async Task CalendarService_DoesNotFalselyCorrelate_UnrelatedSessionOnSameDay()
    {
        var sessionRepo = new WorkoutSessionRepository(_db);
        var scheduleRepo = new WorkoutScheduleRepository(_db);
        var calendar = new CalendarService(sessionRepo, scheduleRepo);
        var conn = await _db.GetConnectionAsync();

        var program = new TrainingProgram { Name = "PPL", IsArchived = false };
        await conn.InsertAsync(program);

        var planned = new ProgramWorkout
        {
            ProgramId = program.Id,
            Name = "Ноги",
            DefaultDayOfWeek = DateTime.Today.DayOfWeek,
            Order = 1
        };
        await conn.InsertAsync(planned);

        // Complete an unrelated free workout with a completely different title on Today
        var sessionId = await sessionRepo.StartEmptySessionAsync("Кардио");
        await sessionRepo.FinishSessionAsync(sessionId);

        var items = await calendar.GetWorkoutsForDateAsync(DateTime.Today);

        Assert.Contains(items, i => i.Status == CalendarWorkoutStatus.Completed && i.Title == "Кардио");
        Assert.Contains(items, i => i.Status == CalendarWorkoutStatus.Planned && i.Title == "Ноги");
    }

    [Fact]
    public async Task CalendarService_IndicatorsRemainActive_WhenOneOfTwoSameDayWorkoutsCancelled()
    {
        var sessionRepo = new WorkoutSessionRepository(_db);
        var scheduleRepo = new WorkoutScheduleRepository(_db);
        var calendar = new CalendarService(sessionRepo, scheduleRepo);
        var conn = await _db.GetConnectionAsync();

        var targetDate = DateTime.Today.AddDays(3);
        var program = new TrainingProgram { Name = "Split", IsArchived = false };
        await conn.InsertAsync(program);

        var w1 = new ProgramWorkout { ProgramId = program.Id, Name = "Утро", DefaultDayOfWeek = targetDate.DayOfWeek, Order = 1 };
        var w2 = new ProgramWorkout { ProgramId = program.Id, Name = "Вечер", DefaultDayOfWeek = targetDate.DayOfWeek, Order = 2 };
        await conn.InsertAsync(w1);
        await conn.InsertAsync(w2);

        await scheduleRepo.CancelScheduledWorkoutAsync(w1.Id, targetDate);

        var indicators = await calendar.GetIndicatorsForRangeAsync(targetDate, targetDate);
        Assert.True(indicators[targetDate].HasPlanned);
    }

    [Fact]
    public async Task TrainingProgramRepository_UpdateWorkout_PrunesStaleFuturePlannedEntries()
    {
        var programRepo = new TrainingProgramRepository(_db);
        var scheduleRepo = new WorkoutScheduleRepository(_db);
        var conn = await _db.GetConnectionAsync();

        var programId = await programRepo.AddProgramAsync(new TrainingProgram { Name = "Upper Lower" });
        var futureMon = DateTime.Today.AddDays(1);
        while (futureMon.DayOfWeek != DayOfWeek.Monday) futureMon = futureMon.AddDays(1);

        var workout = new ProgramWorkout
        {
            ProgramId = programId,
            Name = "Upper A",
            DefaultDayOfWeek = DayOfWeek.Monday,
            Order = 1
        };
        await programRepo.AddWorkoutAsync(workout);

        await scheduleRepo.EnsureScheduledWorkoutsForRangeAsync(futureMon, futureMon.AddDays(14));
        var before = await conn.Table<ScheduledWorkout>().Where(sw => sw.ProgramWorkoutId == workout.Id).ToListAsync();
        Assert.NotEmpty(before);

        workout.DefaultDayOfWeek = DayOfWeek.Wednesday;
        await programRepo.UpdateWorkoutAsync(workout);

        var after = await conn.Table<ScheduledWorkout>().Where(sw => sw.ProgramWorkoutId == workout.Id).ToListAsync();
        Assert.Empty(after);
    }

    [Fact]
    public async Task BodyMeasurementRepository_GetWeightHistory_ReturnsMostRecentLimitInAscendingOrder()
    {
        var repo = new BodyMeasurementRepository(_db);
        var baseDate = DateTime.UtcNow.AddDays(-10);

        for (int i = 0; i < 5; i++)
        {
            await repo.AddAsync(new BodyMeasurement
            {
                Date = baseDate.AddDays(i),
                WeightKg = 80 + i
            });
        }

        var history = await repo.GetWeightHistoryAsync(baseDate.AddDays(-1), limit: 3);
        Assert.Equal(3, history.Count);
        Assert.Equal([82, 83, 84], history.Select(h => h.WeightKg).ToArray());
    }

    [Fact]
    public async Task GoalRepository_MapsAllBodyMeasurementPartsIncludingCalfThighHipsBodyFat()
    {
        var repo = new GoalRepository(_db);
        var measRepo = new BodyMeasurementRepository(_db);

        await measRepo.AddAsync(new BodyMeasurement
        {
            Date = DateTime.UtcNow,
            WeightKg = 82,
            CalfCm = 41.5,
            ThighCm = 62.0,
            HipsCm = 101.0,
            BodyFatPercentage = 14.5
        });

        await repo.AddAsync(new Goal { Title = "Икры", Type = GoalType.BodyMeasurement, BodyPart = "Голень", StartValue = 38, TargetValue = 43 });
        await repo.AddAsync(new Goal { Title = "Квадр", Type = GoalType.BodyMeasurement, BodyPart = "Бедро", StartValue = 58, TargetValue = 65 });
        await repo.AddAsync(new Goal { Title = "Таз", Type = GoalType.BodyMeasurement, BodyPart = "Бёдра", StartValue = 98, TargetValue = 105 });
        await repo.AddAsync(new Goal { Title = "Сушка", Type = GoalType.BodyMeasurement, BodyPart = "Процент жира", StartValue = 18, TargetValue = 12 });

        var goals = await repo.GetAllGoalsAsync();
        Assert.Equal(41.5, goals.First(g => g.Title == "Икры").CurrentValue);
        Assert.Equal(62.0, goals.First(g => g.Title == "Квадр").CurrentValue);
        Assert.Equal(101.0, goals.First(g => g.Title == "Таз").CurrentValue);
        Assert.Equal(14.5, goals.First(g => g.Title == "Сушка").CurrentValue);
    }

    [Fact]
    public async Task WorkoutSessionRepository_GetExerciseHistory_ExcludesUnfinishedSessions()
    {
        var sessionRepo = new WorkoutSessionRepository(_db);
        var conn = await _db.GetConnectionAsync();
        var ex = await conn.Table<Exercise>().FirstAsync();

        var openSessionId = await sessionRepo.StartEmptySessionAsync("Open");
        var we = await sessionRepo.AddExerciseToSessionAsync(openSessionId, ex.Id);
        await sessionRepo.AddSetAsync(we.WorkoutExerciseId, 120, 5, 8);

        var history = await sessionRepo.GetExerciseHistoryAsync(ex.Id);
        Assert.Empty(history.Sessions);
        Assert.Equal(0, history.TotalSetsCount);
    }

    [Fact]
    public void PlanFactAnalyzer_PopulatesDistinctWorkoutExerciseIds()
    {
        var detail = new WorkoutSessionDetail
        {
            Id = 1,
            Title = "Тест",
            StartedAt = DateTime.UtcNow,
            Exercises =
            [
                new SessionExerciseDetail
                {
                    WorkoutExerciseId = 101,
                    ExerciseId = 5,
                    ExerciseName = "Жим",
                    Sets = [new SetEntry { SetNumber = 1, Weight = 80, Reps = 8 }]
                },
                new SessionExerciseDetail
                {
                    WorkoutExerciseId = 102,
                    ExerciseId = 5,
                    ExerciseName = "Жим (лёгкий)",
                    Sets = [new SetEntry { SetNumber = 1, Weight = 60, Reps = 12 }]
                }
            ]
        };

        var analysis = PlanFactAnalyzer.Analyze(detail);
        Assert.Equal(2, analysis.Exercises.Count);
        Assert.Equal(101, analysis.Exercises[0].WorkoutExerciseId);
        Assert.Equal(102, analysis.Exercises[1].WorkoutExerciseId);
    }

    [Fact]
    public async Task DataBackupService_RejectsUnsupportedSchemaVersion()
    {
        var svc = new DataBackupService(_db);
        var json = JsonSerializer.Serialize(new BackupDataRoot
        {
            Metadata = new BackupMetadata { SchemaVersion = 999 }
        });

        var result = await svc.ImportFromJsonAsync(json);
        Assert.False(result.Success);
        Assert.Contains("версия", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DataBackupService_RejectsCorruptSqliteBackupWithoutOverwritingCurrentData()
    {
        var svc = new DataBackupService(_db);
        var conn = await _db.GetConnectionAsync();
        await conn.InsertAsync(new TrainingProgram { Name = "ExistingProgram" });

        var corruptPath = Path.Combine(Path.GetTempPath(), $"myonic-corrupt-{Guid.NewGuid():N}.db3");
        await File.WriteAllTextAsync(corruptPath, "not a sqlite database");
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => svc.RestoreSqliteBackupAsync(corruptPath));

            var freshConn = await _db.GetConnectionAsync();
            var programs = await freshConn.Table<TrainingProgram>().ToListAsync();
            Assert.Contains(programs, p => p.Name == "ExistingProgram");
        }
        finally
        {
            if (File.Exists(corruptPath))
                File.Delete(corruptPath);
        }
    }

    [Fact]
    public async Task GeminiAiAnalysisService_RejectsInsecureRemoteHttpEndpoint_AndSanitizesErrors()
    {
        var settings = new FakeAiSettings
        {
            Provider = AiProviderType.Custom,
            BaseUrl = "http://insecure.example.com/v1",
            ApiKey = "secret-token-xyz",
            SelectedModel = "model"
        };
        var handler = new InlineHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var client = new HttpClient(handler);
        var service = new GeminiAiAnalysisService(settings, new EmptySessionRepo(), client);

        var testRes = await service.TestConnectionAsync(AiProviderType.Custom, "secret-token-xyz", "model", "http://insecure.example.com/v1");
        Assert.False(testRes.IsSuccess);
        Assert.DoesNotContain("secret-token-xyz", testRes.Message);
        Assert.Contains("HTTPS", testRes.Message);
    }

    [Fact]
    public async Task GeminiAiAnalysisService_FiltersExerciseHistoryByDays()
    {
        string capturedPrompt = string.Empty;
        var handler = new InlineHandler(async req =>
        {
            capturedPrompt = await req.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"OK"}}]}""", Encoding.UTF8, "application/json")
            };
        });

        var settings = new FakeAiSettings
        {
            Provider = AiProviderType.Custom,
            BaseUrl = "http://localhost:11434/v1",
            ApiKey = "ollama",
            SelectedModel = "llama3"
        };
        var repo = new EmptySessionRepo
        {
            History = new ExerciseHistorySummary
            {
                ExerciseId = 1,
                ExerciseName = "Присед",
                Sessions =
                [
                    new ExerciseHistoryItem { SessionId = 1, WorkoutTitle = "RecentWorkout", Date = DateTime.UtcNow.AddDays(-5) },
                    new ExerciseHistoryItem { SessionId = 2, WorkoutTitle = "AncientWorkout", Date = DateTime.UtcNow.AddDays(-120) }
                ]
            }
        };

        using var client = new HttpClient(handler);
        var service = new GeminiAiAnalysisService(settings, repo, client);

        var res = await service.AnalyzeExerciseProgressAsync(1, days: 30);
        Assert.True(res.IsSuccess);
        Assert.Contains("RecentWorkout", capturedPrompt);
        Assert.DoesNotContain("AncientWorkout", capturedPrompt);
    }

    [Fact]
    public void GeminiAiAnalysisService_Dispose_DoesNotDisposeInjectedHttpClient()
    {
        using var externalClient = new HttpClient(new InlineHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        var service = new GeminiAiAnalysisService(new FakeAiSettings(), new EmptySessionRepo(), externalClient);

        service.Dispose();

        // External HttpClient must remain usable after service disposal
        var exception = Record.Exception(() => externalClient.Timeout = TimeSpan.FromSeconds(10));
        Assert.Null(exception);
    }

    [Fact]
    public async Task MyonicDatabase_DisposeAsync_IsIdempotent()
    {
        var tempDbPath = Path.Combine(Path.GetTempPath(), $"myonic-dispose-test-{Guid.NewGuid():N}.db3");
        var db = new MyonicDatabase(tempDbPath);
        try
        {
            await db.GetConnectionAsync();
            await db.DisposeAsync();
            await db.DisposeAsync();
        }
        finally
        {
            if (File.Exists(tempDbPath))
            {
                try { File.Delete(tempDbPath); } catch { }
            }
        }
    }

    private sealed class InlineHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => fn(request);
    }

    private sealed class FakeAiSettings : IAiSettingsService
    {
        public AiProviderType Provider { get; set; }
        public string? ApiKey { get; set; }
        public string SelectedModel { get; set; } = string.Empty;
        public string BaseUrl { get; set; } = string.Empty;
        public Task<string?> GetApiKeyAsync() => Task.FromResult(ApiKey);
        public Task SaveApiKeyAsync(string? apiKey) { ApiKey = apiKey; return Task.CompletedTask; }
        public string GetSelectedModel() => SelectedModel;
        public void SaveSelectedModel(string modelName) => SelectedModel = modelName;
        public string GetBaseUrl() => BaseUrl;
        public void SaveBaseUrl(string baseUrl) => BaseUrl = baseUrl;
        public Task<bool> IsConfiguredAsync() => Task.FromResult(Provider == AiProviderType.Custom || !string.IsNullOrWhiteSpace(ApiKey));
        public IReadOnlyList<string> GetModelsForProvider(AiProviderType provider) => [];
    }

    private sealed class EmptySessionRepo : IWorkoutSessionRepository
    {
        public ExerciseHistorySummary? History { get; set; }
        public Task<ActiveSessionSummary?> GetActiveSessionSummaryAsync() => Task.FromResult<ActiveSessionSummary?>(null);
        public Task<int> StartSessionFromProgramWorkoutAsync(int programWorkoutId, int? scheduledWorkoutId = null) => Task.FromResult(1);
        public Task<int> StartEmptySessionAsync(string title) => Task.FromResult(1);
        public Task<SessionExerciseDetail> AddExerciseToSessionAsync(int sessionId, int exerciseId) => throw new NotImplementedException();
        public Task DeleteExerciseFromSessionAsync(int workoutExerciseId) => Task.CompletedTask;
        public Task<WorkoutSessionDetail?> GetSessionDetailAsync(int sessionId) => Task.FromResult<WorkoutSessionDetail?>(null);
        public Task<SetEntry> AddSetAsync(int workoutExerciseId, double weight, int reps, double? rpe, string? comment = null) => throw new NotImplementedException();
        public Task DeleteSetAsync(int setId) => Task.CompletedTask;
        public Task FinishSessionAsync(int sessionId, string? comment = null) => Task.CompletedTask;
        public Task DiscardSessionAsync(int sessionId) => Task.CompletedTask;
        public Task<IReadOnlyList<PastWorkoutSummary>> GetPastSessionsAsync() => Task.FromResult<IReadOnlyList<PastWorkoutSummary>>([]);
        public Task<int> GetCompletedSessionsCountAsync() => Task.FromResult(0);
        public Task<IReadOnlyList<DateTime>> GetCompletedSessionDatesAsync(DateTime fromUtc, DateTime toUtc) => Task.FromResult<IReadOnlyList<DateTime>>([]);
        public Task<IReadOnlyList<WorkoutSessionDetail>> GetSessionsForDateAsync(DateTime date) => Task.FromResult<IReadOnlyList<WorkoutSessionDetail>>([]);
        public Task<ExerciseHistorySummary> GetExerciseHistoryAsync(int exerciseId) => Task.FromResult(History ?? new ExerciseHistorySummary());
        public Task<AnalyticsSummary> GetAnalyticsSummaryAsync(AnalyticsPeriod period = AnalyticsPeriod.Days30) => Task.FromResult(new AnalyticsSummary());
    }
}
