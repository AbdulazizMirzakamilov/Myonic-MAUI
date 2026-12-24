using Myonic.Core.Models;

namespace Myonic.Core.Services;

public interface IAiAnalysisService
{
    Task<AiConnectionTestResult> TestConnectionAsync(
        AiProviderType provider,
        string apiKey,
        string modelName,
        string? baseUrl = null,
        CancellationToken cancellationToken = default);

    Task<AiConnectionTestResult> TestConnectionAsync(
        string apiKey,
        string modelName,
        CancellationToken cancellationToken = default);

    Task<AiAnalysisResult> AnalyzeWorkoutSessionAsync(int sessionId, CancellationToken cancellationToken = default);

    Task<AiAnalysisResult> AnalyzeExerciseProgressAsync(int exerciseId, int days = 90, CancellationToken cancellationToken = default);

    Task<AiAnalysisResult> AnalyzePeriodAsync(AnalyticsPeriod period = AnalyticsPeriod.Days30, CancellationToken cancellationToken = default);

    Task<AiAnalysisResult> AnalyzeOverallProgressAsync(CancellationToken cancellationToken = default);

    Task<AiAnalysisResult> StructureWorkoutNoteAsync(string rawNote, CancellationToken cancellationToken = default);

    Task<AiModelsFetchResult> FetchAvailableModelsAsync(
        AiProviderType provider,
        string? baseUrl = null,
        string? apiKey = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new AiModelsFetchResult(true, AiProviderDefaults.GetDefaultModels(provider)));
}
