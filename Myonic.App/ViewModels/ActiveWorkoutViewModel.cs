using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Myonic.Core.Async;
using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Time;
using Myonic.Core.Validation;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public partial class SetEntryItem : ObservableObject
{
    public int Id { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    private int _setNumber;

    public double Weight { get; init; }
    public int Reps { get; init; }
    public double? Rpe { get; init; }
    public bool IsPr { get; init; }
    public string? PrBadgeText { get; init; }

    public string SummaryText
    {
        get
        {
            var text = $"Сет {SetNumber}: {Weight:0.##} кг × {Reps}";
            if (Rpe.HasValue)
                text += $" @ {Rpe.Value:0.#}";
            return text;
        }
    }
}

public partial class ActiveExerciseViewModel : ObservableObject
{
    private readonly IWorkoutSessionRepository _repository;
    private readonly IPersonalRecordRepository _prRepository;
    private readonly IHapticService _hapticService;
    private readonly Myonic.Core.Async.AsyncExecutionGate _navigationGate = new();
    private bool _isModifyingSets;

    public int WorkoutExerciseId { get; init; }
    public int ExerciseId { get; init; }
    public int Order { get; init; }
    public string ExerciseName { get; init; } = string.Empty;
    public string PlanText { get; init; } = string.Empty;

    public ObservableCollection<SetEntryItem> Sets { get; } = [];

    [ObservableProperty]
    private string _nextWeightText = string.Empty;

    [ObservableProperty]
    private string _nextRepsText = string.Empty;

    [ObservableProperty]
    private string _nextRpeText = string.Empty;

    public ActiveExerciseViewModel(
        IWorkoutSessionRepository repository,
        IPersonalRecordRepository prRepository,
        SessionExerciseDetail detail,
        IHapticService? hapticService = null)
    {
        _repository = repository;
        _prRepository = prRepository;
        _hapticService = hapticService ?? new HapticService();
        WorkoutExerciseId = detail.WorkoutExerciseId;
        ExerciseId = detail.ExerciseId;
        Order = detail.Order;
        ExerciseName = detail.ExerciseName;
        PlanText = detail.PlanText;

        // Prefill default next weight and reps from plan
        if (detail.PlannedWeight.HasValue && detail.PlannedWeight.Value > 0)
            NextWeightText = detail.PlannedWeight.Value.ToString("0.##", CultureInfo.InvariantCulture);

        if (detail.PlannedReps.HasValue && detail.PlannedReps.Value > 0)
            NextRepsText = detail.PlannedReps.Value.ToString();

        if (detail.PlannedRpe.HasValue)
            NextRpeText = detail.PlannedRpe.Value.ToString("0.#", CultureInfo.InvariantCulture);

        foreach (var s in detail.Sets)
        {
            Sets.Add(new SetEntryItem
            {
                Id = s.Id,
                SetNumber = s.SetNumber,
                Weight = s.Weight,
                Reps = s.Reps,
                Rpe = s.Rpe
            });
        }
    }

    [RelayCommand]
    public async Task AddSetAsync()
    {
        if (_isModifyingSets) return;
        _isModifyingSets = true;
        try
        {
            if (!NumberParsingHelper.TryParseDouble(NextWeightText, out var weight) || weight < 0)
            {
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", "Введите корректный вес подхода (>= 0).");
                return;
            }

            if (!NumberParsingHelper.TryParsePositiveInt(NextRepsText, out var reps))
            {
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", "Введите количество повторений (> 0).");
                return;
            }

            double? rpe = null;
            if (!string.IsNullOrWhiteSpace(NextRpeText))
            {
                if (!NumberParsingHelper.TryParseDouble(NextRpeText, out var parsedRpe) ||
                    !ProgramExerciseValidator.IsValidRpeValue(parsedRpe))
                {
                    await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", "RPE должен быть от 5.5 до 10 с шагом 0.5 (например, 7.5 или 8).");
                    return;
                }
                rpe = parsedRpe;
            }

            var created = await _repository.AddSetAsync(WorkoutExerciseId, weight, reps, rpe);

            var newPrs = await _prRepository.CheckAndRecordNewPrsAsync(WorkoutExerciseId, created.Id, weight, reps);
            var isPr = newPrs.Count > 0;
            var showPrBadges = Preferences.Get("show_pr_badges", true);
            var prBadge = (isPr && showPrBadges) ? string.Join(", ", newPrs.Select(p => p.TypeDisplayName)) : null;

            Sets.Add(new SetEntryItem
            {
                Id = created.Id,
                SetNumber = created.SetNumber,
                Weight = created.Weight,
                Reps = created.Reps,
                Rpe = created.Rpe,
                IsPr = isPr && showPrBadges,
                PrBadgeText = prBadge
            });

            // Keep weight and reps for the next set, clear RPE
            NextRpeText = string.Empty;

            _hapticService.TriggerClick();

            if (isPr && showPrBadges)
            {
                _hapticService.TriggerSuccess();
                await Shell.Current.DisplayAlertAsync(
                    "Новый личный рекорд",
                    $"{ExerciseName}: {weight} кг × {reps}\n({string.Join(", ", newPrs.Select(p => p.TypeDisplayName))})",
                    "OK");
            }
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Ошибка", ex.Message, "OK");
        }
        finally
        {
            _isModifyingSets = false;
        }
    }

    [RelayCommand]
    public async Task DeleteSetAsync(SetEntryItem item)
    {
        if (item == null || _isModifyingSets) return;
        _isModifyingSets = true;
        try
        {
            var confirm = await Shell.Current.DisplayAlertAsync("Удаление", $"Удалить подход №{item.SetNumber}?", "Да", "Нет");
            if (!confirm) return;

            await _repository.DeleteSetAsync(item.Id);
            Sets.Remove(item);
            _hapticService.TriggerClick();

            // Re-index remaining set numbers locally
            for (int i = 0; i < Sets.Count; i++)
            {
                Sets[i].SetNumber = i + 1;
            }
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Ошибка", ex.Message, "OK");
        }
        finally
        {
            _isModifyingSets = false;
        }
    }

    [RelayCommand]
    public Task ViewHistoryAsync()
    {
        if (ExerciseId <= 0) return Task.CompletedTask;
        return ShellUiHelper.SafeGoToAsync(
            $"{nameof(ExerciseDetailPage)}?id={ExerciseId}",
            gate: _navigationGate,
            context: "ActiveExerciseViewModel.ViewHistory");
    }
}

public partial class ActiveWorkoutViewModel : ObservableObject, IQueryAttributable, IDisposable
{
    private readonly IWorkoutSessionRepository _repository;
    private readonly IPersonalRecordRepository _prRepository;
    private readonly IServiceProvider _serviceProvider;
    private readonly IActiveWorkoutTracker _activeWorkoutTracker;
    private readonly IHapticService _hapticService;
    private IDispatcherTimer? _timer;
    private DateTime _startedAt;
    private int _sessionId;
    private bool _isEndingSession;
    private bool _isModifyingExercises;
    private bool _isDisposed;

    [ObservableProperty]
    private string _title = "Тренировка";

    [ObservableProperty]
    private string _durationText = "00:00:00";

    [ObservableProperty]
    private bool _hasLoadError;

    [ObservableProperty]
    private string _loadErrorMessage = string.Empty;

    public ObservableCollection<ActiveExerciseViewModel> Exercises { get; } = [];

    public ActiveWorkoutViewModel(
        IWorkoutSessionRepository repository,
        IPersonalRecordRepository prRepository,
        IServiceProvider serviceProvider,
        IActiveWorkoutTracker? activeWorkoutTracker = null,
        IHapticService? hapticService = null)
    {
        _repository = repository;
        _prRepository = prRepository;
        _serviceProvider = serviceProvider;
        _activeWorkoutTracker = activeWorkoutTracker ?? serviceProvider.GetService<IActiveWorkoutTracker>() ?? new ActiveWorkoutTracker(repository);
        _hapticService = hapticService ?? serviceProvider.GetService<IHapticService>() ?? new HapticService();

        WeakReferenceMessenger.Default.Register<ActiveWorkoutViewModel, AppResumedMessage>(
            this,
            static (recipient, _) => MainThread.BeginInvokeOnMainThread(recipient.SyncClockAfterResume));
    }

    private void SyncClockAfterResume()
    {
        if (_isDisposed || _sessionId <= 0 || _startedAt == default) return;
        UpdateDuration();
        StartTimer();
    }

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        try
        {
            if (!query.TryGetValue("sessionId", out var sIdObj) || !int.TryParse(sIdObj?.ToString(), out var sId) || sId <= 0)
            return;

        _sessionId = sId;
        await LoadSessionAsync();
        StartTimer();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ActiveWorkoutViewModel] ApplyQueryAttributes error: {ex}");
        }
    }

    [RelayCommand]
    public async Task LoadSessionAsync()
    {
        if (_isDisposed) return;

        HasLoadError = false;
        LoadErrorMessage = string.Empty;
        try
        {
            var detail = await _repository.GetSessionDetailAsync(_sessionId);
            if (detail == null || _isDisposed) return;

            Title = detail.Title;
            _startedAt = DateTimeNormalization.NormalizeStorageToUtc(detail.StartedAt);
            _activeWorkoutTracker.SyncWithSession(detail.Id, detail.Title, _startedAt);

            Exercises.Clear();
            foreach (var ex in detail.Exercises)
            {
                Exercises.Add(new ActiveExerciseViewModel(_repository, _prRepository, ex, _hapticService));
            }

            UpdateDuration();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ActiveWorkoutViewModel] LoadSessionAsync error: {ex}");
            HasLoadError = true;
            LoadErrorMessage = ShellUiHelper.FormatLoadErrorMessage(ex, "Не удалось загрузить тренировку.");
        }
    }

    public void StartTimer()
    {
        StopTimer();
        if (_isDisposed || _sessionId <= 0 || _startedAt == default) return;
        if (Application.Current != null)
        {
            _timer = Application.Current.Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += OnTimerTick;
            _timer.Start();
        }
    }

    public void StopTimer()
    {
        if (_timer != null)
        {
            _timer.Tick -= OnTimerTick;
            _timer.Stop();
            _timer = null;
        }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        WeakReferenceMessenger.Default.UnregisterAll(this);
        StopTimer();
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        UpdateDuration();
    }

    private void UpdateDuration()
    {
        if (_startedAt == default) return;
        var elapsed = DateTime.UtcNow - _startedAt;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        DurationText = elapsed.ToString(@"hh\:mm\:ss");
    }

    [RelayCommand]
    public async Task AddExerciseAsync()
    {
        if (_sessionId <= 0 || _isModifyingExercises || _isEndingSession) return;
        _isModifyingExercises = true;
        try
        {
            var picker = _serviceProvider.GetRequiredService<ExercisePickerPage>();
            var vm = (ExercisePickerViewModel)picker.BindingContext;
            bool handledSelection = false;
            vm.ExerciseSelectedAsync = async exercise =>
            {
                if (handledSelection || _isDisposed || _isEndingSession) return;
                handledSelection = true;
                try
                {
                    var detail = await _repository.AddExerciseToSessionAsync(_sessionId, exercise.Id);
                    Exercises.Add(new ActiveExerciseViewModel(_repository, _prRepository, detail, _hapticService));
                }
                catch (Exception ex)
                {
                    await Shell.Current.DisplayAlertAsync("Ошибка", ex.Message, "OK");
                }
            };

            await Shell.Current.Navigation.PushModalAsync(picker);
        }
        finally
        {
            _isModifyingExercises = false;
        }
    }

    [RelayCommand]
    public async Task RemoveExerciseAsync(ActiveExerciseViewModel item)
    {
        if (item == null || _isModifyingExercises || _isEndingSession) return;
        _isModifyingExercises = true;
        try
        {
            var confirm = await Shell.Current.DisplayAlertAsync(
                "Удаление упражнения",
                $"Удалить упражнение «{item.ExerciseName}» из текущей тренировки?",
                "Да", "Нет");
            if (!confirm) return;

            await _repository.DeleteExerciseFromSessionAsync(item.WorkoutExerciseId);
            Exercises.Remove(item);
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Ошибка", ex.Message, "OK");
        }
        finally
        {
            _isModifyingExercises = false;
        }
    }

    private async Task TryPromptAdvanceCycleAsync(int finishedSessionId)
    {
        try
        {
            var cycleRepo = _serviceProvider.GetService<IProgramCycleRepository>();
            var texasBuilder = _serviceProvider.GetService<Myonic.Core.Services.ITexasMethodProgramBuilder>();
            if (cycleRepo == null || texasBuilder == null) return;

            var prompt = await cycleRepo.GetCyclePromptAfterSessionAsync(finishedSessionId);
            if (prompt == null) return;

            var advance = await ShellUiHelper.SafeDisplayConfirmAsync(
                "Неделя цикла завершена",
                $"Переключить «{prompt.ProgramName}» на «{prompt.NextWeekLabel}»?\n(Если был застой или хотите повторить неделю — нажмите «Оставить».)",
                "Переключить",
                "Оставить");

            if (!advance) return;

            await texasBuilder.SetCycleWeekAsync(prompt.ProgramId, prompt.NextWeekIndex);
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataChangeKind.Programs | DataChangeKind.Schedule));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ActiveWorkoutViewModel] TryPromptAdvanceCycleAsync error: {ex}");
        }
    }

    [RelayCommand]
    public async Task FinishSessionAsync()
    {
        if (_isEndingSession || _sessionId <= 0) return;
        _isEndingSession = true;
        try
        {
            var totalSets = Exercises.Sum(e => e.Sets.Count);

            var confirm = await Shell.Current.DisplayAlertAsync(
                "Завершение тренировки",
                $"Завершить тренировку?\nВыполнено подходов: {totalSets}\nВремя: {DurationText}",
                "Завершить", "Продолжить");

            if (!confirm) return;

            StopTimer();
            var finishedSessionId = _sessionId;
            await _repository.FinishSessionAsync(finishedSessionId);
            SyncRemindersSafeAsync().SafeFireAndForget(context: "ActiveWorkoutViewModel.Finish");

            _activeWorkoutTracker.NotifySessionFinished();
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataChangeKind.Workouts | DataChangeKind.Schedule));
            _hapticService.TriggerSuccess();

            await TryPromptAdvanceCycleAsync(finishedSessionId);

            if (Shell.Current.Navigation.NavigationStack.Count > 1)
            {
                await Shell.Current.GoToAsync($"../{nameof(WorkoutSessionDetailPage)}?sessionId={finishedSessionId}");
            }
            else
            {
                await Shell.Current.GoToAsync($"{nameof(WorkoutSessionDetailPage)}?sessionId={finishedSessionId}");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ActiveWorkoutViewModel] FinishSessionAsync error: {ex}");
            await Shell.Current.DisplayAlertAsync("Ошибка", $"Не удалось завершить тренировку: {ex.Message}", "OK");
        }
        finally
        {
            _isEndingSession = false;
        }
    }

    [RelayCommand]
    public async Task DiscardSessionAsync()
    {
        if (_isEndingSession || _sessionId <= 0) return;
        _isEndingSession = true;
        try
        {
            var confirm = await Shell.Current.DisplayAlertAsync(
                "Отмена тренировки",
                "Вы уверены, что хотите отменить тренировку? Все записанные подходы будут удалены.",
                "Отменить тренировку", "Вернуться");

            if (!confirm) return;

            StopTimer();
            await _repository.DiscardSessionAsync(_sessionId);
            SyncRemindersSafeAsync().SafeFireAndForget(context: "ActiveWorkoutViewModel.Discard");

            _activeWorkoutTracker.NotifySessionFinished();
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataChangeKind.Workouts | DataChangeKind.Schedule));

            if (Shell.Current.Navigation.NavigationStack.Count > 1)
            {
                await Shell.Current.GoToAsync("..");
            }
            else
            {
                await Shell.Current.GoToAsync("//SchedulePage");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ActiveWorkoutViewModel] DiscardSessionAsync error: {ex}");
            await Shell.Current.DisplayAlertAsync("Ошибка", $"Не удалось отменить тренировку: {ex.Message}", "OK");
        }
        finally
        {
            _isEndingSession = false;
        }
    }

    private async Task SyncRemindersSafeAsync()
    {
        try
        {
            var notifService = _serviceProvider.GetService<Myonic.Core.Services.INotificationService>();
            if (notifService != null)
            {
                await notifService.SyncScheduledRemindersAsync();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ActiveWorkoutViewModel] SyncRemindersSafeAsync error: {ex}");
        }
    }
}
