using System.Net;
using System.Text;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Services;
using Myonic.Data.Services;

namespace Myonic.Tests;

public class AiInsightsAndByokTests
{
    private sealed class MockHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request);
    }

    private sealed class StubSettings : IAiSettingsService
    {
        public AiProviderType Provider { get; set; } = AiProviderType.OpenAI;
        public string? ApiKey { get; set; } = "fake-key";
        public string SelectedModel { get; set; } = "gpt-4.1-mini";
        public string BaseUrl { get; set; } = "https://api.openai.com/v1";

        public Task<string?> GetApiKeyAsync() => Task.FromResult(ApiKey);
        public Task SaveApiKeyAsync(string? apiKey) { ApiKey = apiKey; return Task.CompletedTask; }
        public string GetSelectedModel() => SelectedModel;
        public void SaveSelectedModel(string modelName) => SelectedModel = modelName;
        public string GetBaseUrl() => BaseUrl;
        public void SaveBaseUrl(string baseUrl) => BaseUrl = baseUrl;
        public Task<bool> IsConfiguredAsync() => Task.FromResult(!AiProviderDefaults.RequiresApiKey(Provider, BaseUrl) || !string.IsNullOrWhiteSpace(ApiKey));
        public IReadOnlyList<string> GetModelsForProvider(AiProviderType provider) => AiProviderDefaults.GetDefaultModels(provider);
    }

    private sealed class StubSessionRepo : IWorkoutSessionRepository
    {
        public Task<AnalyticsSummary> GetAnalyticsSummaryAsync(AnalyticsPeriod period = AnalyticsPeriod.Days30) =>
            Task.FromResult(new AnalyticsSummary
            {
                Period = period,
                TotalWorkouts = 12,
                TotalVolumeKg = 24500,
                TotalSets = 120,
                TotalReps = 850,
                WorkoutsPerWeek = 3.0,
                AverageDuration = TimeSpan.FromMinutes(65),
                PersonalRecordsCount = 3,
                CompoundSetsCount = 80,
                IsolationSetsCount = 40,
                WeeklyPoints = [new WeeklyVolumePoint(new DateTime(2026, 12, 1), "Нед 1", 6000, 3)],
                MuscleDistribution = [new MuscleGroupDistributionItem("Грудь", 30, 6000, 25)]
            });

        public Task<ActiveSessionSummary?> GetActiveSessionSummaryAsync() => Task.FromResult<ActiveSessionSummary?>(null);
        public Task<int> StartSessionFromProgramWorkoutAsync(int programWorkoutId, int? scheduledWorkoutId = null) => Task.FromResult(1);
        public Task<int> StartEmptySessionAsync(string title) => Task.FromResult(1);
        public Task<WorkoutSessionDetail?> GetSessionDetailAsync(int sessionId) => Task.FromResult<WorkoutSessionDetail?>(null);
        public Task<SessionExerciseDetail> AddExerciseToSessionAsync(int sessionId, int exerciseId) => throw new NotImplementedException();
        public Task DeleteExerciseFromSessionAsync(int workoutExerciseId) => Task.CompletedTask;
        public Task<SetEntry> AddSetAsync(int workoutExerciseId, double weight, int reps, double? rpe, string? comment = null) => throw new NotImplementedException();
        public Task DeleteSetAsync(int setId) => Task.CompletedTask;
        public Task FinishSessionAsync(int sessionId, string? comment = null) => Task.CompletedTask;
        public Task DiscardSessionAsync(int sessionId) => Task.CompletedTask;
        public Task<IReadOnlyList<PastWorkoutSummary>> GetPastSessionsAsync() => Task.FromResult<IReadOnlyList<PastWorkoutSummary>>([]);
        public Task<int> GetCompletedSessionsCountAsync() => Task.FromResult(12);
        public Task<IReadOnlyList<DateTime>> GetCompletedSessionDatesAsync(DateTime fromUtc, DateTime toUtc) => Task.FromResult<IReadOnlyList<DateTime>>([]);
        public Task<IReadOnlyList<WorkoutSessionDetail>> GetSessionsForDateAsync(DateTime date) => Task.FromResult<IReadOnlyList<WorkoutSessionDetail>>([]);
        public Task<ExerciseHistorySummary> GetExerciseHistoryAsync(int exerciseId) => Task.FromResult(new ExerciseHistorySummary());
    }

    [Fact]
    public void GeminiModels_IncludeLatestModels_AndPreserveGemini4Argon()
    {
        var models = AiProviderDefaults.GetDefaultModels(AiProviderType.Gemini);
        Assert.Contains("gemini-4-hydrogen", models);
        Assert.Contains("gemini-4-argon", models);
        Assert.Contains("gemini-3.8-flash", models);
        Assert.Equal("gemini-4-argon", AiProviderDefaults.NormalizeModel(AiProviderType.Gemini, "gemini-4-argon"));
    }

    [Fact]
    public void RequiresApiKey_FalseForLocalProviders_TrueForCloudProviders()
    {
        Assert.False(AiProviderDefaults.RequiresApiKey(AiProviderType.Ollama));
        Assert.False(AiProviderDefaults.RequiresApiKey(AiProviderType.LmStudio));
        Assert.False(AiProviderDefaults.RequiresApiKey(AiProviderType.Custom, "http://localhost:11434/v1"));
        Assert.True(AiProviderDefaults.RequiresApiKey(AiProviderType.Gemini));
        Assert.True(AiProviderDefaults.RequiresApiKey(AiProviderType.Anthropic));
        Assert.True(AiProviderDefaults.RequiresApiKey(AiProviderType.OpenRouter));
        Assert.True(AiProviderDefaults.RequiresApiKey(AiProviderType.Custom, "https://example.com/v1"));
    }

    [Fact]
    public async Task Ollama_WithoutApiKey_SendsOpenAiCompatibleRequestWithoutAuthHeader()
    {
        HttpRequestMessage? captured = null;
        string? capturedBody = null;
        var handler = new MockHandler(async req =>
        {
            captured = req;
            capturedBody = await req.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"role":"assistant","content":"Готово!"}}]}""", Encoding.UTF8, "application/json")
            };
        });

        var settings = new StubSettings
        {
            Provider = AiProviderType.Ollama,
            ApiKey = null,
            SelectedModel = "qwen3:8b",
            BaseUrl = "http://localhost:11434/v1"
        };
        using var client = new HttpClient(handler);
        var service = new GeminiAiAnalysisService(settings, new StubSessionRepo(), client);

        var result = await service.AnalyzePeriodAsync(AnalyticsPeriod.Days30);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal("http://localhost:11434/v1/chat/completions", captured!.RequestUri!.ToString());
        Assert.Null(captured.Headers.Authorization);
        using var doc = System.Text.Json.JsonDocument.Parse(capturedBody!);
        var promptText = doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Contains("24,500", promptText);
        Assert.Contains("Грудь", promptText);
    }

    [Fact]
    public async Task Anthropic_UsesNativeMessagesEndpointAndHeaders()
    {
        HttpRequestMessage? captured = null;
        var handler = new MockHandler(req =>
        {
            captured = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"content":[{"type":"text","text":"Структурированный ответ"}]}""", Encoding.UTF8, "application/json")
            });
        });

        var settings = new StubSettings
        {
            Provider = AiProviderType.Anthropic,
            ApiKey = "sk-ant-test-key",
            SelectedModel = "claude-sonnet-4-5",
            BaseUrl = "https://api.anthropic.com"
        };
        using var client = new HttpClient(handler);
        var service = new GeminiAiAnalysisService(settings, new StubSessionRepo(), client);

        var result = await service.StructureWorkoutNoteAsync("Хорошая тренировка, жим 90x5 тяжело, спал 6 часов");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal("Структурированный ответ", result.Content);
        Assert.Equal("https://api.anthropic.com/v1/messages", captured!.RequestUri!.ToString());
        Assert.True(captured.Headers.TryGetValues("x-api-key", out var keys));
        Assert.Equal("sk-ant-test-key", keys.First());
        Assert.True(captured.Headers.TryGetValues("anthropic-version", out var versions));
        Assert.Equal("2023-06-01", versions.First());
    }

    [Fact]
    public async Task StructureWorkoutNoteAsync_EmptyNote_ReturnsFailureWithoutHttpCall()
    {
        bool called = false;
        var handler = new MockHandler(_ =>
        {
            called = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var client = new HttpClient(handler);
        var service = new GeminiAiAnalysisService(new StubSettings(), new StubSessionRepo(), client);

        var result = await service.StructureWorkoutNoteAsync("   ");

        Assert.False(result.IsSuccess);
        Assert.False(called);
    }

    [Fact]
    public void BuildOverallProgressPrompt_IncludesGoalsMeasurementsRecordsAndProfile()
    {
        var summary = new AnalyticsSummary { TotalWorkouts = 20, TotalVolumeKg = 50000, WorkoutsPerWeek = 3.5 };
        var goals = new List<Goal> { new() { Title = "Жим 120", StartValue = 100, CurrentValue = 110, TargetValue = 120 } };
        var measurements = new List<BodyMeasurement> { new() { Date = new DateTime(2026, 12, 20), WeightKg = 82.4, WaistCm = 81 } };
        var records = new List<PersonalRecordItem> { new() { ExerciseName = "Жим лёжа", Weight = 110, Reps = 1, Type = RecordType.OneRepMax, AchievedAt = new DateTime(2026, 12, 18) } };
        var profile = new UserProfile { BirthDate = new DateTime(2000, 1, 1), HeightCm = 182 };

        var prompt = AiPromptBuilder.BuildOverallProgressPrompt(summary, goals, measurements, records, profile);

        Assert.Contains("Жим 120", prompt);
        Assert.Contains("82.4", prompt);
        Assert.Contains("Жим лёжа", prompt);
        Assert.Contains("182 см", prompt);
    }

    [Fact]
    public void ProviderModels_MatchLate2026Lineup()
    {
        Assert.Contains("claude-fable-5-2", AiProviderDefaults.GetDefaultModels(AiProviderType.Anthropic));
        Assert.Contains("claude-sonnet-5-6", AiProviderDefaults.GetDefaultModels(AiProviderType.Anthropic));
        Assert.Contains("gpt-6.3-astra", AiProviderDefaults.GetDefaultModels(AiProviderType.OpenAI));
        Assert.Contains("gpt-6-luna", AiProviderDefaults.GetDefaultModels(AiProviderType.OpenAI));
        Assert.Contains("deepseek-v4-pro", AiProviderDefaults.GetDefaultModels(AiProviderType.DeepSeek));
        Assert.Contains("deepseek-flash", AiProviderDefaults.GetDefaultModels(AiProviderType.DeepSeek));
        Assert.Contains("qwen4-max", AiProviderDefaults.GetDefaultModels(AiProviderType.Qwen));
        Assert.Contains("qwen3-coder-plus", AiProviderDefaults.GetDefaultModels(AiProviderType.Qwen));
        Assert.Contains("nvidia/nemotron-3-ultra:free", AiProviderDefaults.GetDefaultModels(AiProviderType.OpenRouter));
        Assert.Contains("qwen4:35b-a3b", AiProviderDefaults.GetDefaultModels(AiProviderType.Ollama));
    }

    [Fact]
    public async Task FetchAvailableModelsAsync_Ollama_UsesApiTagsEndpoint()
    {
        HttpRequestMessage? captured = null;
        var handler = new MockHandler(req =>
        {
            captured = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"models":[{"name":"qwen4:35b-a3b"},{"name":"gemma4:26b"}]}""", Encoding.UTF8, "application/json")
            });
        });

        using var client = new HttpClient(handler);
        var service = new GeminiAiAnalysisService(new StubSettings(), new StubSessionRepo(), client);

        var res = await service.FetchAvailableModelsAsync(AiProviderType.Ollama, "http://localhost:11434/v1");

        Assert.True(res.IsSuccess);
        Assert.Equal("http://localhost:11434/api/tags", captured!.RequestUri!.ToString());
        Assert.Equal(["qwen4:35b-a3b", "gemma4:26b"], res.Models);
    }

    [Fact]
    public async Task FetchAvailableModelsAsync_LmStudio_UsesOpenAiModelsEndpoint()
    {
        HttpRequestMessage? captured = null;
        var handler = new MockHandler(req =>
        {
            captured = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":[{"id":"gpt-oss:20b"},{"id":"deepseek-r1:14b"}]}""", Encoding.UTF8, "application/json")
            });
        });

        using var client = new HttpClient(handler);
        var service = new GeminiAiAnalysisService(new StubSettings(), new StubSessionRepo(), client);

        var res = await service.FetchAvailableModelsAsync(AiProviderType.LmStudio, "http://localhost:1234/v1");

        Assert.True(res.IsSuccess);
        Assert.Equal("http://localhost:1234/v1/models", captured!.RequestUri!.ToString());
        Assert.Equal(["gpt-oss:20b", "deepseek-r1:14b"], res.Models);
    }
}
