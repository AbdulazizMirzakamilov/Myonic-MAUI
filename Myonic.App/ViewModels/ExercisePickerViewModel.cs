using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Models;
using Myonic.Core.Repositories;

namespace Myonic.ViewModels;

public sealed class ExercisePickerDisplayItem
{
    public Exercise Exercise { get; init; } = null!;
    public string Name => Exercise.Name;
    public string MuscleGroupText => Exercise.MuscleGroup != MuscleGroup.None ? Exercise.MuscleGroup.ToDisplayText() : string.Empty;
    public bool HasMuscleGroup => Exercise.MuscleGroup != MuscleGroup.None;
    public string TypeText => Exercise.Type == ExerciseType.Compound ? "Базовое" : "Изолирующее";
}

public partial class ExercisePickerViewModel : ObservableObject
{
    private const int PageSize = 30;
    private readonly IExerciseRepository _repository;
    private IReadOnlyList<Exercise> _allExercises = [];
    private readonly List<ExercisePickerDisplayItem> _allFilteredPickerItems = [];
    private int _loadedPickerCount;
    private bool _isClosing;
    internal bool IsClosing => _isClosing;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private MuscleGroup _selectedMuscleGroup = MuscleGroup.None;

    public ObservableCollection<ExercisePickerDisplayItem> FilteredExercises { get; } = [];
    public ObservableCollection<MuscleGroupFilterItem> MuscleGroupFilters { get; } = [];

    public Func<Exercise, Task>? ExerciseSelectedAsync { get; set; }
    public event Action<Exercise>? ExerciseSelected;

    public ExercisePickerViewModel(IExerciseRepository repository)
    {
        _repository = repository;
        InitializeMuscleGroupFilters();
    }

    private void InitializeMuscleGroupFilters()
    {
        MuscleGroupFilters.Clear();
        foreach (var group in Enum.GetValues<MuscleGroup>().OrderBy(g => (int)g))
        {
            MuscleGroupFilters.Add(new MuscleGroupFilterItem
            {
                Group = group,
                DisplayName = group == MuscleGroup.None ? "Все" : group.ToShortDisplayText(),
                IsSelected = group == MuscleGroup.None
            });
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        _allExercises = await _repository.GetAllAsync();
        ApplyFilter();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    [RelayCommand]
    public void SelectMuscleGroup(MuscleGroupFilterItem filterItem)
    {
        if (filterItem == null) return;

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

        ApplyFilter();
    }

    [RelayCommand]
    public void LoadMoreExercises()
    {
        if (_loadedPickerCount >= _allFilteredPickerItems.Count) return;

        var countToTake = Math.Min(PageSize, _allFilteredPickerItems.Count - _loadedPickerCount);
        for (int i = 0; i < countToTake; i++)
        {
            FilteredExercises.Add(_allFilteredPickerItems[_loadedPickerCount + i]);
        }
        _loadedPickerCount += countToTake;
    }

    private void ApplyFilter()
    {
        var query = SearchText?.Trim() ?? string.Empty;
        var filtered = _allExercises
            .Where(e => (string.IsNullOrWhiteSpace(query) ||
                         e.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)) &&
                        (SelectedMuscleGroup == MuscleGroup.None ||
                         e.MuscleGroup == SelectedMuscleGroup ||
                         e.SecondaryMuscleGroup == SelectedMuscleGroup))
            .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        _allFilteredPickerItems.Clear();
        foreach (var ex in filtered)
            _allFilteredPickerItems.Add(new ExercisePickerDisplayItem { Exercise = ex });

        FilteredExercises.Clear();
        _loadedPickerCount = Math.Min(PageSize, _allFilteredPickerItems.Count);
        for (int i = 0; i < _loadedPickerCount; i++)
        {
            FilteredExercises.Add(_allFilteredPickerItems[i]);
        }
    }

    [RelayCommand]
    public async Task SelectExerciseAsync(ExercisePickerDisplayItem item)
    {
        if (_isClosing || item?.Exercise == null) return;
        _isClosing = true;

        try
        {
            var exercise = item.Exercise;
            var callbackAsync = ExerciseSelectedAsync;
            var callback = ExerciseSelected;
            ClearCallbacks();

            await Shell.Current.Navigation.PopModalAsync();

            if (callbackAsync != null)
            {
                await callbackAsync.Invoke(exercise);
            }
            else
            {
                callback?.Invoke(exercise);
            }
        }
        finally
        {
            _isClosing = false;
        }
    }

    [RelayCommand]
    public async Task CancelAsync()
    {
        if (_isClosing) return;
        _isClosing = true;
        try
        {
            ClearCallbacks();
            await Shell.Current.Navigation.PopModalAsync();
        }
        finally
        {
            _isClosing = false;
        }
    }

    public void ClearCallbacks()
    {
        ExerciseSelectedAsync = null;
        ExerciseSelected = null;
    }
}
