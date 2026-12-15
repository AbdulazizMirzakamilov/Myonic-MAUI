using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Services;

namespace Myonic.ViewModels;

public partial class ProgramEditViewModel : ObservableObject, IQueryAttributable
{
    private readonly ITrainingProgramRepository _repository;
    private TrainingProgram? _program;
    private bool _isBusy;

    public ProgramEditViewModel(ITrainingProgramRepository repository)
    {
        _repository = repository;
    }

    [ObservableProperty] private string _title = "Новая программа";
    [ObservableProperty] private string _saveButtonText = "Создать программу";
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string? _description;
    [ObservableProperty] private bool _isExisting;

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        try
        {
            if (!query.TryGetValue("id", out var value) || !int.TryParse(value?.ToString(), out var id))
                return;

            _program = await _repository.GetProgramAsync(id);
            if (_program is null) return;

            Title = "Редактировать программу";
            SaveButtonText = "Сохранить";
            Name = _program.Name;
            Description = _program.Description;
            IsExisting = true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramEditViewModel] ApplyQueryAttributes error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось загрузить программу: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (_isBusy) return;
        if (string.IsNullOrWhiteSpace(Name))
        {
            await Shell.Current.DisplayAlertAsync("Ошибка", "Введите название программы.", "OK");
            return;
        }

        _isBusy = true;
        try
        {
            if (_program is null)
            {
                var id = await _repository.AddProgramAsync(
                    new TrainingProgram { Name = Name, Description = Description });

                ProgramsViewModel.SavePreferredProgramId(id);
            }
            else
            {
                _program.Name = Name;
                _program.Description = Description;
                await _repository.UpdateProgramAsync(_program);
                ProgramsViewModel.SavePreferredProgramId(_program.Id);
            }

            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataChangeKind.Programs | DataChangeKind.Schedule));
            await ShellUiHelper.SafeGoToAsync("..");
        }
        catch (InvalidOperationException ex)
        {
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", ex.Message);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramEditViewModel] SaveAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось сохранить программу: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_program is null || _isBusy) return;

        _isBusy = true;
        try
        {
            var confirmed = await ShellUiHelper.SafeDisplayConfirmAsync(
                "Удалить программу",
                $"Удалить «{_program.Name}»? Все тренировочные дни в ней будут удалены, история тренировок сохранится.",
                "Удалить", "Отмена");
            if (!confirmed) return;

            await _repository.DeleteProgramAsync(_program.Id);
            ProgramsViewModel.ClearPreferredProgramId();
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataChangeKind.Programs | DataChangeKind.Schedule));
            await ShellUiHelper.SafeGoToAsync("..");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramEditViewModel] DeleteAsync error: {ex}");
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось удалить программу: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
        }
    }
}
