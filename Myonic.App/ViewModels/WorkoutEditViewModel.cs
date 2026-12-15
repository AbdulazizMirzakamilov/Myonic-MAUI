using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public sealed partial class WeekdayChipItem : ObservableObject
{
    public DayOfWeek Day { get; init; }
    public string ShortName { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected;
}

public sealed class PlannedExerciseItem
{
    public int Id { get; init; }
    public int ExerciseId { get; init; }
    public int Order { get; init; }
    public string OrderText => Order.ToString();
    public string Title { get; init; } = string.Empty;
    public string PlanText { get; init; } = string.Empty;
    public string ExtraText { get; init; } = string.Empty;
    public bool HasExtraText => !string.IsNullOrWhiteSpace(ExtraText);
}

public partial class WorkoutEditViewModel : ObservableObject, IQueryAttributable
{
    private readonly ITrainingProgramRepository _programRepository;
    private readonly IProgramExerciseRepository _exerciseRepository;
    private readonly IServiceProvider _serviceProvider;
    private readonly SemaphoreSlim _metadataSaveLock = new(1, 1);
    private ProgramWorkout? _workout;
    private int _programId;
    private DayOfWeek? _selectedDay;
    private bool _isDeleted;
    private bool _isBusy;

    public WorkoutEditViewModel(
        ITrainingProgramRepository programRepository,
        IProgramExerciseRepository exerciseRepository,
        IServiceProvider serviceProvider)
    {
        _programRepository = programRepository;
        _exerciseRepository = exerciseRepository;
        _serviceProvider = serviceProvider;

        DayChip0 = new WeekdayChipItem { Day = DayOfWeek.Monday, ShortName = "Пн" };
        DayChip1 = new WeekdayChipItem { Day = DayOfWeek.Tuesday, ShortName = "Вт" };
        DayChip2 = new WeekdayChipItem { Day = DayOfWeek.Wednesday, ShortName = "Ср" };
        DayChip3 = new WeekdayChipItem { Day = DayOfWeek.Thursday, ShortName = "Чт" };
        DayChip4 = new WeekdayChipItem { Day = DayOfWeek.Friday, ShortName = "Пт" };
        DayChip5 = new WeekdayChipItem { Day = DayOfWeek.Saturday, ShortName = "Сб" };
        DayChip6 = new WeekdayChipItem { Day = DayOfWeek.Sunday, ShortName = "Вс" };
        _allDayChips = [DayChip0, DayChip1, DayChip2, DayChip3, DayChip4, DayChip5, DayChip6];
    }

    private readonly WeekdayChipItem[] _allDayChips;

    public WeekdayChipItem DayChip0 { get; }
    public WeekdayChipItem DayChip1 { get; }
    public WeekdayChipItem DayChip2 { get; }
    public WeekdayChipItem DayChip3 { get; }
    public WeekdayChipItem DayChip4 { get; }
    public WeekdayChipItem DayChip5 { get; }
    public WeekdayChipItem DayChip6 { get; }

    [ObservableProperty] private string _title = "Тренировочный день";
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _dayScheduleSummaryText = "Свободный график — не привязана к дню недели";
    [ObservableProperty] private string _exercisesSummaryText = "Пока без упражнений";
    [ObservableProperty] private bool _isExisting;

    public ObservableCollection<PlannedExerciseItem> Exercises { get; } = [];

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        try
        {
            if (query.TryGetValue("id", out var value) && int.TryParse(value?.ToString(), out var id) && id > 0)
            {
                if (_workout != null && _workout.Id == id)
                    return;

                _workout = await _programRepository.GetWorkoutAsync(id);
                if (_workout is null) return;

                _programId = _workout.ProgramId;
                Title = "Тренировочный день";
                Name = _workout.Name;
                IsExisting = true;
                ApplySelectedDay(_workout.DefaultDayOfWeek);

                await LoadExercisesAsync();
                return;
            }

            if (query.TryGetValue("programId", out var pVal) && int.TryParse(pVal?.ToString(), out var pId) && pId > 0)
            {
                if (_workout != null || _programId == pId)
                    return;

                _programId = pId;
                Title = "Новый тренировочный день";
                IsExisting = false;

                if (query.TryGetValue("defaultName", out var dNameObj) && dNameObj != null)
                {
                    Name = dNameObj.ToString() ?? string.Empty;
                }

                ApplySelectedDay(null);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WorkoutEditViewModel] ApplyQueryAttributes error: {ex}");
        }
    }

    [RelayCommand]
    private async Task SelectDayAsync(WeekdayChipItem? chip)
    {
        if (chip is null) return;
        var nextDay = _selectedDay == chip.Day ? (DayOfWeek?)null : chip.Day;
        ApplySelectedDay(nextDay);

        if (_workout != null && !_isDeleted)
        {
            await SaveExistingMetadataAsync();
        }
    }

    private void ApplySelectedDay(DayOfWeek? day)
    {
        _selectedDay = day;
        foreach (var chip in _allDayChips)
            chip.IsSelected = day.HasValue && chip.Day == day.Value;

        DayScheduleSummaryText = day.HasValue
            ? $"По расписанию: {WeekdayHelper.ToSchedulePhrase(day).ToLowerInvariant()}"
            : "Свободный график — не привязана к дню недели";
    }

    public async Task LoadExercisesAsync()
    {
        if (_workout is null) return;

        var items = await _exerciseRepository.GetByWorkoutIdAsync(_workout.Id);
        Exercises.Clear();

        var totalSets = 0;
        foreach (var ex in items)
        {
            totalSets += ex.Sets;

            var planText = PlanTextFormatter.Format(
                ex.Sets,
                ex.Reps,
                ex.RepsMax,
                ex.Weight,
                ex.Rpe,
                ex.RpeMax);

            var extras = new List<string>();
            if (ex.RestSeconds.HasValue && ex.RestSeconds.Value > 0)
                extras.Add($"Отдых {ex.RestSeconds.Value} с");
            if (!string.IsNullOrWhiteSpace(ex.Notes))
                extras.Add(ex.Notes.Trim());

            Exercises.Add(new PlannedExerciseItem
            {
                Id = ex.Id,
                ExerciseId = ex.ExerciseId,
                Order = ex.Order,
                Title = ex.ExerciseName,
                PlanText = planText,
                ExtraText = string.Join(" · ", extras)
            });
        }

        ExercisesSummaryText = items.Count > 0
            ? $"{RussianPluralHelper.Exercises(items.Count)} · {RussianPluralHelper.Sets(totalSets)}"
            : "Пока без упражнений";
    }

    [RelayCommand]
    private async Task AddExerciseAsync()
    {
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            if (!await EnsureWorkoutPersistedAsync())
                return;

            if (_workout is null || Shell.Current is null) return;

            var pickerPage = _serviceProvider.GetRequiredService<ExercisePickerPage>();
            if (pickerPage.BindingContext is ExercisePickerViewModel pickerVm)
            {
                int handled = 0;
                pickerVm.ExerciseSelectedAsync = async (selectedExercise) =>
                {
                    if (Interlocked.CompareExchange(ref handled, 1, 0) != 0) return;

                    await ShellUiHelper.SafeGoToAsync(
                        nameof(ProgramExerciseEditPage),
                        new Dictionary<string, object>
                        {
                            ["workoutId"] = _workout.Id,
                            ["exerciseId"] = selectedExercise.Id,
                            ["exerciseName"] = selectedExercise.Name
                        },
                        context: "WorkoutEditViewModel.AddExerciseSelected");
                };
            }

            await Shell.Current.Navigation.PushModalAsync(pickerPage);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WorkoutEditViewModel] AddExerciseAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось открыть выбор упражнения: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenExerciseAsync(PlannedExerciseItem? item)
    {
        if (item is null || _isBusy) return;
        _isBusy = true;
        try
        {
            await NavigateToExerciseEditAsync(item);
        }
        finally
        {
            _isBusy = false;
        }
    }

    private Task NavigateToExerciseEditAsync(PlannedExerciseItem item)
    {
        return ShellUiHelper.SafeGoToAsync(
            nameof(ProgramExerciseEditPage),
            new Dictionary<string, object>
            {
                ["id"] = item.Id,
                ["exerciseName"] = item.Title
            },
            context: "WorkoutEditViewModel.OpenExercise");
    }

    [RelayCommand]
    private async Task ShowExerciseActionsAsync(PlannedExerciseItem? item)
    {
        if (item is null || _isBusy) return;
        _isBusy = true;
        try
        {
            var index = Exercises.IndexOf(item);
            const string optEdit = "Настроить параметры";
            const string optUp = "Переместить выше";
            const string optDown = "Переместить ниже";
            const string optRemove = "Убрать из тренировки";

            var options = new List<string> { optEdit };
            if (index > 0) options.Add(optUp);
            if (index >= 0 && index < Exercises.Count - 1) options.Add(optDown);

            var choice = await ShellUiHelper.SafeDisplayActionSheetAsync(
                item.Title,
                "Отмена",
                optRemove,
                options.ToArray());

            if (choice == optEdit)
            {
                await NavigateToExerciseEditAsync(item);
            }
            else if (choice == optUp)
            {
                await _exerciseRepository.MoveUpAsync(item.Id);
                await LoadExercisesAsync();
            }
            else if (choice == optDown)
            {
                await _exerciseRepository.MoveDownAsync(item.Id);
                await LoadExercisesAsync();
            }
            else if (choice == optRemove)
            {
                await _exerciseRepository.DeleteAsync(item.Id);
                await LoadExercisesAsync();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WorkoutEditViewModel] ShowExerciseActionsAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось выполнить действие: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (_isBusy) return;
        if (string.IsNullOrWhiteSpace(Name))
        {
            await Shell.Current.DisplayAlertAsync("Ошибка", "Введите название тренировки.", "OK");
            return;
        }

        _isBusy = true;
        try
        {
            if (!await EnsureWorkoutPersistedAsync())
                return;

            await Shell.Current.GoToAsync("..");
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Ошибка", ex.Message, "OK");
        }
        finally
        {
            _isBusy = false;
        }
    }

    public async Task SaveExistingOnLeaveAsync()
    {
        if (_workout is null || _isDeleted) return;
        await SaveExistingMetadataAsync();
    }

    private async Task<bool> EnsureWorkoutPersistedAsync()
    {
        if (string.IsNullOrWhiteSpace(Name) && _workout is null)
        {
            await Shell.Current.DisplayAlertAsync("Ошибка", "Введите название тренировки.", "OK");
            return false;
        }

        await _metadataSaveLock.WaitAsync();
        try
        {
            if (_workout != null)
            {
                await SaveExistingMetadataLockedAsync();
                return true;
            }

            if (_programId <= 0)
                return false;

            if (string.IsNullOrWhiteSpace(Name))
                return false;

            var created = new ProgramWorkout
            {
                ProgramId = _programId,
                Name = Name.Trim(),
                DefaultDayOfWeek = _selectedDay
            };

            var id = await _programRepository.AddWorkoutAsync(created);
            _workout = await _programRepository.GetWorkoutAsync(id) ?? created;
            _workout.Id = id;
            IsExisting = true;
            Title = "Тренировочный день";

            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataChangeKind.Programs | DataChangeKind.Schedule));
            return true;
        }
        finally
        {
            _metadataSaveLock.Release();
        }
    }

    private async Task SaveExistingMetadataAsync()
    {
        if (_workout is null || _isDeleted) return;

        await _metadataSaveLock.WaitAsync();
        try
        {
            await SaveExistingMetadataLockedAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WorkoutEditViewModel] SaveExistingMetadataAsync error: {ex}");
        }
        finally
        {
            _metadataSaveLock.Release();
        }
    }

    private async Task SaveExistingMetadataLockedAsync()
    {
        if (_workout is null || _isDeleted) return;

        var effectiveName = string.IsNullOrWhiteSpace(Name) ? _workout.Name : Name.Trim();
        var targetDay = _selectedDay;

        if (_workout.Name == effectiveName && _workout.DefaultDayOfWeek == targetDay)
            return;

        _workout.Name = effectiveName;
        _workout.DefaultDayOfWeek = targetDay;
        await _programRepository.UpdateWorkoutAsync(_workout);
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataChangeKind.Programs | DataChangeKind.Schedule));
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_workout is null || _isBusy) return;
        _isBusy = true;
        try
        {
            var confirmed = await Shell.Current.DisplayAlertAsync(
                "Удалить тренировку",
                $"Удалить «{_workout.Name}» из программы? Запланированные тренировки тоже удалятся, история сохранится.",
                "Удалить", "Отмена");
            if (!confirmed) return;

            _isDeleted = true;
            await _programRepository.DeleteWorkoutAsync(_workout.Id);
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataChangeKind.Programs | DataChangeKind.Schedule));
            await ShellUiHelper.SafeGoToAsync("..");
        }
        catch (Exception ex)
        {
            _isDeleted = false;
            System.Diagnostics.Debug.WriteLine($"[WorkoutEditViewModel] DeleteAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось удалить тренировку: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
        }
    }
}
