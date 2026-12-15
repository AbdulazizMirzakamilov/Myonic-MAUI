using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Async;
using Myonic.Core.Formatting;
using Myonic.Core.Repositories;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public sealed class ProgramScheduleDayItem
{
    public string ShortName { get; init; } = string.Empty;
    public bool HasWorkout { get; init; }
}

public sealed class WorkoutDayCardItem
{
    public int Id { get; init; }
    public int Order { get; init; }
    public string Name { get; init; } = string.Empty;
    public string DayBadgeText { get; init; } = string.Empty;
    public bool HasAssignedDay { get; init; }
    public string ScheduleSubtitle { get; init; } = string.Empty;
    public IReadOnlyList<ProgramWorkoutExercisePreview> PreviewExercises { get; init; } = [];
    public bool HasExercises => PreviewExercises.Count > 0;
    public bool HasNoExercises => !HasExercises;
    public bool HasMoreExercises { get; init; }
    public string MoreExercisesText { get; init; } = string.Empty;
}

public sealed class ProgramCardItem
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public string StatsText { get; init; } = string.Empty;
    public string ScheduleSummaryText { get; init; } = string.Empty;
    public ProgramScheduleDayItem WeekDay0 { get; init; } = new() { ShortName = "Пн" };
    public ProgramScheduleDayItem WeekDay1 { get; init; } = new() { ShortName = "Вт" };
    public ProgramScheduleDayItem WeekDay2 { get; init; } = new() { ShortName = "Ср" };
    public ProgramScheduleDayItem WeekDay3 { get; init; } = new() { ShortName = "Чт" };
    public ProgramScheduleDayItem WeekDay4 { get; init; } = new() { ShortName = "Пт" };
    public ProgramScheduleDayItem WeekDay5 { get; init; } = new() { ShortName = "Сб" };
    public ProgramScheduleDayItem WeekDay6 { get; init; } = new() { ShortName = "Вс" };
    public IReadOnlyList<WorkoutDayCardItem> Workouts { get; init; } = [];
    public bool HasWorkouts => Workouts.Count > 0;
    public bool HasNoWorkouts => !HasWorkouts;
}

public partial class ProgramsViewModel : ObservableObject, IHasActiveWorkoutTracker
{
    internal const string SelectedProgramPrefKey = "selected_training_program_id";
    private const int MaxPreviewExercises = 4;

    private readonly ITrainingProgramRepository _repository;
    private readonly IWorkoutSessionRepository _sessionRepository;
    private readonly IExerciseRepository? _exerciseRepository;
    private readonly AsyncExecutionGate _navigationGate = new();
    private bool _isStartingWorkout;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasLoadError;

    [ObservableProperty]
    private string _loadErrorMessage = string.Empty;

    [ObservableProperty]
    private bool _hasPrograms;

    [ObservableProperty]
    private bool _hasNoPrograms = true;

    [ObservableProperty]
    private string _exercisesCountText = "Открыть ›";

    public IActiveWorkoutTracker ActiveWorkoutTracker { get; }

    public ProgramsViewModel(
        ITrainingProgramRepository repository,
        IWorkoutSessionRepository sessionRepository,
        IActiveWorkoutTracker? activeWorkoutTracker = null,
        IExerciseRepository? exerciseRepository = null)
    {
        _repository = repository;
        _sessionRepository = sessionRepository;
        _exerciseRepository = exerciseRepository;
        ActiveWorkoutTracker = activeWorkoutTracker ?? new ActiveWorkoutTracker(sessionRepository);
    }

    public ObservableCollection<ProgramCardItem> Programs { get; } = [];

