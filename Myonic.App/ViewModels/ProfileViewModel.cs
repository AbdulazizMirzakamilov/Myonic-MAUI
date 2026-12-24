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

public partial class ProfileViewModel : ObservableObject, IHasActiveWorkoutTracker
{
    private static readonly CultureInfo RussianCulture = new("ru-RU");
    private readonly IWorkoutSessionRepository _sessionRepo;
    private readonly IPersonalRecordRepository _prRepo;
    private readonly ITrainingProgramRepository _programRepo;
    private readonly IBodyMeasurementRepository? _bodyMeasurementRepo;
    private readonly IGoalRepository? _goalRepo;
    private readonly IUserProfileRepository? _userProfileRepo;
    private readonly AsyncExecutionGate _navigationGate = new();

    public IActiveWorkoutTracker ActiveWorkoutTracker { get; }

    public ProfileViewModel(
        IWorkoutSessionRepository sessionRepo,
        IPersonalRecordRepository prRepo,
        ITrainingProgramRepository programRepo,
        IBodyMeasurementRepository? bodyMeasurementRepo = null,
        IGoalRepository? goalRepo = null,
        Myonic.Services.IActiveWorkoutTracker? activeWorkoutTracker = null,
        IUserProfileRepository? userProfileRepo = null)
    {
        _sessionRepo = sessionRepo;
        _prRepo = prRepo;
        _programRepo = programRepo;
        _bodyMeasurementRepo = bodyMeasurementRepo;
        _goalRepo = goalRepo;
        _userProfileRepo = userProfileRepo;
        ActiveWorkoutTracker = activeWorkoutTracker ?? new Myonic.Services.ActiveWorkoutTracker(sessionRepo);
    }

    [ObservableProperty]
    private string _displayName = UserProfile.DefaultDisplayName;

    [ObservableProperty]
    private string _avatarInitial = "M";

    [ObservableProperty]
    private string _profileMetaText = "Локальный профиль • Нажмите, чтобы заполнить";

    [ObservableProperty]
    private int _completedWorkoutsCount;

    [ObservableProperty]
    private int _personalRecordsCount;

    [ObservableProperty]
    private int _programsCount;

    [ObservableProperty]
    private string _latestWeightText = "–";

    [ObservableProperty]
    private string? _weightDeltaText;

    [ObservableProperty]
    private bool _hasWeightData;

    [ObservableProperty]
    private string _weightDateText = "";

    // Goals summary properties
    [ObservableProperty]
    private int _activeGoalsCount;

    [ObservableProperty]
    private int _achievedGoalsCount;

    [ObservableProperty]
    private bool _hasActiveGoals;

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
            var programsCountTask = _programRepo.GetCountAsync();
            var latestMeasurementTask = _bodyMeasurementRepo?.GetLatestAsync() ?? Task.FromResult<BodyMeasurement?>(null);
            var trendStatsTask = _bodyMeasurementRepo?.GetWeightTrendStatsAsync(30) ?? Task.FromResult(new WeightTrendStats(0, 0, 0, 0, 0, 0));
            var allGoalsTask = _goalRepo?.GetAllGoalsAsync() ?? Task.FromResult<IReadOnlyList<Goal>>([]);
            var userProfileTask = _userProfileRepo?.GetAsync() ?? Task.FromResult(new UserProfile());

            await Task.WhenAll(
                completedCountTask,
                prsCountTask,
                programsCountTask,
                latestMeasurementTask,
                trendStatsTask,
                allGoalsTask,
                userProfileTask);

            CompletedWorkoutsCount = await completedCountTask;
            PersonalRecordsCount = await prsCountTask;
            ProgramsCount = await programsCountTask;

            var userProfile = await userProfileTask;
            var latestMeasurement = await latestMeasurementTask;
            DisplayName = userProfile.GetDisplayName();
            AvatarInitial = userProfile.GetInitial();

            var metaParts = new List<string>();
            var age = userProfile.GetAge();
            if (age.HasValue)
            {
                metaParts.Add(RussianPluralHelper.Years(age.Value));
            }
            if (userProfile.HeightCm.HasValue && userProfile.HeightCm.Value > 0)
            {
                metaParts.Add($"{userProfile.HeightCm.Value:0.#} см");
            }
            if (latestMeasurement != null && latestMeasurement.WeightKg > 0)
            {
                metaParts.Add($"{latestMeasurement.WeightKg:0.#} кг");
            }
            ProfileMetaText = metaParts.Count > 0
                ? string.Join(" • ", metaParts)
                : "Локальный профиль • Нажмите, чтобы заполнить";

            if (_bodyMeasurementRepo != null)
            {
                var latest = latestMeasurement;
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
            }

            if (_goalRepo != null)
            {
                var allGoals = await allGoalsTask;
                var activeGoals = allGoals
                    .Where(g => g.Status == GoalStatus.Active && !g.IsTargetMet)
                    .ToList();

                ActiveGoalsCount = activeGoals.Count;
                AchievedGoalsCount = allGoals.Count(g => g.Status == GoalStatus.Achieved || g.IsTargetMet);
                HasActiveGoals = activeGoals.Count > 0;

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
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProfileViewModel] LoadAsync error: {ex}");
            HasLoadError = true;
            LoadErrorMessage = ShellUiHelper.FormatLoadErrorMessage(ex, "Не удалось загрузить профиль.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public Task OpenEditProfileAsync() => ShellUiHelper.SafeGoToAsync(nameof(ProfileEditPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenGoalsAsync() => ShellUiHelper.SafeGoToAsync(nameof(GoalsPage), gate: _navigationGate);

    [RelayCommand]
    public Task QuickAddGoalAsync() => ShellUiHelper.SafeGoToAsync(nameof(GoalEditPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenBodyMeasurementsAsync() => ShellUiHelper.SafeGoToAsync(nameof(BodyMeasurementsPage), gate: _navigationGate);

    [RelayCommand]
    public Task QuickAddWeightAsync() => ShellUiHelper.SafeGoToAsync(nameof(BodyMeasurementEditPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenExercisesAsync() => ShellUiHelper.SafeGoToAsync(nameof(ExercisesPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenPersonalRecordsAsync() => ShellUiHelper.SafeGoToAsync(nameof(PersonalRecordsPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenWorkoutHistoryAsync() => ShellUiHelper.SafeGoToAsync(nameof(WorkoutHistoryPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenAnalyticsAsync() => ShellUiHelper.SafeGoToAsync(nameof(WorkoutHistoryPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenSettingsAsync() => ShellUiHelper.SafeGoToAsync(nameof(SettingsPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenProgramsAsync() => ShellUiHelper.SafeGoToAsync("//ProgramsPage", gate: _navigationGate);

    [RelayCommand]
    public Task OpenOneRepMaxAsync() => ShellUiHelper.SafeGoToAsync(nameof(OneRepMaxPage), gate: _navigationGate);

    [RelayCommand]
    public Task OpenAboutAsync()
    {
        return _navigationGate.TryRunAsync(() => ShellUiHelper.SafeDisplayAlertAsync(
            "О приложении Myonic",
            "Myonic – трекер силовых тренировок и прогрессии нагрузок.\n\n" +
            "• Версия: 1.0 (MVP)\n" +
            "• Платформа: .NET 10 MAUI\n" +
            "• База данных: SQLite-net\n" +
            "• Дизайн-система: Kinetic Obsidian\n" +
            "• RPE & личные рекорды\n\n" +
            "Разработано для максимальной производительности и чёткого прогресса."));
    }
}
