using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Analysis;
using Myonic.Core.Async;
using Myonic.Core.Repositories;
using Myonic.Core.Services;
using Myonic.Core.Time;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public sealed class SessionSetDisplayItem
{
    public int SetNumber { get; init; }
    public string SummaryText { get; init; } = string.Empty;
    public string? Comment { get; init; }
}

public sealed class ExercisePlanFactDisplayItem
{
    public int ExerciseId { get; init; }
    public string ExerciseName { get; init; } = string.Empty;
    public bool HasPlan { get; init; }
    public string PlanText { get; init; } = string.Empty;
    public string SetsComparisonText { get; init; } = string.Empty;
    public string RepsComparisonText { get; init; } = string.Empty;
    public string WeightComparisonText { get; init; } = string.Empty;
    public string VolumeComparisonText { get; init; } = string.Empty;
    public string? RpeComparisonText { get; init; }
    public bool HasRpeComparison => !string.IsNullOrEmpty(RpeComparisonText);
    public string StatusBadgeText { get; init; } = string.Empty;
    public string ComplianceColorHex { get; init; } = "#27AE80";
    public List<SessionSetDisplayItem> Sets { get; init; } = [];
}

public partial class WorkoutSessionDetailViewModel : ObservableObject, IQueryAttributable, IDisposable
{
    private readonly IWorkoutSessionRepository _sessionRepo;
    private readonly IAiAnalysisService _aiAnalysisService;
    private readonly IAiSettingsService _aiSettingsService;
    private readonly AsyncExecutionGate _navigationGate = new();
    private static readonly CultureInfo RussianCulture = new("ru-RU");
    private CancellationTokenSource? _aiCts;
    private bool _isDisposed;

    public WorkoutSessionDetailViewModel(
        IWorkoutSessionRepository sessionRepo,
        IAiAnalysisService aiAnalysisService,
        IAiSettingsService aiSettingsService)
    {
        _sessionRepo = sessionRepo;
        _aiAnalysisService = aiAnalysisService;
        _aiSettingsService = aiSettingsService;
    }

    [ObservableProperty]
    private int _sessionId;

    [ObservableProperty]
    private string _title = "Детали тренировки";

    [ObservableProperty]
    private string _dateFormatted = string.Empty;

    [ObservableProperty]
    private string _durationText = string.Empty;

    [ObservableProperty]
    private string? _comment;

    [ObservableProperty]
    private bool _hasComment;

    [ObservableProperty]
    private bool _hasPlan;

    [ObservableProperty]
    private string _overallStatusText = string.Empty;

    [ObservableProperty]
    private string _overallColorHex = "#27AE80";

    [ObservableProperty]
    private int _overallCompliancePercent = 100;

    [ObservableProperty]
    private double _complianceProgress = 1.0;

    [ObservableProperty]
    private string _totalSetsText = string.Empty;

    [ObservableProperty]
    private string _totalVolumeText = string.Empty;

    [ObservableProperty]
    private string _totalRepsText = string.Empty;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasLoadError;

    [ObservableProperty]
    private string _loadErrorMessage = string.Empty;

    [ObservableProperty]
    private bool _isAiAnalyzing;

    [ObservableProperty]
    private bool _hasAiAnalysis;

    [ObservableProperty]
    private bool _hasAiError;

    [ObservableProperty]
    private bool _isAiConfigured = true;

    [ObservableProperty]
    private string _aiAnalysisContent = string.Empty;

    [ObservableProperty]
    private string _aiModelUsed = string.Empty;

    [ObservableProperty]
    private string? _aiErrorMessage;