    [RelayCommand]
    private async Task LoadAsync()
    {
        IsLoading = true;
        HasLoadError = false;
        LoadErrorMessage = string.Empty;
        try
        {
            await ActiveWorkoutTracker.RefreshAsync();

            var overviewsTask = _repository.GetAllProgramOverviewsAsync();
            var exercisesTask = _exerciseRepository != null
                ? _exerciseRepository.GetAllAsync()
                : Task.FromResult<IReadOnlyList<Myonic.Core.Models.Exercise>>([]);

            await Task.WhenAll(overviewsTask, exercisesTask);

            var overviews = await overviewsTask;
            var exercises = await exercisesTask;

            ExercisesCountText = _exerciseRepository != null
                ? $"{exercises.Count} упр. ›"
                : "Открыть ›";

            Programs.Clear();
            foreach (var overview in overviews)
            {
                Programs.Add(BuildProgramCard(overview));
            }

            HasPrograms = Programs.Count > 0;
            HasNoPrograms = !HasPrograms;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramsViewModel] LoadAsync error: {ex}");
            HasLoadError = true;
            LoadErrorMessage = ShellUiHelper.FormatLoadErrorMessage(ex, "Не удалось загрузить программы.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private Task OpenExercisesAsync() =>
        ShellUiHelper.SafeGoToAsync(nameof(ExercisesPage), gate: _navigationGate, context: "ProgramsViewModel.OpenExercises");

    private static ProgramCardItem BuildProgramCard(ProgramDetailOverview overview)
    {
        var description = string.IsNullOrWhiteSpace(overview.Description)
            ? null
            : overview.Description.Trim();

        var statsText = overview.Workouts.Count > 0
            ? $"{RussianPluralHelper.Workouts(overview.Workouts.Count)} · {RussianPluralHelper.Exercises(overview.TotalExercises)} · {RussianPluralHelper.Sets(overview.TotalSets)}"
            : "Тренировочных дней пока нет";

        var scheduledDays = overview.Workouts
            .Where(w => w.DefaultDayOfWeek.HasValue)
            .Select(w => w.DefaultDayOfWeek!.Value)
            .ToHashSet();

        var scheduleSummary = scheduledDays.Count > 0
            ? $"Дни по расписанию: {string.Join(", ", WeekdayHelper.OrderedWeekDays.Where(scheduledDays.Contains).Select(d => WeekdayHelper.ToShortText(d)))}"
            : "Гибкий график — дни недели не назначены";

        var workoutCards = new List<WorkoutDayCardItem>(overview.Workouts.Count);
        foreach (var w in overview.Workouts)
        {
            var hasDay = w.DefaultDayOfWeek.HasValue;
            var dayBadge = hasDay
                ? WeekdayHelper.ToShortText(w.DefaultDayOfWeek)
                : $"День {w.Order}";

            var scheduleText = WeekdayHelper.ToSchedulePhrase(w.DefaultDayOfWeek);
            var volumeText = w.ExerciseCount > 0
                ? $"{RussianPluralHelper.Exercises(w.ExerciseCount)} · {RussianPluralHelper.Sets(w.TotalSets)}"
                : "Пока без упражнений";

            var preview = w.Exercises.Take(MaxPreviewExercises).ToList();
            var remaining = w.Exercises.Count - preview.Count;

            workoutCards.Add(new WorkoutDayCardItem
            {
                Id = w.Id,
                Order = w.Order,
                Name = w.Name,
                DayBadgeText = dayBadge,
                HasAssignedDay = hasDay,
                ScheduleSubtitle = $"{scheduleText} · {volumeText}",
                PreviewExercises = preview,
                HasMoreExercises = remaining > 0,
                MoreExercisesText = remaining > 0
                    ? $"И ещё {RussianPluralHelper.Exercises(remaining)}"
                    : string.Empty
            });
        }

        return new ProgramCardItem
        {
            Id = overview.Id,
            Name = overview.Name,
            Description = description,
            StatsText = statsText,
            ScheduleSummaryText = scheduleSummary,
            WeekDay0 = new ProgramScheduleDayItem { ShortName = "Пн", HasWorkout = scheduledDays.Contains(DayOfWeek.Monday) },
            WeekDay1 = new ProgramScheduleDayItem { ShortName = "Вт", HasWorkout = scheduledDays.Contains(DayOfWeek.Tuesday) },
            WeekDay2 = new ProgramScheduleDayItem { ShortName = "Ср", HasWorkout = scheduledDays.Contains(DayOfWeek.Wednesday) },
            WeekDay3 = new ProgramScheduleDayItem { ShortName = "Чт", HasWorkout = scheduledDays.Contains(DayOfWeek.Thursday) },
            WeekDay4 = new ProgramScheduleDayItem { ShortName = "Пт", HasWorkout = scheduledDays.Contains(DayOfWeek.Friday) },
            WeekDay5 = new ProgramScheduleDayItem { ShortName = "Сб", HasWorkout = scheduledDays.Contains(DayOfWeek.Saturday) },
            WeekDay6 = new ProgramScheduleDayItem { ShortName = "Вс", HasWorkout = scheduledDays.Contains(DayOfWeek.Sunday) },
            Workouts = workoutCards
        };
    }

    [RelayCommand]
    private Task AddAsync() =>
        ShellUiHelper.SafeGoToAsync(nameof(ProgramEditPage), gate: _navigationGate, context: "ProgramsViewModel.Add");

    [RelayCommand]
    private Task EditProgramAsync(ProgramCardItem? program)
    {
        if (program is null) return Task.CompletedTask;
        return ShellUiHelper.SafeGoToAsync(
            $"{nameof(ProgramEditPage)}?id={program.Id}",
            gate: _navigationGate,
            context: "ProgramsViewModel.EditProgram");
    }

    [RelayCommand]
    private Task AddWorkoutToProgramAsync(ProgramCardItem? program)
    {
        if (program is null) return Task.CompletedTask;

        return ShellUiHelper.SafeGoToAsync(
            nameof(WorkoutEditPage),
            new Dictionary<string, object>
            {
                ["programId"] = program.Id,
                ["defaultName"] = $"День {program.Workouts.Count + 1}"
            },
            gate: _navigationGate,
            context: "ProgramsViewModel.AddWorkoutToProgram");
    }

    [RelayCommand]
    private Task OpenWorkoutAsync(WorkoutDayCardItem? item)
    {
        if (item is null) return Task.CompletedTask;
        return ShellUiHelper.SafeGoToAsync(
            $"{nameof(WorkoutEditPage)}?id={item.Id}",
            gate: _navigationGate,
            context: "ProgramsViewModel.OpenWorkout");
    }

    [RelayCommand]
    private async Task StartWorkoutAsync(WorkoutDayCardItem? item)
    {
        if (_isStartingWorkout || item is null) return;

        _isStartingWorkout = true;
        try
        {
            var active = await _sessionRepository.GetActiveSessionSummaryAsync();
            if (active != null)
            {
                var proceed = await Shell.Current.DisplayAlertAsync(
                    "Тренировка уже идет",
                    $"Сейчас активна тренировка «{active.Title}». Открыть её?",
                    "Открыть", "Отмена");
                if (proceed)
                {
                    await Shell.Current.GoToAsync($"{nameof(ActiveWorkoutPage)}?sessionId={active.Id}");
                }
                return;
            }

            var sessionId = await _sessionRepository.StartSessionFromProgramWorkoutAsync(item.Id);
            ActiveWorkoutTracker.NotifySessionStarted(sessionId, item.Name);
            await Shell.Current.GoToAsync(
                nameof(ActiveWorkoutPage),
                new Dictionary<string, object>
                {
                    ["sessionId"] = sessionId
                });
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Ошибка", $"Не удалось начать тренировку: {ex.Message}", "OK");
        }
        finally
        {
            _isStartingWorkout = false;
        }
    }

    internal static void SavePreferredProgramId(int programId)
    {
        try
        {
            Preferences.Set(SelectedProgramPrefKey, programId);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramsViewModel] SavePreferredProgramId error: {ex.Message}");
        }
    }

    internal static void ClearPreferredProgramId()
    {
        try
        {
            Preferences.Remove(SelectedProgramPrefKey);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramsViewModel] ClearPreferredProgramId error: {ex.Message}");
        }
    }
}
