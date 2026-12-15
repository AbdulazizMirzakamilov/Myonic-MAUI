using System.Diagnostics;
using System.Net;
using System.Text;
using Myonic.Core.Calendar;
using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Services;
using Myonic.Data;
using Myonic.Data.Repositories;
using Myonic.Data.Services;
using Xunit.Abstractions;

namespace Myonic.Tests;

public class PerformanceBenchmarkTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"myonic-bench-{Guid.NewGuid():N}.db3");
    private MyonicDatabase _db = null!;
    private WorkoutSessionRepository _sessionRepo = null!;
    private WorkoutScheduleRepository _scheduleRepo = null!;
    private CalendarService _calendarService = null!;
    private DataBackupService _backupService = null!;

    public PerformanceBenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public async Task InitializeAsync()
    {
        _db = new MyonicDatabase(_dbPath);
        _sessionRepo = new WorkoutSessionRepository(_db);
        _scheduleRepo = new WorkoutScheduleRepository(_db);
        _calendarService = new CalendarService(_sessionRepo, _scheduleRepo);
        _backupService = new DataBackupService(_db);

        var conn = await _db.GetConnectionAsync();

        // Seed sample data: 1 program, 3 program workouts, 10 exercises
        var program = new TrainingProgram { Name = "Hypertrophy Block", IsArchived = false };
        await conn.InsertAsync(program);

        var exercises = new List<Exercise>();
        for (int i = 1; i <= 10; i++)
        {
            var ex = new Exercise
            {
                Name = $"Exercise #{i}",
                Type = i % 2 == 0 ? ExerciseType.Compound : ExerciseType.Isolation,
                MuscleGroup = (MuscleGroup)(i % 11 + 1)
            };
            await conn.InsertAsync(ex);
            exercises.Add(ex);
        }

        // Seed 20 workout sessions each with 5 exercises and 4 sets = 400 sets total
        var rnd = new Random(42);
        for (int s = 1; s <= 20; s++)
        {
            var session = new WorkoutSession
            {
                Title = $"Workout Session #{s}",
                StartedAt = DateTime.Today.AddDays(-s * 2),
                FinishedAt = DateTime.Today.AddDays(-s * 2).AddMinutes(60)
            };
            await conn.InsertAsync(session);

            for (int e = 0; e < 5; e++)
            {
                var we = new WorkoutExercise
                {
                    WorkoutSessionId = session.Id,
                    ExerciseId = exercises[e].Id,
                    Order = e + 1
                };
                await conn.InsertAsync(we);

                for (int r = 1; r <= 4; r++)
                {
                    await conn.InsertAsync(new SetEntry
                    {
                        WorkoutExerciseId = we.Id,
                        SetNumber = r,
                        Weight = 60 + rnd.Next(0, 50),
                        Reps = 8 + rnd.Next(0, 5),
                        Rpe = 7.0 + rnd.Next(0, 3) * 0.5,
                        CompletedAt = session.StartedAt.AddMinutes(10 * e + 2 * r)
                    });
                }
            }
        }
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }

    [Fact]
    public async Task Benchmark_GetSessionDetailAsync_ExecutionTime()
    {
        // Warm-up
        var detail0 = await _sessionRepo.GetSessionDetailAsync(1);
        Assert.NotNull(detail0);

        var sw = Stopwatch.StartNew();
        int iterations = 50;
        for (int i = 0; i < iterations; i++)
        {
            int sessionId = (i % 20) + 1;
            var detail = await _sessionRepo.GetSessionDetailAsync(sessionId);
            Assert.NotNull(detail);
            Assert.Equal(5, detail.Exercises.Count);
        }
        sw.Stop();

        double avgMs = sw.Elapsed.TotalMilliseconds / iterations;
        _output.WriteLine($"[BENCHMARK] GetSessionDetailAsync (Batched Sets): Total {sw.ElapsedMilliseconds} ms, Average per call: {avgMs:F2} ms");
        Assert.True(avgMs < 10.0, $"Batched query should average < 10ms, but was {avgMs}ms");
    }

    [Fact]
    public async Task Benchmark_CalendarIndicators_QueryTime()
    {
        var sw = Stopwatch.StartNew();
        int iterations = 30;
        var start = DateTime.Today.AddMonths(-1);
        var end = DateTime.Today.AddMonths(2);

        for (int i = 0; i < iterations; i++)
        {
            var indicators = await _calendarService.GetIndicatorsForRangeAsync(start, end);
            Assert.NotEmpty(indicators);
        }
        sw.Stop();

        double avgMs = sw.Elapsed.TotalMilliseconds / iterations;
        _output.WriteLine($"[BENCHMARK] GetIndicatorsForRangeAsync (Indexed): Total {sw.ElapsedMilliseconds} ms, Average per call: {avgMs:F2} ms");
        Assert.True(avgMs < 15.0, $"Indexed calendar query should average < 15ms, but was {avgMs}ms");
    }

    [Fact]
    public async Task Benchmark_StreamingJsonExport_ExecutionTimeAndMemory()
    {
        var exportPath = Path.Combine(Path.GetTempPath(), $"myonic-export-bench-{Guid.NewGuid():N}.json");
        try
        {
            long memBefore = GC.GetTotalMemory(true);
            var sw = Stopwatch.StartNew();

            await _backupService.ExportToJsonAsync(exportPath);

            sw.Stop();
            long memAfter = GC.GetTotalMemory(false);
            long memDelta = Math.Max(0, memAfter - memBefore);

            _output.WriteLine($"[BENCHMARK] ExportToJsonAsync (Streaming): Elapsed {sw.ElapsedMilliseconds} ms, Memory delta: {memDelta / 1024} KB");
            Assert.True(File.Exists(exportPath));
            var fileInfo = new FileInfo(exportPath);
            Assert.True(fileInfo.Length > 0);
        }
        finally
        {
            if (File.Exists(exportPath))
                File.Delete(exportPath);
        }
    }

    [Fact]
    public async Task Benchmark_C1_ColdDatabaseReopen_Time()
    {
        // Warm up first open already done in InitializeAsync; close and measure repeated cold opens
        int iterations = 15;
        var sw = new Stopwatch();
        for (int i = 0; i < iterations; i++)
        {
            await _db.CloseConnectionAsync();
            sw.Start();
            await _db.GetConnectionAsync();
            sw.Stop();
        }

        double avgMs = sw.Elapsed.TotalMilliseconds / iterations;
        _output.WriteLine($"[BENCHMARK] C1 ColdReopen (x{iterations}): Total {sw.Elapsed.TotalMilliseconds:F2} ms, Avg {avgMs:F2} ms");
        Assert.True(avgMs < 100.0, $"Cold reopen too slow: {avgMs:F2} ms");
    }

    [Fact]
    public async Task Benchmark_C2_GoalReadsAndScheduleReads_TimeAndAllocations()
    {
        var goalRepo = new GoalRepository(_db);
        var conn = await _db.GetConnectionAsync();
        var ex = await conn.Table<Exercise>().FirstAsync();

        // Seed 12 active goals across all 4 types
        for (int i = 0; i < 12; i++)
        {
            var type = (GoalType)(i % 4);
            await goalRepo.AddAsync(new Goal
            {
                Title = $"Goal #{i}",
                Type = type,
                ExerciseId = type == GoalType.ExerciseWeight ? ex.Id : null,
                BodyPart = type == GoalType.BodyMeasurement ? "Бицепс" : null,
                StartValue = 50,
                CurrentValue = 50,
                TargetValue = 100
            });
        }

        // Seed 2 workouts with DefaultDayOfWeek for schedule benchmark
        var prog = await conn.Table<TrainingProgram>().FirstAsync();
        await conn.InsertAsync(new ProgramWorkout { ProgramId = prog.Id, Name = "Upper", Order = 1, DefaultDayOfWeek = DayOfWeek.Monday });
        await conn.InsertAsync(new ProgramWorkout { ProgramId = prog.Id, Name = "Lower", Order = 2, DefaultDayOfWeek = DayOfWeek.Thursday });

        // Pre-warm schedule once
        var from = DateTime.Today;
        var to = DateTime.Today.AddDays(42);
        await _scheduleRepo.EnsureScheduledWorkoutsForRangeAsync(from, to);

        int goalIterations = 25;
        var swGoals = Stopwatch.StartNew();
        for (int i = 0; i < goalIterations; i++)
        {
            var goals = await goalRepo.GetAllGoalsAsync();
            Assert.Equal(12, goals.Count);
        }
        swGoals.Stop();

        int schedIterations = 30;
        var swSched = Stopwatch.StartNew();
        for (int i = 0; i < schedIterations; i++)
        {
            var activeDates = await _scheduleRepo.GetActiveScheduledDatesForRangeAsync(from, to);
            Assert.NotEmpty(activeDates);
        }
        swSched.Stop();

        _output.WriteLine($"[BENCHMARK] C2 GetAllGoalsAsync (x{goalIterations}, 12 goals): Total {swGoals.Elapsed.TotalMilliseconds:F2} ms, Avg {swGoals.Elapsed.TotalMilliseconds / goalIterations:F2} ms");
        _output.WriteLine($"[BENCHMARK] C2 GetActiveScheduledDatesForRangeAsync (x{schedIterations}, 42d): Total {swSched.Elapsed.TotalMilliseconds:F2} ms, Avg {swSched.Elapsed.TotalMilliseconds / schedIterations:F2} ms");
    }

    [Fact]
    public async Task Benchmark_C4_AnalyzeExerciseProgress90Days_OnLargeHistory()
    {
        var conn = await _db.GetConnectionAsync();
        var targetEx = new Exercise { Name = "Squat Bench History", Type = ExerciseType.Compound };
        await conn.InsertAsync(targetEx);

        // Seed 180 historical sessions over 2 years (most older than 90 days) with 4 sets each = 720 sets
        await _db.WriteAsync(syncConn =>
        {
            var baseUtc = DateTime.UtcNow;
            for (int i = 0; i < 180; i++)
            {
                var session = new WorkoutSession
                {
                    Title = $"Hist #{i}",
                    StartedAt = baseUtc.AddDays(-i * 4),
                    FinishedAt = baseUtc.AddDays(-i * 4).AddHours(1)
                };
                syncConn.Insert(session);

                var we = new WorkoutExercise
                {
                    WorkoutSessionId = session.Id,
                    ExerciseId = targetEx.Id,
                    Order = 1
                };
                syncConn.Insert(we);

                for (int s = 1; s <= 4; s++)
                {
                    syncConn.Insert(new SetEntry
                    {
                        WorkoutExerciseId = we.Id,
                        SetNumber = s,
                        Weight = 100 + s * 2.5,
                        Reps = 6,
                        CompletedAt = session.StartedAt.AddMinutes(s * 3)
                    });
                }
            }
        });

        using var client = new HttpClient(new FakeAiHttpHandler());
        var aiService = new GeminiAiAnalysisService(new FakeAiSettings(), _sessionRepo, client);

        // Warm-up
        _ = await aiService.AnalyzeExerciseProgressAsync(targetEx.Id, days: 90);

        int iterations = 15;
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            var res = await aiService.AnalyzeExerciseProgressAsync(targetEx.Id, days: 90);
            Assert.True(res.IsSuccess);
        }
        sw.Stop();
        long allocAfter = GC.GetTotalAllocatedBytes(precise: true);

        _output.WriteLine($"[BENCHMARK] C4 AnalyzeExerciseProgressAsync(90d on 180 sessions, x{iterations}): Total {sw.Elapsed.TotalMilliseconds:F2} ms, Avg {sw.Elapsed.TotalMilliseconds / iterations:F2} ms, Alloc {(allocAfter - allocBefore) / 1024} KB");
    }

    [Fact]
    public void Benchmark_C5_PlanTextFormatter_SpeedAndAllocations()
    {
        // Warm up JIT
        _ = PlanTextFormatter.Format(4, 8, 12, 82.5, 7.5, 8.5);

        int iterations = 20_000;
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        int lenSum = 0;
        for (int i = 0; i < iterations; i++)
        {
            lenSum += PlanTextFormatter.Format(4, 8, 12, 82.5, 7.5, 8.5).Length;
        }
        sw.Stop();
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();

        Assert.True(lenSum > 0);
        _output.WriteLine($"[BENCHMARK] C5 PlanTextFormatter.Format (x{iterations}): Total {sw.Elapsed.TotalMilliseconds:F2} ms, Alloc {(allocAfter - allocBefore) / 1024} KB");
    }

    private sealed class FakeAiHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                {"candidates":[{"content":{"parts":[{"text":"OK"}]},"finishReason":"STOP"}]}
                """, Encoding.UTF8, "application/json")
            });
    }

    private sealed class FakeAiSettings : IAiSettingsService
    {
        public AiProviderType Provider { get; set; } = AiProviderType.Gemini;
        public Task<string?> GetApiKeyAsync() => Task.FromResult<string?>("fake-key");
        public Task SaveApiKeyAsync(string? apiKey) => Task.CompletedTask;
        public string GetSelectedModel() => "gemini-2.5-flash";
        public void SaveSelectedModel(string modelName) { }
        public string GetBaseUrl() => "https://generativelanguage.googleapis.com";
        public void SaveBaseUrl(string baseUrl) { }
        public Task<bool> IsConfiguredAsync() => Task.FromResult(true);
        public IReadOnlyList<string> GetModelsForProvider(AiProviderType provider) => AiProviderDefaults.GetDefaultModels(provider);
    }
}
