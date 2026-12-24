using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Myonic.Core.Async;
using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Programs;
using Myonic.Core.Repositories;
using Myonic.Core.Services;
using Myonic.Services;

namespace Myonic.ViewModels;

public sealed class TexasDayPreviewItem
{
    public string Title { get; init; } = string.Empty;
    public IReadOnlyList<TexasExercisePlan> Exercises { get; init; } = [];
}

public partial class TexasMethodViewModel : ObservableObject, IQueryAttributable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ITexasMethodProgramBuilder _programBuilder;
    private readonly IProgramCycleRepository? _cycleRepository;
    private readonly AsyncExecutionGate _saveGate = new();
    private readonly AsyncExecutionGate _navigationGate = new();
    private IReadOnlyList<TexasWeekPlan> _generatedWeeks = [];
    private bool _isUpdatingSelection;
    private int? _editingProgramId;

    public TexasMethodViewModel(
        ITexasMethodProgramBuilder programBuilder,
        IProgramCycleRepository? cycleRepository = null)
    {
        _programBuilder = programBuilder;
        _cycleRepository = cycleRepository;
        SelectedAuxPull = TexasMethodOptions.DefaultAuxPull;
        SelectedAuxBack = TexasMethodOptions.DefaultAuxBack;
        SelectedAuxVertPress = TexasMethodOptions.DefaultAuxVertPress;
        SelectedAuxCore = TexasMethodOptions.DefaultAuxCore;
        AuxArmsText = TexasMethodOptions.DefaultAuxArms;

        RecalculatePreview();
    }

    public IReadOnlyList<string> AuxPullOptions => TexasMethodOptions.AuxPullOptions;
    public IReadOnlyList<string> AuxBackOptions => TexasMethodOptions.AuxBackOptions;
    public IReadOnlyList<string> AuxVertPressOptions => TexasMethodOptions.AuxVertPressOptions;
    public IReadOnlyList<string> AuxCoreOptions => TexasMethodOptions.AuxCoreOptions;

    public string PlateauProtocolText => TexasMethodEngine.PlateauProtocolSummary;

    [ObservableProperty]
    private string _squat5PmText = "120";

    [ObservableProperty]
    private string _bench5PmText = "90";

    [ObservableProperty]
    private string _deadlift5PmText = "140";

    [ObservableProperty]
    private string _selectedAuxPull = TexasMethodOptions.DefaultAuxPull;

    [ObservableProperty]
    private string _auxArmsText = TexasMethodOptions.DefaultAuxArms;

    [ObservableProperty]
    private string _selectedAuxBack = TexasMethodOptions.DefaultAuxBack;

    [ObservableProperty]
    private string _selectedAuxVertPress = TexasMethodOptions.DefaultAuxVertPress;

    [ObservableProperty]
    private string _selectedAuxCore = TexasMethodOptions.DefaultAuxCore;

    [ObservableProperty]
    private bool _includePeakingBlock;

    [ObservableProperty]
    private bool _isAccessoryExpanded;

    [ObservableProperty]
    private bool _isPlateauExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCreatingNew))]
    private bool _isEditingExisting;

    public bool IsCreatingNew => !IsEditingExisting;

    [ObservableProperty]
    private int _selectedWeekIndex;

    [ObservableProperty]
    private string _selectedPhaseText = string.Empty;

    [ObservableProperty]
    private string _addButtonText = "Создать программу «Техасский метод»";

    [ObservableProperty]
    private bool _hasValidationError;

    [ObservableProperty]
    private string _validationErrorText = string.Empty;

    [ObservableProperty]
    private bool _isSaving;

    public ObservableCollection<string> WeekLabels { get; } = [];
    public ObservableCollection<TexasDayPreviewItem> SelectedWeekDays { get; } = [];

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (_cycleRepository == null) return;

        try
        {
            if (query.TryGetValue("programId", out var rawId) &&
                int.TryParse(rawId?.ToString(), out var programId) &&
                programId > 0)
            {
                await LoadExistingCycleAsync(programId);
            }
            else
            {
                // Если программа «Техасский метод» уже существует, открываем её на редактирование,
                // чтобы не создавать дубли в списке программ
                var cycles = await _cycleRepository.GetAllByProgramIdAsync();
                var existing = cycles.Values.FirstOrDefault(c => c.CycleType == ProgramCycle.TexasMethodType);
                if (existing != null)
                {
                    await LoadExistingCycleAsync(existing.ProgramId);
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[TexasMethodViewModel] ApplyQueryAttributes error: {ex}");
        }
    }

    private async Task LoadExistingCycleAsync(int programId)
    {
        if (_cycleRepository == null) return;

        var cycle = await _cycleRepository.GetByProgramIdAsync(programId);
        if (cycle == null || cycle.CycleType != ProgramCycle.TexasMethodType) return;

        _editingProgramId = programId;
        IsEditingExisting = true;
        var options = JsonSerializer.Deserialize<TexasMethodOptions>(cycle.ConfigJson, JsonOptions);
        if (options != null)
        {
            _isUpdatingSelection = true;
            try
            {
                Squat5PmText = options.Squat5Pm.ToString("0.#", CultureInfo.InvariantCulture);
                Bench5PmText = options.Bench5Pm.ToString("0.#", CultureInfo.InvariantCulture);
                Deadlift5PmText = options.Deadlift5Pm.ToString("0.#", CultureInfo.InvariantCulture);
                SelectedAuxPull = string.IsNullOrWhiteSpace(options.AuxPull) ? TexasMethodOptions.DefaultAuxPull : options.AuxPull;
                AuxArmsText = string.IsNullOrWhiteSpace(options.AuxArms) ? TexasMethodOptions.DefaultAuxArms : options.AuxArms;
                SelectedAuxBack = string.IsNullOrWhiteSpace(options.AuxBack) ? TexasMethodOptions.DefaultAuxBack : options.AuxBack;
                SelectedAuxVertPress = string.IsNullOrWhiteSpace(options.AuxVertPress) ? TexasMethodOptions.DefaultAuxVertPress : options.AuxVertPress;
                SelectedAuxCore = string.IsNullOrWhiteSpace(options.AuxCore) ? TexasMethodOptions.DefaultAuxCore : options.AuxCore;
                IncludePeakingBlock = options.IncludePeakingBlock;
            }
            finally
            {
                _isUpdatingSelection = false;
            }
        }

        RecalculatePreview();
        var targetIndex = Math.Clamp(cycle.CurrentWeekIndex - 1, 0, Math.Max(0, _generatedWeeks.Count - 1));
        SelectedWeekIndex = targetIndex;
        UpdateSelectedWeekPreview();
    }

    partial void OnSquat5PmTextChanged(string value) { if (!_isUpdatingSelection) RecalculatePreview(); }
    partial void OnBench5PmTextChanged(string value) { if (!_isUpdatingSelection) RecalculatePreview(); }
    partial void OnDeadlift5PmTextChanged(string value) { if (!_isUpdatingSelection) RecalculatePreview(); }
    partial void OnSelectedAuxPullChanged(string value) { if (!_isUpdatingSelection) RecalculatePreview(); }
    partial void OnAuxArmsTextChanged(string value) { if (!_isUpdatingSelection) RecalculatePreview(); }
    partial void OnSelectedAuxBackChanged(string value) { if (!_isUpdatingSelection) RecalculatePreview(); }
    partial void OnSelectedAuxVertPressChanged(string value) { if (!_isUpdatingSelection) RecalculatePreview(); }
    partial void OnSelectedAuxCoreChanged(string value) { if (!_isUpdatingSelection) RecalculatePreview(); }
    partial void OnIncludePeakingBlockChanged(bool value) { if (!_isUpdatingSelection) RecalculatePreview(); }

    partial void OnSelectedWeekIndexChanged(int value)
    {
        if (!_isUpdatingSelection)
        {
            UpdateSelectedWeekPreview();
        }
    }

    [RelayCommand]
    private void ToggleAccessory() => IsAccessoryExpanded = !IsAccessoryExpanded;

    [RelayCommand]
    private void TogglePlateau() => IsPlateauExpanded = !IsPlateauExpanded;

    [RelayCommand]
    public Task CreateProgramAsync()
    {
        return _saveGate.TryRunAsync(async () =>
        {
            if (!TryBuildOptions(out var options, out var error))
            {
                await ShellUiHelper.SafeDisplayAlertAsync("Проверьте данные", error);
                return;
            }

            if (_generatedWeeks.Count == 0)
            {
                RecalculatePreview();
            }

            var isUpdatingExisting = _editingProgramId.HasValue && _editingProgramId.Value > 0;
            var startWeekIndex = isUpdatingExisting
                ? _generatedWeeks[Math.Clamp(SelectedWeekIndex, 0, Math.Max(0, _generatedWeeks.Count - 1))].Index
                : 1;
            var selectedWeek = _generatedWeeks.First(w => w.Index == startWeekIndex);

            IsSaving = true;
            try
            {
                await _programBuilder.CreateOrUpdateCycleProgramAsync(
                    options,
                    startWeekIndex,
                    _editingProgramId);

                WeakReferenceMessenger.Default.Send(
                    new DataChangedMessage(DataChangeKind.Programs | DataChangeKind.Schedule));

                var title = isUpdatingExisting ? "План цикла обновлён" : "Программа создана";
                var msg = isUpdatingExisting
                    ? $"«Техасский метод» обновлён и установлен на «{selectedWeek.DisplayLabel}».\nПереключать недели можно прямо в карточке программы."
                    : $"Создана единая программа «Техасский метод» ({_generatedWeeks.Count} нед., старт: «{selectedWeek.DisplayLabel}»).\nВеса следующих недель будут переключаться внутри этой же программы без дублей.";

                await ShellUiHelper.SafeDisplayAlertAsync(title, msg);
                await ShellUiHelper.SafeGoToAsync("..", gate: _navigationGate);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TexasMethodViewModel] CreateProgramAsync error: {ex}");
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось сохранить программу: {ex.Message}");
            }
            finally
            {
                IsSaving = false;
            }
        });
    }

    private bool TryBuildOptions(out TexasMethodOptions options, out string errorMessage)
    {
        options = new TexasMethodOptions();
        errorMessage = string.Empty;

        if (!NumberParsingHelper.TryParseDouble(Squat5PmText, out var squat) ||
            squat < TexasMethodOptions.MinFivePmKg || squat > TexasMethodOptions.MaxFivePmKg)
        {
            errorMessage = $"Введите корректный 5ПМ для приседаний ({TexasMethodOptions.MinFivePmKg:0}–{TexasMethodOptions.MaxFivePmKg:0} кг).";
            return false;
        }

        if (!NumberParsingHelper.TryParseDouble(Bench5PmText, out var bench) ||
            bench < TexasMethodOptions.MinFivePmKg || bench > TexasMethodOptions.MaxFivePmKg)
        {
            errorMessage = $"Введите корректный 5ПМ для жима лёжа ({TexasMethodOptions.MinFivePmKg:0}–{TexasMethodOptions.MaxFivePmKg:0} кг).";
            return false;
        }

        if (!NumberParsingHelper.TryParseDouble(Deadlift5PmText, out var deadlift) ||
            deadlift < TexasMethodOptions.MinFivePmKg || deadlift > TexasMethodOptions.MaxFivePmKg)
        {
            errorMessage = $"Введите корректный 5ПМ для становой тяги ({TexasMethodOptions.MinFivePmKg:0}–{TexasMethodOptions.MaxFivePmKg:0} кг).";
            return false;
        }

        options = new TexasMethodOptions
        {
            Squat5Pm = squat,
            Bench5Pm = bench,
            Deadlift5Pm = deadlift,
            AuxPull = SelectedAuxPull,
            AuxArms = AuxArmsText,
            AuxBack = SelectedAuxBack,
            AuxVertPress = SelectedAuxVertPress,
            AuxCore = SelectedAuxCore,
            IncludePeakingBlock = IncludePeakingBlock
        };
        return true;
    }

    private void RecalculatePreview()
    {
        if (!TryBuildOptions(out var options, out var error))
        {
            HasValidationError = true;
            ValidationErrorText = error;
            return;
        }

        HasValidationError = false;
        ValidationErrorText = string.Empty;

        var previousIndex = SelectedWeekIndex;
        _generatedWeeks = TexasMethodEngine.GenerateCycle(options);

        _isUpdatingSelection = true;
        try
        {
            if (WeekLabels.Count != _generatedWeeks.Count)
            {
                WeekLabels.Clear();
                foreach (var w in _generatedWeeks)
                {
                    WeekLabels.Add(w.DisplayLabel);
                }
            }

            SelectedWeekIndex = Math.Clamp(previousIndex, 0, Math.Max(0, _generatedWeeks.Count - 1));
        }
        finally
        {
            _isUpdatingSelection = false;
        }

        UpdateSelectedWeekPreview();
    }

    private void UpdateSelectedWeekPreview()
    {
        SelectedWeekDays.Clear();
        if (_generatedWeeks.Count == 0) return;

        var safeIdx = Math.Clamp(SelectedWeekIndex, 0, _generatedWeeks.Count - 1);
        var week = _generatedWeeks[safeIdx];

        SelectedPhaseText = week.PhaseDescription;
        AddButtonText = _editingProgramId.HasValue
            ? $"Сохранить и применить «{week.DisplayLabel}»"
            : "Создать программу «Техасский метод»";

        SelectedWeekDays.Add(new TexasDayPreviewItem { Title = week.Day1.Title, Exercises = week.Day1.Exercises });
        SelectedWeekDays.Add(new TexasDayPreviewItem { Title = week.Day2.Title, Exercises = week.Day2.Exercises });
        SelectedWeekDays.Add(new TexasDayPreviewItem { Title = week.Day3.Title, Exercises = week.Day3.Exercises });
    }
}