    public ObservableCollection<ExercisePlanFactDisplayItem> Exercises { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("sessionId", out var val) && int.TryParse(val?.ToString(), out var sId) && sId > 0)
        {
            SessionId = sId;
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (SessionId <= 0 || IsLoading) return;

        IsLoading = true;
        HasLoadError = false;
        LoadErrorMessage = string.Empty;
        try
        {
            var detail = await _sessionRepo.GetSessionDetailAsync(SessionId);
            if (detail == null) return;

            Title = string.IsNullOrWhiteSpace(detail.Title) ? "Тренировка" : detail.Title;
            var startedUtc = DateTimeNormalization.NormalizeStorageToUtc(detail.StartedAt);
            DateFormatted = DateTimeNormalization.ToLocalDisplayTime(startedUtc).ToString("d MMMM yyyy, dddd (HH:mm)", RussianCulture);

            if (detail.FinishedAt.HasValue)
            {
                var finishedUtc = DateTimeNormalization.NormalizeStorageToUtc(detail.FinishedAt.Value);
                var duration = finishedUtc - startedUtc;
                DurationText = duration.TotalHours >= 1
                    ? $"{(int)duration.TotalHours} ч {duration.Minutes} мин"
                    : $"{duration.Minutes} мин";
            }
            else
            {
                DurationText = "В процессе";
            }

            Comment = detail.Comment;
            HasComment = !string.IsNullOrWhiteSpace(detail.Comment);

            var summary = PlanFactAnalyzer.Analyze(detail);

            HasPlan = summary.HasPlan;
            OverallStatusText = summary.OverallStatusText;
            OverallColorHex = summary.OverallColorHex;
            OverallCompliancePercent = summary.OverallCompliancePercent;
            ComplianceProgress = Math.Clamp(summary.OverallCompliancePercent / 100.0, 0.0, 1.0);

            if (summary.HasPlan)
            {
                TotalSetsText = $"{summary.TotalActualSets} из {summary.TotalPlannedSets}";
                TotalRepsText = $"{summary.TotalActualReps} из {summary.TotalPlannedReps}";
                TotalVolumeText = summary.TotalPlannedVolume > 0
                    ? $"{summary.TotalActualVolume:N0} из {summary.TotalPlannedVolume:N0} кг"
                    : $"{summary.TotalActualVolume:N0} кг";
            }
            else
            {
                TotalSetsText = summary.TotalActualSets.ToString();
                TotalRepsText = summary.TotalActualReps.ToString();
                TotalVolumeText = $"{summary.TotalActualVolume:N0} кг";
            }

            Exercises.Clear();
            foreach (var an in summary.Exercises)
            {
                var sessionEx = detail.Exercises.FirstOrDefault(e => e.WorkoutExerciseId == an.WorkoutExerciseId)
                    ?? detail.Exercises.FirstOrDefault(e => e.ExerciseId == an.ExerciseId);
                var setsList = new List<SessionSetDisplayItem>();
                if (sessionEx != null)
                {
                    foreach (var s in sessionEx.Sets)
                    {
                        var rpeText = s.Rpe.HasValue ? $" @ RPE {s.Rpe.Value:0.#}" : string.Empty;
                        setsList.Add(new SessionSetDisplayItem
                        {
                            SetNumber = s.SetNumber,
                            SummaryText = $"{s.Weight} кг × {s.Reps}{rpeText}",
                            Comment = s.Comment
                        });
                    }
                }

                string setsComparison = an.HasPlan
                    ? $"{an.ActualSets} / {an.PlannedSets} сетов"
                    : $"{an.ActualSets} сетов";

                string repsComparison = an.HasPlan
                    ? $"{an.ActualRepsTotal} / {an.PlannedRepsTotal} повт."
                    : $"{an.ActualRepsTotal} повт.";

                string weightComparison = an.PlannedWeight.HasValue
                    ? $"ср. {an.ActualAvgWeight} кг (план {an.PlannedWeight.Value} кг)"
                    : $"макс. {an.ActualMaxWeight} кг";

                string volumeComparison = an.PlannedVolume.HasValue
                    ? $"{an.ActualVolume:N0} / {an.PlannedVolume.Value:N0} кг"
                    : $"{an.ActualVolume:N0} кг";

                string? rpeComparison = null;
                if (an.PlannedRpe.HasValue || an.ActualAvgRpe.HasValue)
                {
                    var planPart = an.PlannedRpe.HasValue ? $"план {an.PlannedRpe.Value:0.#}" : "без плана";
                    var factPart = an.ActualAvgRpe.HasValue ? $"ср. {an.ActualAvgRpe.Value:0.#}" : "–";
                    rpeComparison = $"RPE: {factPart} ({planPart})";
                }

                Exercises.Add(new ExercisePlanFactDisplayItem
                {
                    ExerciseId = an.ExerciseId,
                    ExerciseName = an.ExerciseName,
                    HasPlan = an.HasPlan,
                    PlanText = an.PlanText,
                    SetsComparisonText = setsComparison,
                    RepsComparisonText = repsComparison,
                    WeightComparisonText = weightComparison,
                    VolumeComparisonText = volumeComparison,
                    RpeComparisonText = rpeComparison,
                    StatusBadgeText = an.StatusBadgeText,
                    ComplianceColorHex = an.ComplianceColorHex,
                    Sets = setsList
                });
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WorkoutSessionDetailViewModel] LoadAsync error: {ex}");
            HasLoadError = true;
            LoadErrorMessage = ShellUiHelper.FormatLoadErrorMessage(ex, "Не удалось загрузить детали тренировки.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public Task OpenAiSettingsAsync() =>
        ShellUiHelper.SafeGoToAsync(nameof(SettingsPage), gate: _navigationGate, context: "WorkoutSessionDetailViewModel.OpenAiSettings");

    [RelayCommand]
    public async Task AnalyzeWorkoutWithAiAsync()
    {
        if (_isDisposed || IsAiAnalyzing) return;

        HasAiError = false;
        AiErrorMessage = null;

        if (!await _aiSettingsService.IsConfiguredAsync())
        {
            IsAiConfigured = false;
            HasAiError = true;
            AiErrorMessage = "API-ключ не настроен. Нажмите кнопку ниже, чтобы перейти в Настройки и ввести ключ.";
            return;
        }

        IsAiConfigured = true;
        if (SessionId <= 0)
        {
            HasAiError = true;
            AiErrorMessage = "Данные тренировки ещё не загружены.";
            return;
        }

        IsAiAnalyzing = true;
        HasAiAnalysis = false;

        var cts = new CancellationTokenSource();
        var oldCts = Interlocked.Exchange(ref _aiCts, cts);
        if (oldCts != null)
        {
            try { oldCts.Cancel(); } catch (ObjectDisposedException) { }
            oldCts.Dispose();
        }

        try
        {
            var result = await _aiAnalysisService.AnalyzeWorkoutSessionAsync(SessionId, cts.Token);
            if (_isDisposed || cts.IsCancellationRequested) return;

            if (result.IsSuccess)
            {
                AiAnalysisContent = result.Content ?? string.Empty;
                AiModelUsed = result.ModelUsed;
                HasAiAnalysis = true;
                HasAiError = false;
            }
            else
            {
                HasAiError = true;
                AiErrorMessage = result.ErrorMessage ?? "Не удалось сформировать сводку.";
            }
        }
        catch (OperationCanceledException)
        {
            // Navigation away cancelled the in-flight request cleanly.
        }
        catch (Exception ex)
        {
            if (!_isDisposed)
            {
                HasAiError = true;
                AiErrorMessage = $"Ошибка формирования сводки: {ex.Message}";
            }
        }
        finally
        {
            if (ReferenceEquals(_aiCts, cts))
            {
                Interlocked.CompareExchange(ref _aiCts, null, cts);
            }
            cts.Dispose();
            IsAiAnalyzing = false;
        }
    }

    public void CancelPendingAiAnalysis()
    {
        var cts = Interlocked.Exchange(ref _aiCts, null);
        if (cts != null)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        CancelPendingAiAnalysis();
    }
}
