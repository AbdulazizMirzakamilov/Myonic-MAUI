using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Services;

namespace Myonic.ViewModels;

public partial class ExerciseEditViewModel : ObservableObject, IQueryAttributable
{
    private readonly IExerciseRepository _repository;
    private Exercise? _exercise;   // null = создаём новое
    private bool _isBusy;

    public ExerciseEditViewModel(IExerciseRepository repository) => _repository = repository;

    // Порядок совпадает с enum ExerciseType: Compound = 0, Isolation = 1
    public IReadOnlyList<string> TypeOptions { get; } = ["Базовое", "Изолирующее"];

    public IReadOnlyList<string> MuscleGroupOptions { get; } = Enum
        .GetValues<MuscleGroup>()
        .OrderBy(g => (int)g)
        .Select(g => g.ToDisplayText())
        .ToArray();

    public IReadOnlyList<string> SecondaryMuscleGroupOptions { get; } = Enum
        .GetValues<MuscleGroup>()
        .OrderBy(g => (int)g)
        .Select(g => g == MuscleGroup.None ? "Нет" : g.ToDisplayText())
        .ToArray();

    [ObservableProperty] private string _title = "Новое упражнение";
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string? _description;
    [ObservableProperty] private string? _notes;
    [ObservableProperty] private int _typeIndex;
    [ObservableProperty] private int _muscleGroupIndex;
    [ObservableProperty] private int _secondaryMuscleGroupIndex;
    [ObservableProperty] private bool _canDelete;

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        try
        {
            if (!query.TryGetValue("id", out var value) || !int.TryParse(value?.ToString(), out var id))
                return;

            _exercise = await _repository.GetByIdAsync(id);
            if (_exercise is null) return;

            Title = "Редактирование";
            Name = _exercise.Name;
            Description = _exercise.Description;
            Notes = _exercise.Notes;
            TypeIndex = (int)_exercise.Type;
            MuscleGroupIndex = (int)_exercise.MuscleGroup;
            SecondaryMuscleGroupIndex = _exercise.SecondaryMuscleGroup.HasValue ? (int)_exercise.SecondaryMuscleGroup.Value : 0;
            CanDelete = true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ExerciseEditViewModel] ApplyQueryAttributes error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось загрузить упражнение: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (_isBusy) return;
        if (string.IsNullOrWhiteSpace(Name))
        {
            await Shell.Current.DisplayAlertAsync("Ошибка", "Введите название упражнения.", "OK");
            return;
        }

        _isBusy = true;
        try
        {
            var primaryMg = (MuscleGroup)MuscleGroupIndex;
            var secondaryMg = SecondaryMuscleGroupIndex > 0 ? (MuscleGroup?)SecondaryMuscleGroupIndex : null;

            if (_exercise is null)
            {
                await _repository.AddAsync(new Exercise
                {
                    Name = Name,
                    Description = Description,
                    Notes = Notes,
                    Type = (ExerciseType)TypeIndex,
                    MuscleGroup = primaryMg,
                    SecondaryMuscleGroup = secondaryMg
                });
            }
            else
            {
                _exercise.Name = Name;
                _exercise.Description = Description;
                _exercise.Notes = Notes;
                _exercise.Type = (ExerciseType)TypeIndex;
                _exercise.MuscleGroup = primaryMg;
                _exercise.SecondaryMuscleGroup = secondaryMg;
                await _repository.UpdateAsync(_exercise);
            }

            await ShellUiHelper.SafeGoToAsync("..");
        }
        catch (InvalidOperationException ex)   // дубликат названия
        {
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", ex.Message);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ExerciseEditViewModel] SaveAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось сохранить упражнение: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_exercise is null || _isBusy) return;
        _isBusy = true;
        try
        {
            var confirmed = await ShellUiHelper.SafeDisplayConfirmAsync(
                "Удалить упражнение", $"Удалить «{_exercise.Name}»?", "Удалить", "Отмена");
            if (!confirmed) return;

            var result = await _repository.RemoveAsync(_exercise.Id);
            if (result == ExerciseRemoval.Archived)
            {
                await ShellUiHelper.SafeDisplayAlertAsync(
                    "Упражнение скрыто",
                    "Оно есть в программах или истории, поэтому скрыто из списка. История сохранена.");
            }

            await ShellUiHelper.SafeGoToAsync("..");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ExerciseEditViewModel] DeleteAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось удалить упражнение: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
        }
    }
}
