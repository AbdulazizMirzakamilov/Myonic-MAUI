using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Async;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Services;
using Myonic.Core.Time;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public sealed class ExerciseHistorySetDisplayItem
{
    public int SetNumber { get; init; }
    public string SummaryText { get; init; } = string.Empty;
    public string Est1RmText { get; init; } = string.Empty;
}

public sealed class ExerciseHistorySessionDisplayItem
{
    public int SessionId { get; init; }
    public string DateHeader { get; init; } = string.Empty;
    public string WorkoutTitle { get; init; } = string.Empty;
    public string SessionStatsText { get; init; } = string.Empty;
    public List<ExerciseHistorySetDisplayItem> Sets { get; init; } = [];
}

public partial class ExerciseDetailViewModel : ObservableObject, IQueryAttributable, IDisposable
{
    private const int SessionsPageSize = 15;
    private readonly IWorkoutSessionRepository _sessionRepo;
    private readonly IPersonalRecordRepository _prRepo;
    private readonly IAiAnalysisService _aiAnalysisService;
    private readonly IAiSettingsService _aiSettingsService;
    private readonly IExerciseRepository _exerciseRepo;
    private readonly AsyncExecutionGate _navigationGate = new();
    private static readonly CultureInfo RussianCulture = new("ru-RU");
    private IReadOnlyList<ExerciseHistoryItem> _allHistorySessions = [];
    private int _loadedSessionsCount;
    private bool _isModifyingRecord;
    private CancellationTokenSource? _aiCts;
    private bool _isDisposed;

    public ExerciseDetailViewModel(
        IWorkoutSessionRepository sessionRepo,
        IPersonalRecordRepository prRepo,
        IAiAnalysisService aiAnalysisService,
        IAiSettingsService aiSettingsService,
        IExerciseRepository exerciseRepo)
    {
        _sessionRepo = sessionRepo;
        _prRepo = prRepo;
        _aiAnalysisService = aiAnalysisService;
        _aiSettingsService = aiSettingsService;
        _exerciseRepo = exerciseRepo;
    }

    [ObservableProperty]
    private int _exerciseId;

    [ObservableProperty]
    private string _exerciseName = string.Empty;

    [ObservableProperty]
    private string _exerciseTypeText = string.Empty;

    [ObservableProperty]
    private string _exerciseMuscleGroupText = string.Empty;

    [ObservableProperty]
    private bool _hasMuscleGroup;

    [ObservableProperty]
    private string? _secondaryMuscleGroupText;

    [ObservableProperty]
    private bool _hasSecondaryMuscleGroup;

    [ObservableProperty]
    private string? _description;

    [ObservableProperty]
    private bool _hasDescription;

    [ObservableProperty]
    private string _allTimeMaxWeightText = "–";

    [ObservableProperty]
    private string _allTimeBest1RmText = "–";

    [ObservableProperty]
    private string _totalSessionsText = "0";

    [ObservableProperty]
    private string _totalSetsText = "0";

    [ObservableProperty]
    private bool _hasHistory;

    [ObservableProperty]
    private bool _hasNoHistory = true;

    [ObservableProperty]
    private bool _hasPersonalRecords;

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

