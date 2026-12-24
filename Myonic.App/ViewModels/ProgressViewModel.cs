using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Async;
using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public partial class ProgressViewModel : ObservableObject, IHasActiveWorkoutTracker
{
    private static readonly CultureInfo RussianCulture = new("ru-RU");
    private readonly IWorkoutSessionRepository _sessionRepo;
    private readonly IPersonalRecordRepository _prRepo;
    private readonly IBodyMeasurementRepository _bodyMeasurementRepo;
    private readonly IGoalRepository _goalRepo;
    private readonly AsyncExecutionGate _navigationGate = new();

    public IActiveWorkoutTracker ActiveWorkoutTracker { get; }

    public ProgressViewModel(
        IWorkoutSessionRepository sessionRepo,
        IPersonalRecordRepository prRepo,
        IBodyMeasurementRepository bodyMeasurementRepo,
        IGoalRepository goalRepo,
        IActiveWorkoutTracker? activeWorkoutTracker = null)
    {
        _sessionRepo = sessionRepo;
        _prRepo = prRepo;
        _bodyMeasurementRepo = bodyMeasurementRepo;
        _goalRepo = goalRepo;
        ActiveWorkoutTracker = activeWorkoutTracker ?? new ActiveWorkoutTracker(sessionRepo);
    }

    [ObservableProperty]
    private int _completedWorkoutsCount;

    [ObservableProperty]
    private int _personalRecordsCount;

    [ObservableProperty]
    private int _activeGoalsCount;

    [ObservableProperty]
    private string _workoutsBadgeText = "0 трен. ›";

    [ObservableProperty]
    private string _recordsBadgeText = "0 PR ›";

    [ObservableProperty]
    private string _goalsLinkText = "Все цели ›";

    [ObservableProperty]
    private string _latestWeightText = "–";

    [ObservableProperty]
    private string? _weightDeltaText;

    [ObservableProperty]
    private bool _hasWeightData;

    [ObservableProperty]
    private string _weightDateText = "";

    [ObservableProperty]
    private bool _hasTopGoal;

    [ObservableProperty]
    private bool _hasNoTopGoal = true;

    [ObservableProperty]
    private string _topGoalTitle = "";

    [ObservableProperty]
    private string _topGoalProgressText = "";

    [ObservableProperty]
    private double _topGoalFraction;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasLoadError;

    [ObservableProperty]
    private string _loadErrorMessage = string.Empty;

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        HasLoadError = false;
        LoadErrorMessage = string.Empty;
        try
        {
            await ActiveWorkoutTracker.RefreshAsync();
            var completedCountTask = _sessionRepo.GetCompletedSessionsCountAsync();
            var prsCountTask = _prRepo.GetCountAsync();
            var latestMeasurementTask = _bodyMeasurementRepo.GetLatestAsync();
            var trendStatsTask = _bodyMeasurementRepo.GetWeightTrendStatsAsync(30);
            var allGoalsTask = _goalRepo.GetAllGoalsAsync();

            await Task.WhenAll(completedCountTask, prsCountTask, latestMeasurementTask, trendStatsTask, allGoalsTask);

            CompletedWorkoutsCount = await completedCountTask;
            PersonalRecordsCount = await prsCountTask;
            WorkoutsBadgeText = $"{CompletedWorkoutsCount} трен. ›";
            RecordsBadgeText = $"{PersonalRecordsCount} PR ›";

            var latest = await latestMeasurementTask;
            if (latest != null && latest.WeightKg > 0)
            {
                HasWeightData = true;
                LatestWeightText = $"{latest.WeightKg:F1} кг";
                WeightDateText = latest.Date.ToString("d MMMM", RussianCulture);

                var trend = await trendStatsTask;
                WeightDeltaText = SummaryFormatHelper.FormatWeightDeltaDays(trend.DeltaKg, trend.MeasurementsCount, 30);
            }
            else
            {
                HasWeightData = false;
                LatestWeightText = "–";
                WeightDeltaText = null;
                WeightDateText = "";
            }

            var allGoals = await allGoalsTask;
            var activeGoals = allGoals
                .Where(g => g.Status == GoalStatus.Active && !g.IsTargetMet)
                .ToList();

            ActiveGoalsCount = activeGoals.Count;
            GoalsLinkText = activeGoals.Count > 0
                ? $"Все цели ({activeGoals.Count}) ›"
                : "Все цели ›";

            if (activeGoals.Count > 0)
            {
                var top = activeGoals[0];
                HasTopGoal = true;
                HasNoTopGoal = false;
                TopGoalTitle = top.Title;
                TopGoalFraction = top.ProgressFraction;
                TopGoalProgressText = SummaryFormatHelper.FormatGoalProgressSummary(top);
            }
            else
            {
                HasTopGoal = false;
                HasNoTopGoal = true;
                TopGoalTitle = "";
                TopGoalProgressText = "";
                TopGoalFraction = 0;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgressViewModel] LoadAsync error: {ex}");
            HasLoadError = true;
            LoadErrorMessage = ShellUiHelper.FormatLoadErrorMessage(ex, "Не удалось загрузить аналитику прогресса.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public Task OpenWorkoutHistoryAsync() => ShellUiHelper.SafeGoToAsync(nameof(WorkoutHistoryPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenPersonalRecordsAsync() => ShellUiHelper.SafeGoToAsync(nameof(PersonalRecordsPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenBodyMeasurementsAsync() => ShellUiHelper.SafeGoToAsync(nameof(BodyMeasurementsPage), gate: _navigationGate);

    [RelayCommand]
    public Task QuickAddWeightAsync() => ShellUiHelper.SafeGoToAsync(nameof(BodyMeasurementEditPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenGoalsAsync() => ShellUiHelper.SafeGoToAsync(nameof(GoalsPage), gate: _navigationGate);

    [RelayCommand]
    public Task QuickAddGoalAsync() => ShellUiHelper.SafeGoToAsync(nameof(GoalEditPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenAiInsightsAsync() => ShellUiHelper.SafeGoToAsync(nameof(AiInsightsPage), gate: _navigationGate);
}
