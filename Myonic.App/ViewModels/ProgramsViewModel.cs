using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Myonic.Core.Async;
using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Programs;
using Myonic.Core.Repositories;
using Myonic.Core.Services;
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

public partial class ProgramCardItem : ObservableObject
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public string StatsText { get; init; } = string.Empty;
    public string ScheduleSummaryText { get; init; } = string.Empty;

    public bool IsActive { get; init; }
    public bool IsNotActive => !IsActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpandGlyph))]
    private bool _isExpanded;

    public string ExpandGlyph => IsExpanded ? "⌄" : "›";

    // Cycle metadata (e.g., Texas Method)
    public bool IsCyclic { get; init; }
    public int CurrentWeekIndex { get; init; }
    public int TotalWeeks { get; init; }
    public string CycleBadgeText { get; init; } = string.Empty;
    public IReadOnlyList<string> CycleWeekLabels { get; init; } = [];

    [ObservableProperty]
    private int _selectedCycleWeekIndex;

    public bool SuppressWeekChangeEvent { get; set; }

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
    private readonly IProgramCycleRepository? _cycleRepository;
    private readonly ITexasMethodProgramBuilder? _texasMethodBuilder;
    private readonly AsyncExecutionGate _navigationGate = new();
    private readonly AsyncExecutionGate _cycleActionGate = new();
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
        IExerciseRepository? exerciseRepository = null,
        IProgramCycleRepository? cycleRepository = null,
        ITexasMethodProgramBuilder? texasMethodBuilder = null)
    {
        _repository = repository;
        _sessionRepository = sessionRepository;
        _exerciseRepository = exerciseRepository;
        _cycleRepository = cycleRepository;
        _texasMethodBuilder = texasMethodBuilder;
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
                : Task.FromResult<IReadOnlyList<Exercise>>([]);
            var cyclesTask = _cycleRepository != null
                ? _cycleRepository.GetAllByProgramIdAsync()
                : Task.FromResult<IReadOnlyDictionary<int, ProgramCycle>>(new Dictionary<int, ProgramCycle>());

            await Task.WhenAll(overviewsTask, exercisesTask, cyclesTask);

            var overviews = await overviewsTask;
            var exercises = await exercisesTask;
            var cycles = await cyclesTask;

            ExercisesCountText = _exerciseRepository != null
                ? $"{exercises.Count} упр. ›"
                : "Открыть ›";

            Programs.Clear();
            // Основная программа первой, остальные по алфавиту; все свёрнуты по умолчанию
            foreach (var overview in overviews.OrderByDescending(o => o.IsActive))
            {
                cycles.TryGetValue(overview.Id, out var cycle);
                var card = BuildProgramCard(overview, cycle);
                Programs.Add(card);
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
    private void ToggleProgramExpanded(ProgramCardItem? program)
    {
        if (program is null) return;
        program.IsExpanded = !program.IsExpanded;
    }

    [RelayCommand]
    private Task SetActiveProgramAsync(ProgramCardItem? program)
    {
        if (program is null || program.IsActive) return Task.CompletedTask;

        return _cycleActionGate.TryRunAsync(async () =>
        {
            try
            {
                await _repository.SetActiveProgramAsync(program.Id);
                WeakReferenceMessenger.Default.Send(
                    new DataChangedMessage(DataChangeKind.Programs | DataChangeKind.Schedule));

                await LoadAsync();
                var reloaded = Programs.FirstOrDefault(p => p.Id == program.Id);
                if (reloaded != null)
                {
                    reloaded.IsExpanded = true;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ProgramsViewModel] SetActiveProgramAsync error: {ex}");
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось выбрать основную программу: {ex.Message}");
            }
        });
    }

    [RelayCommand]
    private Task OpenExercisesAsync() =>
        ShellUiHelper.SafeGoToAsync(nameof(ExercisesPage), gate: _navigationGate, context: "ProgramsViewModel.OpenExercises");

    [RelayCommand]
    private Task OpenTexasMethodAsync() =>
        ShellUiHelper.SafeGoToAsync(nameof(TexasMethodPage), gate: _navigationGate, context: "ProgramsViewModel.OpenTexasMethod");

    [RelayCommand]
    private Task OpenCyclePlanAsync(ProgramCardItem? program)
    {
        if (program is null) return Task.CompletedTask;
        return ShellUiHelper.SafeGoToAsync(
            $"{nameof(TexasMethodPage)}?programId={program.Id}",
            gate: _navigationGate,
            context: "ProgramsViewModel.OpenCyclePlan");
    }

    public Task SelectCycleWeekAsync(ProgramCardItem program, int zeroBasedWeekIndex)
    {
        if (_texasMethodBuilder == null || !program.IsCyclic) return Task.CompletedTask;
        if (zeroBasedWeekIndex < 0 || zeroBasedWeekIndex >= program.CycleWeekLabels.Count) return Task.CompletedTask;

        var targetWeek = zeroBasedWeekIndex + 1;
        if (targetWeek == program.CurrentWeekIndex) return Task.CompletedTask;

        return _cycleActionGate.TryRunAsync(async () =>
        {
            try
            {
                var updatedWeek = await _texasMethodBuilder.SetCycleWeekAsync(program.Id, targetWeek);
                WeakReferenceMessenger.Default.Send(
                    new DataChangedMessage(DataChangeKind.Programs | DataChangeKind.Schedule));

                await LoadAsync();

                var reloaded = Programs.FirstOrDefault(p => p.Id == program.Id);
                if (reloaded != null)
                {
                    reloaded.IsExpanded = true;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ProgramsViewModel] SelectCycleWeekAsync error: {ex}");
                program.SuppressWeekChangeEvent = true;
                try
                {
                    program.SelectedCycleWeekIndex = Math.Clamp(program.CurrentWeekIndex - 1, 0, Math.Max(0, program.CycleWeekLabels.Count - 1));
                }
                finally
                {
                    program.SuppressWeekChangeEvent = false;
                }
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось переключить неделю: {ex.Message}");
            }
        });
    }

    private static List<string> BuildCycleWeekLabels(ProgramCycle? cycle)
    {
        if (cycle == null || cycle.TotalWeeks <= 0) return [];

        var labels = new List<string>(cycle.TotalWeeks);
        for (int i = 1; i <= cycle.TotalWeeks; i++)
        {
            if (cycle.CycleType == ProgramCycle.TexasMethodType && i > TexasMethodEngine.MainCycleWeeks)
            {
                labels.Add($"Пикирование {i - TexasMethodEngine.MainCycleWeeks}");
            }
            else
            {
                labels.Add($"Неделя {i}");
            }
        }
        return labels;
    }

    private static string FormatCycleBadge(ProgramCycle? cycle)
    {
        if (cycle == null) return string.Empty;
        if (cycle.CycleType == ProgramCycle.TexasMethodType && cycle.CurrentWeekIndex > TexasMethodEngine.MainCycleWeeks)
        {
            var peakNum = cycle.CurrentWeekIndex - TexasMethodEngine.MainCycleWeeks;
            return $"Пик {peakNum}/{TexasMethodEngine.PeakingWeeks}";
        }
        return $"Нед. {cycle.CurrentWeekIndex}/{cycle.TotalWeeks}";
    }

    private static ProgramCardItem BuildProgramCard(ProgramDetailOverview overview, ProgramCycle? cycle)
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

        var weekLabels = BuildCycleWeekLabels(cycle);
        var selectedIdx = cycle != null && weekLabels.Count > 0
            ? Math.Clamp(cycle.CurrentWeekIndex - 1, 0, weekLabels.Count - 1)
            : 0;

        var card = new ProgramCardItem
        {
            Id = overview.Id,
            Name = overview.Name,
            Description = description,
            StatsText = statsText,
            ScheduleSummaryText = scheduleSummary,
            IsActive = overview.IsActive,
            IsExpanded = false,
            IsCyclic = cycle != null,
            CurrentWeekIndex = cycle?.CurrentWeekIndex ?? 0,
            TotalWeeks = cycle?.TotalWeeks ?? 0,
            CycleBadgeText = FormatCycleBadge(cycle),
            CycleWeekLabels = weekLabels,
            SuppressWeekChangeEvent = true,
            WeekDay0 = new ProgramScheduleDayItem { ShortName = "Пн", HasWorkout = scheduledDays.Contains(DayOfWeek.Monday) },
            WeekDay1 = new ProgramScheduleDayItem { ShortName = "Вт", HasWorkout = scheduledDays.Contains(DayOfWeek.Tuesday) },
            WeekDay2 = new ProgramScheduleDayItem { ShortName = "Ср", HasWorkout = scheduledDays.Contains(DayOfWeek.Wednesday) },
            WeekDay3 = new ProgramScheduleDayItem { ShortName = "Чт", HasWorkout = scheduledDays.Contains(DayOfWeek.Thursday) },
            WeekDay4 = new ProgramScheduleDayItem { ShortName = "Пт", HasWorkout = scheduledDays.Contains(DayOfWeek.Friday) },
            WeekDay5 = new ProgramScheduleDayItem { ShortName = "Сб", HasWorkout = scheduledDays.Contains(DayOfWeek.Saturday) },
            WeekDay6 = new ProgramScheduleDayItem { ShortName = "Вс", HasWorkout = scheduledDays.Contains(DayOfWeek.Sunday) },
            Workouts = workoutCards
        };
        card.SelectedCycleWeekIndex = selectedIdx;
        card.SuppressWeekChangeEvent = false;
        return card;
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
