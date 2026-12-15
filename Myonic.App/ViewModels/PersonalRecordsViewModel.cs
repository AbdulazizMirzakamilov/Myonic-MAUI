using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Async;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public sealed class ExerciseGroupedRecords
{
    public int ExerciseId { get; init; }
    public string ExerciseName { get; init; } = string.Empty;
    public List<PersonalRecordItem> Records { get; init; } = [];
}

public partial class PersonalRecordsViewModel : ObservableObject
{
    private const int PageSize = 15;
    private readonly IPersonalRecordRepository _prRepo;
    private readonly IExerciseRepository _exerciseRepo;
    private readonly AsyncExecutionGate _navigationGate = new();
    private List<ExerciseGroupedRecords> _allGroupedRecords = [];
    private int _loadedGroupsCount;
    private bool _isBusy;

    public ObservableCollection<ExerciseGroupedRecords> GroupedRecords { get; } = [];

    [ObservableProperty]
    private bool _hasRecords;

    [ObservableProperty]
    private bool _hasNoRecords = true;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasLoadError;

    [ObservableProperty]
    private string _loadErrorMessage = string.Empty;

    public PersonalRecordsViewModel(
        IPersonalRecordRepository prRepo,
        IExerciseRepository exerciseRepo)
    {
        _prRepo = prRepo;
        _exerciseRepo = exerciseRepo;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        HasLoadError = false;
        LoadErrorMessage = string.Empty;
        try
        {
            var records = await _prRepo.GetAllAsync();
            _allGroupedRecords = records
                .GroupBy(r => new { r.ExerciseId, r.ExerciseName })
                .Select(g => new ExerciseGroupedRecords
                {
                    ExerciseId = g.Key.ExerciseId,
                    ExerciseName = g.Key.ExerciseName,
                    Records = g.OrderBy(r => r.Type).ThenByDescending(r => r.AchievedAt).ToList()
                })
                .OrderBy(g => g.ExerciseName)
                .ToList();

            GroupedRecords.Clear();
            _loadedGroupsCount = 0;
            LoadMoreRecords();

            HasRecords = _allGroupedRecords.Count > 0;
            HasNoRecords = !HasRecords;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[PersonalRecordsViewModel] LoadAsync error: {ex}");
            HasLoadError = true;
            LoadErrorMessage = ShellUiHelper.FormatLoadErrorMessage(ex, "Не удалось загрузить рекорды.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public void LoadMoreRecords()
    {
        if (_loadedGroupsCount >= _allGroupedRecords.Count) return;

        int end = Math.Min(_loadedGroupsCount + PageSize, _allGroupedRecords.Count);
        for (int i = _loadedGroupsCount; i < end; i++)
        {
            GroupedRecords.Add(_allGroupedRecords[i]);
        }
        _loadedGroupsCount = end;
    }

    [RelayCommand]
    public async Task AddManualRecordAsync()
    {
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            var exercises = await _exerciseRepo.GetAllAsync();
            if (exercises.Count == 0)
            {
                await Shell.Current.DisplayAlertAsync("Внимание", "Сначала создайте хотя бы одно упражнение.", "OK");
                return;
            }

            var names = exercises.Select(e => e.Name).ToArray();
            var selectedName = await ShellUiHelper.SafeDisplayActionSheetAsync(
                "Выберите упражнение для рекорда",
                "Отмена",
                null,
                names);

            if (string.IsNullOrEmpty(selectedName) || selectedName == "Отмена") return;

            var exercise = exercises.First(e => e.Name == selectedName);
            if (await PersonalRecordPromptHelper.PromptAndAddRecordAsync(_prRepo, exercise.Id, exercise.Name, showSuccessAlert: true))
            {
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[PersonalRecordsViewModel] AddManualRecordAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось сохранить рекорд: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
        }
    }

    [RelayCommand]
    public Task OpenExerciseDetailAsync(ExerciseGroupedRecords? group)
    {
        if (group == null) return Task.CompletedTask;
        return ShellUiHelper.SafeGoToAsync(
            $"{nameof(ExerciseDetailPage)}?id={group.ExerciseId}",
            gate: _navigationGate,
            context: "PersonalRecordsViewModel.OpenExerciseDetail");
    }

    [RelayCommand]
    public async Task DeleteRecordAsync(PersonalRecordItem record)
    {
        if (record == null || _isBusy) return;
        _isBusy = true;
        try
        {
            if (await PersonalRecordPromptHelper.ConfirmAndDeleteRecordAsync(_prRepo, record, includeExerciseName: true))
            {
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[PersonalRecordsViewModel] DeleteRecordAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось удалить рекорд: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
        }
    }
}
