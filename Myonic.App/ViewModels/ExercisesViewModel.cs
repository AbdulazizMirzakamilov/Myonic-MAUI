using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Async;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public record ExerciseListItem(
    int Id,
    string Name,
    string TypeText,
    bool IsCompound,
    string MuscleGroupText,
    bool HasMuscleGroup,
    bool HasNoMuscleGroup,
    string? SecondaryMuscleGroupText = null);

public partial class MuscleGroupFilterItem : ObservableObject
{
    public MuscleGroup Group { get; init; }
    public string DisplayName { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected;
}

public partial class ExercisesViewModel : ObservableObject, IHasActiveWorkoutTracker, IDisposable
{
    private const int PageSize = 30;
    private readonly IExerciseRepository _repository;
    private readonly IThemeService? _themeService;
    private readonly Action<bool>? _themeChangedHandler;
    private readonly AsyncExecutionGate _navigationGate = new();
    private readonly List<ExerciseListItem> _allFilteredExercises = [];
    private readonly object _searchCtsLock = new();
    private int _loadedCount;
    private int _loadRequestId;
    private CancellationTokenSource? _searchCts;
    private bool _isDisposed;
    public IActiveWorkoutTracker? ActiveWorkoutTracker { get; }

    public ExercisesViewModel(
        IExerciseRepository repository,
        IActiveWorkoutTracker? activeWorkoutTracker = null,
        IThemeService? themeService = null)
    {
        _repository = repository;
        ActiveWorkoutTracker = activeWorkoutTracker;
        _themeService = themeService ?? IPlatformApplication.Current?.Services?.GetService<IThemeService>();
        InitializeMuscleGroupFilters();

        if (_themeService != null)
        {
            _themeChangedHandler = _ => MainThread.BeginInvokeOnMainThread(NotifyThemeChanged);
        }
    }

    public void SubscribeThemeEvents()
    {
        if (_isDisposed || _themeService == null || _themeChangedHandler == null) return;
        _themeService.ThemeChanged -= _themeChangedHandler;
        _themeService.ThemeChanged += _themeChangedHandler;
    }

    public void UnsubscribeThemeEvents()
    {
        if (_themeService != null && _themeChangedHandler != null)
        {
            _themeService.ThemeChanged -= _themeChangedHandler;
        }
    }

    public void CancelPendingSearch()
    {
        lock (_searchCtsLock)
        {
            _searchCts?.Cancel();
            _searchCts = null;
        }
    }

    public void NotifyThemeChanged()
    {
        OnPropertyChanged(nameof(IsAllFilter));
        OnPropertyChanged(nameof(IsCompoundFilter));
        OnPropertyChanged(nameof(IsIsolationFilter));
        foreach (var item in MuscleGroupFilters)
        {
            var current = item.IsSelected;
            item.IsSelected = !current;
            item.IsSelected = current;
        }
    }

    public ObservableCollection<ExerciseListItem> Exercises { get; } = [];
    public ObservableCollection<MuscleGroupFilterItem> MuscleGroupFilters { get; } = [];

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private int _filterIndex; // 0: Все, 1: Базовые, 2: Изолирующие

    [ObservableProperty]
    private MuscleGroup _selectedMuscleGroup = MuscleGroup.None;

    [ObservableProperty]
    private bool _hasExercises;

    [ObservableProperty]
    private bool _hasNoExercises;

    [ObservableProperty]
    private bool _hasLoadError;

    [ObservableProperty]
    private string _loadErrorMessage = string.Empty;

    [ObservableProperty]
    private string _countText = string.Empty;

    public bool IsAllFilter => FilterIndex == 0;
    public bool IsCompoundFilter => FilterIndex == 1;
    public bool IsIsolationFilter => FilterIndex == 2;

    private void InitializeMuscleGroupFilters()
    {
        MuscleGroupFilters.Clear();
        foreach (var group in Enum.GetValues<MuscleGroup>().OrderBy(g => (int)g))
        {
            MuscleGroupFilters.Add(new MuscleGroupFilterItem
            {
                Group = group,
                DisplayName = group == MuscleGroup.None ? "Все мышцы" : group.ToShortDisplayText(),
                IsSelected = group == MuscleGroup.None
            });
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        if (_isDisposed) return;

        var cts = new CancellationTokenSource();
        CancellationTokenSource? oldCts;
        lock (_searchCtsLock)
        {
            oldCts = _searchCts;
            _searchCts = cts;
        }
        oldCts?.Cancel();

        DebounceSearchAsync(cts).SafeFireAndForget(context: "ExercisesViewModel.DebounceSearch");
    }

    private async Task DebounceSearchAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(250, cts.Token);
            if (!cts.IsCancellationRequested && !_isDisposed)
            {
                await MainThread.InvokeOnMainThreadAsync(() => LoadAsync(cts.Token));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ExercisesViewModel] Search debounce error: {ex}");
        }
        finally
        {
            lock (_searchCtsLock)
            {
                if (ReferenceEquals(_searchCts, cts))
                {
                    _searchCts = null;
                }
            }
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        UnsubscribeThemeEvents();
        CancelPendingSearch();
        Interlocked.Increment(ref _loadRequestId);
    }