    public ObservableCollection<ExerciseHistorySessionDisplayItem> Sessions { get; } = [];
    public ObservableCollection<PersonalRecordItem> Records { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var val) && int.TryParse(val?.ToString(), out var id))
        {
            ExerciseId = id;
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (ExerciseId <= 0 || IsLoading) return;

        IsLoading = true;
        HasLoadError = false;
        LoadErrorMessage = string.Empty;
        try
        {
            var summaryTask = _sessionRepo.GetExerciseHistoryAsync(ExerciseId);
            var exerciseTask = _exerciseRepo.GetByIdAsync(ExerciseId);
            var recordsTask = _prRepo.GetByExerciseAsync(ExerciseId);

            await Task.WhenAll(summaryTask, exerciseTask, recordsTask);

            var summary = await summaryTask;
            var exercise = await exerciseTask;
            var records = await recordsTask;

            ExerciseName = summary.ExerciseName;
            ExerciseTypeText = summary.ExerciseType.ToDisplayText();
            Description = summary.Description;
            HasDescription = !string.IsNullOrWhiteSpace(summary.Description);

            if (exercise != null)
            {
                ExerciseMuscleGroupText = exercise.MuscleGroup != MuscleGroup.None
                    ? exercise.MuscleGroup.ToDisplayText()
                    : string.Empty;
                HasMuscleGroup = exercise.MuscleGroup != MuscleGroup.None;
                SecondaryMuscleGroupText = exercise.SecondaryMuscleGroup?.ToDisplayText();
                HasSecondaryMuscleGroup = exercise.SecondaryMuscleGroup.HasValue;
            }
            else
            {
                ExerciseMuscleGroupText = string.Empty;
                HasMuscleGroup = false;
                SecondaryMuscleGroupText = null;
                HasSecondaryMuscleGroup = false;
            }

            AllTimeMaxWeightText = summary.AllTimeMaxWeight > 0 ? $"{summary.AllTimeMaxWeight} кг" : "–";
            AllTimeBest1RmText = summary.AllTimeBest1Rm > 0 ? $"{summary.AllTimeBest1Rm} кг" : "–";
            TotalSessionsText = summary.TotalSessionsCount.ToString();
            TotalSetsText = summary.TotalSetsCount.ToString();
            HasHistory = summary.Sessions.Count > 0;
            HasNoHistory = !HasHistory;

            _allHistorySessions = summary.Sessions;
            _loadedSessionsCount = 0;
            Sessions.Clear();
            LoadMoreSessions();

            Records.Clear();
            foreach (var r in records)
            {
                Records.Add(r);
            }
            HasPersonalRecords = Records.Count > 0;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ExerciseDetailViewModel] LoadAsync error: {ex}");
            HasLoadError = true;
            LoadErrorMessage = ShellUiHelper.FormatLoadErrorMessage(ex, "Не удалось загрузить историю упражнения.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public void LoadMoreSessions()
    {
        if (_loadedSessionsCount >= _allHistorySessions.Count) return;

        int end = Math.Min(_loadedSessionsCount + SessionsPageSize, _allHistorySessions.Count);
        for (int i = _loadedSessionsCount; i < end; i++)
        {
            var s = _allHistorySessions[i];
            var setItems = new List<ExerciseHistorySetDisplayItem>(s.Sets.Count);
            foreach (var set in s.Sets)
            {
                var rpeText = set.Rpe.HasValue ? $" @ RPE {set.Rpe.Value:0.#}" : string.Empty;
                var est1RmText = set.Estimated1Rm > 0 ? $"1ПМ ~ {set.Estimated1Rm} кг" : string.Empty;

                setItems.Add(new ExerciseHistorySetDisplayItem
                {
                    SetNumber = set.SetNumber,
                    SummaryText = $"{set.Weight} кг × {set.Reps}{rpeText}",
                    Est1RmText = est1RmText
                });
            }

            var statsText = s.TotalVolume > 0
                ? $"Макс: {s.MaxWeight} кг  •  Объём: {s.TotalVolume:N0} кг"
                : $"Макс: {s.MaxWeight} кг";

            Sessions.Add(new ExerciseHistorySessionDisplayItem
            {
                SessionId = s.SessionId,
                DateHeader = DateTimeNormalization.ToLocalDisplayTime(s.Date).ToString("d MMMM yyyy, dddd", RussianCulture),
                WorkoutTitle = s.WorkoutTitle,
                SessionStatsText = statsText,
                Sets = setItems
            });
        }
        _loadedSessionsCount = end;
    }

    [RelayCommand]
    public async Task AddRecordAsync()
    {
        if (ExerciseId <= 0 || _isModifyingRecord) return;
        _isModifyingRecord = true;
        try
        {
            if (await PersonalRecordPromptHelper.PromptAndAddRecordAsync(_prRepo, ExerciseId, ExerciseName))
            {
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ExerciseDetailViewModel] AddRecordAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось сохранить рекорд: {ex.Message}");
        }
        finally
        {
            _isModifyingRecord = false;
        }
    }

    [RelayCommand]
    public async Task DeleteRecordAsync(PersonalRecordItem record)
    {
        if (record == null || _isModifyingRecord) return;
        _isModifyingRecord = true;
        try
        {
            if (await PersonalRecordPromptHelper.ConfirmAndDeleteRecordAsync(_prRepo, record))
            {
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ExerciseDetailViewModel] DeleteRecordAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось удалить рекорд: {ex.Message}");
        }
        finally
        {
            _isModifyingRecord = false;
        }
    }

    [RelayCommand]
    public Task EditExerciseAsync()
    {
        if (ExerciseId <= 0) return Task.CompletedTask;
        return ShellUiHelper.SafeGoToAsync(
            $"{nameof(ExerciseEditPage)}?id={ExerciseId}",
            gate: _navigationGate,
            context: "ExerciseDetailViewModel.EditExercise");
    }

    [RelayCommand]
    public Task OpenAiSettingsAsync() =>
        ShellUiHelper.SafeGoToAsync(nameof(SettingsPage), gate: _navigationGate, context: "ExerciseDetailViewModel.OpenAiSettings");

    [RelayCommand]
    public async Task AnalyzeProgressWithAiAsync()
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

        if (ExerciseId <= 0)
        {
            HasAiError = true;
            AiErrorMessage = "Упражнение ещё не загружено.";
            return;
        }

        if (Sessions.Count == 0)
        {
            HasAiError = true;
            AiErrorMessage = "Для расчёта динамики выполните хотя бы одну тренировку с этим упражнением.";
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
            var result = await _aiAnalysisService.AnalyzeExerciseProgressAsync(ExerciseId, 90, cts.Token);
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
                AiErrorMessage = result.ErrorMessage ?? "Не удалось сформировать аналитическую сводку.";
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
