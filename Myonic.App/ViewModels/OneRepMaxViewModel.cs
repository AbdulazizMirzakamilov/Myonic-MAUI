using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Calculators;
using Myonic.Core.Formatting;
using Myonic.Services;

namespace Myonic.ViewModels;

public sealed class FormulaResultItem
{
    public string FormulaName { get; init; } = string.Empty;
    public string ValueText { get; init; } = string.Empty;
}

public partial class OneRepMaxViewModel : ObservableObject, IHasActiveWorkoutTracker
{
    public const double MinWeight = 1.0;
    public const double MaxWeight = 500.0;

    public IActiveWorkoutTracker? ActiveWorkoutTracker { get; }

    public OneRepMaxViewModel(Myonic.Services.IActiveWorkoutTracker? activeWorkoutTracker = null)
    {
        ActiveWorkoutTracker = activeWorkoutTracker;
    }

    // --- 1RM Calculation ---
    [ObservableProperty]
    private string _weightText = string.Empty;

    [ObservableProperty]
    private int _selectedRepsIndex = 4; // 5 reps by default

    [ObservableProperty]
    private string _averageText = "–";

    [ObservableProperty]
    private bool _hasResult;

    [ObservableProperty]
    private bool _isLowAccuracy;

    [ObservableProperty]
    private string? _errorMessage;

    public List<int> RepOptions { get; } = Enumerable.Range(1, 12).ToList();
    public ObservableCollection<FormulaResultItem> FormulaResults { get; } = [];

    // --- Percentage Calculation ---
    [ObservableProperty]
    private string _percentWeightText = string.Empty;

    [ObservableProperty]
    private string _percentageText = string.Empty;

    [ObservableProperty]
    private string? _percentResultText;

    [ObservableProperty]
    private string? _percentDetailText;

    [ObservableProperty]
    private bool _hasPercentResult;

    private readonly Myonic.Core.Async.AsyncExecutionGate _calcGate = new();

    [RelayCommand]
    public Task CalculateAsync()
    {
        return _calcGate.TryRunAsync(async () =>
        {
            ErrorMessage = null;

            if (!NumberParsingHelper.TryParseDouble(WeightText, out var weight))
            {
                HasResult = false;
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", "Введите числовое значение веса.");
                return;
            }

            if (weight < MinWeight || weight > MaxWeight)
            {
                HasResult = false;
                await ShellUiHelper.SafeDisplayAlertAsync("Ограничение по весу", $"Вес должен быть в диапазоне от {MinWeight:0} до {MaxWeight:0} кг.");
                return;
            }

            var reps = SelectedRepsIndex >= 0 && SelectedRepsIndex < RepOptions.Count
                ? RepOptions[SelectedRepsIndex]
                : 5;

            try
            {
                var result = OneRepMaxCalculator.Calculate(weight, reps);

                FormulaResults.Clear();
                foreach (var kvp in result.ByFormula)
                {
                    FormulaResults.Add(new FormulaResultItem
                    {
                        FormulaName = GetFormulaDisplayName(kvp.Key),
                        ValueText = $"{kvp.Value:0.#} кг"
                    });
                }

                var roundedAverage = OneRepMaxCalculator.RoundToPlateStep(result.Average, 2.5);
                AverageText = $"{roundedAverage:0.#} кг";
                IsLowAccuracy = result.IsLowAccuracy;
                HasResult = true;
            }
            catch (Exception ex)
            {
                HasResult = false;
                await Myonic.Services.ShellUiHelper.SafeDisplayAlertAsync("Ошибка", ex.Message);
            }
        });
    }

    [RelayCommand]
    public Task CalculatePercentageAsync()
    {
        return _calcGate.TryRunAsync(async () =>
        {
            if (!NumberParsingHelper.TryParseDouble(PercentWeightText, out var weight))
            {
                HasPercentResult = false;
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", "Введите базовый вес для расчёта процентов.");
                return;
            }

            if (weight < MinWeight || weight > MaxWeight)
            {
                HasPercentResult = false;
                await ShellUiHelper.SafeDisplayAlertAsync("Ограничение по весу", $"Базовый вес должен быть от {MinWeight:0} до {MaxWeight:0} кг.");
                return;
            }

            var cleanPercent = (PercentageText ?? string.Empty).Replace('%', ' ');
            if (!NumberParsingHelper.TryParseDouble(cleanPercent, out var percent) || percent <= 0 || percent > 150)
            {
                HasPercentResult = false;
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", "Процент должен быть числом от 1 до 150%.");
                return;
            }

            var calculatedWeight = weight * (percent / 100.0);

            PercentResultText = $"{calculatedWeight:0.##} кг";
            PercentDetailText = $"{percent:0.#}% от {weight:0.##} кг";
            HasPercentResult = true;
        });
    }

    private static string GetFormulaDisplayName(OneRepMaxFormula formula) => formula switch
    {
        OneRepMaxFormula.Epley => "Эпли (Epley)",
        OneRepMaxFormula.Brzycki => "Бржицки (Brzycki)",
        OneRepMaxFormula.Lander => "Ландер (Lander)",
        OneRepMaxFormula.Lombardi => "Ломбарди (Lombardi)",
        OneRepMaxFormula.Mayhew => "Мэйхью (Mayhew)",
        OneRepMaxFormula.OConner => "О'Коннор (O'Conner)",
        OneRepMaxFormula.Wathan => "Уотан (Wathan)",
        _ => formula.ToString()
    };
}