    [RelayCommand]
    public void SelectFilter(string indexStr)
    {
        if (int.TryParse(indexStr, out var idx) && idx >= 0 && idx <= 2)
        {
            FilterIndex = idx;
            OnPropertyChanged(nameof(IsAllFilter));
            OnPropertyChanged(nameof(IsCompoundFilter));
            OnPropertyChanged(nameof(IsIsolationFilter));
            LoadAsync().SafeFireAndForget(context: "ExercisesViewModel.SelectFilter");
        }
    }

    [RelayCommand]
    public void SelectMuscleGroup(MuscleGroupFilterItem filterItem)
    {
        if (filterItem == null) return;

        // Если повторно нажимаем на уже выбранную категорию (кроме "Все мышцы"), сбрасываем на "Все"
        if (filterItem.Group != MuscleGroup.None && SelectedMuscleGroup == filterItem.Group)
        {
            SelectedMuscleGroup = MuscleGroup.None;
        }
        else
        {
            SelectedMuscleGroup = filterItem.Group;
        }

        foreach (var item in MuscleGroupFilters)
        {
            item.IsSelected = item.Group == SelectedMuscleGroup;
        }

        LoadAsync().SafeFireAndForget(context: "ExercisesViewModel.SelectMuscleGroup");
    }

    [RelayCommand]
    public void LoadMoreExercises()
    {
        if (_loadedCount >= _allFilteredExercises.Count) return;

        var countToTake = Math.Min(PageSize, _allFilteredExercises.Count - _loadedCount);
        for (int i = 0; i < countToTake; i++)
        {
            Exercises.Add(_allFilteredExercises[_loadedCount + i]);
        }
        _loadedCount += countToTake;
    }

    [RelayCommand]
    public Task LoadAsync() => LoadAsync(CancellationToken.None);

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (_isDisposed || cancellationToken.IsCancellationRequested) return;

        var requestId = Interlocked.Increment(ref _loadRequestId);
        HasLoadError = false;
        LoadErrorMessage = string.Empty;

        try
        {
            ExerciseType? typeFilter = FilterIndex switch
            {
                1 => ExerciseType.Compound,
                2 => ExerciseType.Isolation,
                _ => null
            };

            var items = await _repository.GetAllAsync(SearchText, SelectedMuscleGroup, typeFilter);
            if (_isDisposed || cancellationToken.IsCancellationRequested || requestId != _loadRequestId) return;

            _allFilteredExercises.Clear();
            foreach (var e in items)
            {
                var hasMuscleGroup = e.MuscleGroup != MuscleGroup.None;
                var muscleGroupText = hasMuscleGroup ? e.MuscleGroup.ToDisplayText() : string.Empty;
                var secondaryText = e.SecondaryMuscleGroup.HasValue ? e.SecondaryMuscleGroup.Value.ToDisplayText() : null;

                _allFilteredExercises.Add(new ExerciseListItem(
                    e.Id,
                    e.Name,
                    e.Type.ToDisplayText(),
                    e.Type == ExerciseType.Compound,
                    muscleGroupText,
                    hasMuscleGroup,
                    !hasMuscleGroup,
                    secondaryText));
            }

            Exercises.Clear();
            _loadedCount = Math.Min(PageSize, _allFilteredExercises.Count);
            for (int i = 0; i < _loadedCount; i++)
            {
                Exercises.Add(_allFilteredExercises[i]);
            }

            HasExercises = _allFilteredExercises.Count > 0;
            HasNoExercises = !HasExercises;
            CountText = $"Всего: {_allFilteredExercises.Count}";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (requestId == _loadRequestId && !_isDisposed)
            {
                System.Diagnostics.Debug.WriteLine($"[ExercisesViewModel] LoadAsync error: {ex}");
                HasLoadError = true;
                LoadErrorMessage = ShellUiHelper.FormatLoadErrorMessage(ex, "Не удалось загрузить упражнения.");
            }
        }
    }

    [RelayCommand]
    private Task AddAsync() =>
        ShellUiHelper.SafeGoToAsync(nameof(ExerciseEditPage), gate: _navigationGate, context: "ExercisesViewModel.Add");

    [RelayCommand]
    private Task OpenRecordsAsync() =>
        ShellUiHelper.SafeGoToAsync(nameof(PersonalRecordsPage), gate: _navigationGate, context: "ExercisesViewModel.OpenRecords");

    [RelayCommand]
    private Task OpenAsync(ExerciseListItem? item)
    {
        if (item == null) return Task.CompletedTask;
        return ShellUiHelper.SafeGoToAsync(
            $"{nameof(ExerciseDetailPage)}?id={item.Id}",
            gate: _navigationGate,
            context: "ExercisesViewModel.Open");
    }
}
