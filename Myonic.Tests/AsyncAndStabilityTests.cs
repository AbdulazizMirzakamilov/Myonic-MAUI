using System.Net;
using Myonic.Core.Async;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Services;
using Myonic.Data.Services;

namespace Myonic.Tests;

public class AsyncAndStabilityTests
{
    private sealed class MockHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handlerFunc)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handlerFunc(request, cancellationToken);
    }

    private sealed class StubAiSettingsService : IAiSettingsService
    {
        public AiProviderType Provider { get; set; } = AiProviderType.Gemini;
        public string? ApiKey { get; set; } = "fake-secret-key-999";
        public string SelectedModel { get; set; } = "gemini-2.5-flash";
        public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com";
        public Exception? ThrowOnGetKey { get; set; }

        public Task<string?> GetApiKeyAsync()
        {
            if (ThrowOnGetKey != null) throw ThrowOnGetKey;
            return Task.FromResult(ApiKey);
        }

        public Task SaveApiKeyAsync(string? apiKey)
        {
            ApiKey = apiKey;
            return Task.CompletedTask;
        }

        public string GetSelectedModel() => SelectedModel;
        public void SaveSelectedModel(string modelName) => SelectedModel = modelName;
        public string GetBaseUrl() => BaseUrl;
        public void SaveBaseUrl(string baseUrl) => BaseUrl = baseUrl;
        public Task<bool> IsConfiguredAsync() => Task.FromResult(!string.IsNullOrWhiteSpace(ApiKey));
        public IReadOnlyList<string> GetModelsForProvider(AiProviderType provider) => AiProviderDefaults.GetDefaultModels(provider);
    }

    private sealed class StubWorkoutSessionRepository : IWorkoutSessionRepository
    {
        public Exception? ThrowOnRead { get; set; }

        public Task<WorkoutSessionDetail?> GetSessionDetailAsync(int sessionId)
        {
            if (ThrowOnRead != null) throw ThrowOnRead;
            return Task.FromResult<WorkoutSessionDetail?>(new WorkoutSessionDetail
            {
                Id = sessionId,
                Title = "Жимовая тренировка",
                StartedAt = DateTime.UtcNow.AddMinutes(-45),
                FinishedAt = DateTime.UtcNow
            });
        }

        public Task<ExerciseHistorySummary> GetExerciseHistoryAsync(int exerciseId)
        {
            if (ThrowOnRead != null) throw ThrowOnRead;
            return Task.FromResult(new ExerciseHistorySummary
            {
                ExerciseId = exerciseId,
                ExerciseName = "Жим лёжа"
            });
        }

        public Task<ActiveSessionSummary?> GetActiveSessionSummaryAsync() => Task.FromResult<ActiveSessionSummary?>(null);
        public Task<int> StartSessionFromProgramWorkoutAsync(int programWorkoutId, int? scheduledWorkoutId = null) => Task.FromResult(1);
        public Task<int> StartEmptySessionAsync(string title) => Task.FromResult(1);
        public Task<SessionExerciseDetail> AddExerciseToSessionAsync(int sessionId, int exerciseId) => throw new NotImplementedException();
        public Task DeleteExerciseFromSessionAsync(int workoutExerciseId) => Task.CompletedTask;
        public Task<SetEntry> AddSetAsync(int workoutExerciseId, double weight, int reps, double? rpe, string? comment = null) => throw new NotImplementedException();
        public Task DeleteSetAsync(int setId) => Task.CompletedTask;
        public Task FinishSessionAsync(int sessionId, string? comment = null) => Task.CompletedTask;
        public Task DiscardSessionAsync(int sessionId) => Task.CompletedTask;
        public Task<IReadOnlyList<PastWorkoutSummary>> GetPastSessionsAsync() => Task.FromResult<IReadOnlyList<PastWorkoutSummary>>([]);
        public Task<int> GetCompletedSessionsCountAsync() => Task.FromResult(0);
        public Task<IReadOnlyList<DateTime>> GetCompletedSessionDatesAsync(DateTime fromUtc, DateTime toUtc) => Task.FromResult<IReadOnlyList<DateTime>>([]);
        public Task<IReadOnlyList<WorkoutSessionDetail>> GetSessionsForDateAsync(DateTime date) => Task.FromResult<IReadOnlyList<WorkoutSessionDetail>>([]);
        public Task<AnalyticsSummary> GetAnalyticsSummaryAsync(AnalyticsPeriod period = AnalyticsPeriod.Days30) => Task.FromResult(new AnalyticsSummary());
    }

    [Fact]
    public async Task AsyncExecutionGate_BlocksConcurrentDoubleTaps_AndExecutesOnce()
    {
        var gate = new AsyncExecutionGate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int executionCount = 0;

        var firstRun = gate.TryRunAsync(async () =>
        {
            Interlocked.Increment(ref executionCount);
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;
        Assert.True(gate.IsRunning);

        var secondRan = await gate.TryRunAsync(() =>
        {
            Interlocked.Increment(ref executionCount);
            return Task.CompletedTask;
        });
        var thirdRan = await gate.TryRunAsync(() =>
        {
            Interlocked.Increment(ref executionCount);
            return Task.CompletedTask;
        });

        Assert.False(secondRan);
        Assert.False(thirdRan);
        Assert.Equal(1, executionCount);

        release.SetResult();
        var firstRan = await firstRun;

        Assert.True(firstRan);
        Assert.False(gate.IsRunning);

        var afterReleaseRan = await gate.TryRunAsync(() =>
        {
            Interlocked.Increment(ref executionCount);
            return Task.CompletedTask;
        });

        Assert.True(afterReleaseRan);
        Assert.Equal(2, executionCount);
    }

    [Fact]
    public async Task AsyncExecutionGate_ResetsAfterExceptionAndCancellation()
    {
        var gate = new AsyncExecutionGate();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            gate.TryRunAsync(() => throw new InvalidOperationException("boom")));

        Assert.False(gate.IsRunning);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            gate.TryRunAsync(() => Task.FromCanceled(new CancellationToken(true))));

        Assert.False(gate.IsRunning);

        bool recovered = await gate.TryRunAsync(() => Task.CompletedTask);
        Assert.True(recovered);
    }

    [Fact]
    public void LatestRequestCoordinator_CancelsPreviousTokens_AndValidatesVersion()
    {
        using var coordinator = new LatestRequestCoordinator();

        var token1 = coordinator.BeginRequest(out var v1);
        Assert.True(coordinator.IsCurrent(v1, token1));
        Assert.False(token1.IsCancellationRequested);

        var token2 = coordinator.BeginRequest(out var v2);
        Assert.True(token1.IsCancellationRequested);
        Assert.False(coordinator.IsCurrent(v1, token1));
        Assert.True(coordinator.IsCurrent(v2, token2));
        Assert.False(token2.IsCancellationRequested);

        coordinator.CancelCurrent();
        Assert.True(token2.IsCancellationRequested);
        Assert.False(coordinator.IsCurrent(v2, token2));

        var token3 = coordinator.BeginRequest(out var v3);
        Assert.True(coordinator.IsCurrent(v3, token3));

        coordinator.Dispose();
        Assert.True(token3.IsCancellationRequested);
        Assert.False(coordinator.IsCurrent(v3, token3));

        var postDisposeToken = coordinator.BeginRequest(out var v4);
        Assert.True(postDisposeToken.IsCancellationRequested);
        Assert.False(coordinator.IsCurrent(v4, postDisposeToken));
    }

    [Fact]
    public async Task SafeFireAndForget_InvokesCallbackOnException_AndIgnoresCancellation()
    {
        var captured = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);

        FaultingTask().SafeFireAndForget(ex => captured.TrySetResult(ex), context: "UnitTest");

        var reported = await captured.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsType<InvalidOperationException>(reported);
        Assert.Equal("background failure", reported.Message);

        bool cancelCallbackInvoked = false;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Task.FromCanceled(cts.Token).SafeFireAndForget(_ => cancelCallbackInvoked = true, context: "UnitTestCancel");
        await Task.Delay(50);

        Assert.False(cancelCallbackInvoked);

        static async Task FaultingTask()
        {
            await Task.Yield();
            throw new InvalidOperationException("background failure");
        }
    }

    [Fact]
    public async Task GeminiAiAnalysis_CanceledBeforeCall_ReturnsFailureWithoutThrowing()
    {
        var settings = new StubAiSettingsService();
        var repo = new StubWorkoutSessionRepository();
        using var httpClient = new HttpClient(new MockHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        using var service = new GeminiAiAnalysisService(settings, repo, httpClient);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var sessionResult = await service.AnalyzeWorkoutSessionAsync(1, cts.Token);
        var exerciseResult = await service.AnalyzeExerciseProgressAsync(1, 90, cts.Token);

        Assert.False(sessionResult.IsSuccess);
        Assert.Contains("отменён", sessionResult.ErrorMessage!, StringComparison.OrdinalIgnoreCase);

        Assert.False(exerciseResult.IsSuccess);
        Assert.Contains("отменён", exerciseResult.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GeminiAiAnalysis_RepositoryAndSettingsErrors_ReturnCleanFailureResult()
    {
        var settings = new StubAiSettingsService { ThrowOnGetKey = new IOException("keystore locked") };
        var repo = new StubWorkoutSessionRepository();
        using var httpClient = new HttpClient(new MockHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        using var service = new GeminiAiAnalysisService(settings, repo, httpClient);

        var keyErrorResult = await service.AnalyzeWorkoutSessionAsync(1);
        Assert.False(keyErrorResult.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(keyErrorResult.ErrorMessage));

        settings.ThrowOnGetKey = null;
        repo.ThrowOnRead = new InvalidOperationException("db unavailable");

        var dbSessionError = await service.AnalyzeWorkoutSessionAsync(1);
        var dbExerciseError = await service.AnalyzeExerciseProgressAsync(1);

        Assert.False(dbSessionError.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(dbSessionError.ErrorMessage));
        Assert.False(dbExerciseError.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(dbExerciseError.ErrorMessage));
    }

    [Fact]
    public async Task GeminiAiAnalysis_HttpTimeout_ReturnsTimeoutMessageWithoutLeakingKey()
    {
        var settings = new StubAiSettingsService { ApiKey = "super-secret-token-xyz" };
        var repo = new StubWorkoutSessionRepository();
        using var httpClient = new HttpClient(new MockHttpMessageHandler((_, _) =>
            throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout")));
        using var service = new GeminiAiAnalysisService(settings, repo, httpClient);

        var result = await service.AnalyzeWorkoutSessionAsync(1);

        Assert.False(result.IsSuccess);
        Assert.Contains("тайм-аут", result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("super-secret-token-xyz", result.ErrorMessage!);
    }
}
