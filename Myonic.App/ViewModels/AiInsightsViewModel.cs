using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Models;
using Myonic.Core.Services;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public partial class AiInsightsViewModel : ObservableObject
{
    private readonly IAiAnalysisService _aiService;
    private readonly IAiSettingsService _aiSettingsService;
    private CancellationTokenSource? _activeCts;

    public AiInsightsViewModel(
        IAiAnalysisService aiService,
        IAiSettingsService aiSettingsService)
    {
        _aiService = aiService;
        _aiSettingsService = aiSettingsService;
        RefreshProviderInfo();
    }

    public IReadOnlyList<string> PeriodOptions { get; } =
    [
        "30 дней",
        "90 дней",
        "180 дней",
        "Всё время"
    ];

    [ObservableProperty]
    private int _selectedPeriodIndex;

    [ObservableProperty]
    private string _rawNoteText = string.Empty;

    [ObservableProperty]
    private string _providerSummaryText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyText = "Формирование анализа...";

    [ObservableProperty]
    private bool _hasResult;

    [ObservableProperty]
    private string _resultTitle = string.Empty;

    [ObservableProperty]
    private string _resultModelText = string.Empty;

    [ObservableProperty]
    private string _resultContent = string.Empty;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    public void RefreshProviderInfo()
    {
        var provider = _aiSettingsService.Provider;
        var model = _aiSettingsService.GetSelectedModel();
        ProviderSummaryText = $"{AiProviderDefaults.GetDisplayName(provider)} · {model}";
    }

    [RelayCommand]
    public Task AnalyzePeriodAsync()
    {
        var period = SelectedPeriodIndex switch
        {
            1 => AnalyticsPeriod.Days90,
            2 => AnalyticsPeriod.Days180,
            3 => AnalyticsPeriod.All,
            _ => AnalyticsPeriod.Days30
        };
        var label = PeriodOptions[Math.Clamp(SelectedPeriodIndex, 0, PeriodOptions.Count - 1)];

        return RunAiTaskAsync(
            title: $"Анализ периода ({label})",
            busyLabel: $"Анализирую данные за {label.ToLowerInvariant()}...",
            action: ct => _aiService.AnalyzePeriodAsync(period, ct));
    }

    [RelayCommand]
    public Task AnalyzeOverallProgressAsync()
    {
        return RunAiTaskAsync(
            title: "Анализ общего прогресса",
            busyLabel: "Собираю тренировки, цели, замеры и рекорды...",
            action: ct => _aiService.AnalyzeOverallProgressAsync(ct));
    }

    [RelayCommand]
    public Task StructureNoteAsync()
    {
        if (string.IsNullOrWhiteSpace(RawNoteText))
        {
            HasError = true;
            HasResult = false;
            ErrorMessage = "Введите текст заметки о тренировке.";
            return Task.CompletedTask;
        }

        return RunAiTaskAsync(
            title: "Структурированная заметка",
            busyLabel: "Структурирую заметку...",
            action: ct => _aiService.StructureWorkoutNoteAsync(RawNoteText, ct));
    }

    [RelayCommand]
    public void CancelRequest()
    {
        _activeCts?.Cancel();
    }

    [RelayCommand]
    public async Task CopyResultAsync()
    {
        if (string.IsNullOrWhiteSpace(ResultContent)) return;
        try
        {
            await Clipboard.Default.SetTextAsync(ResultContent);
            await ShellUiHelper.SafeDisplayAlertAsync("Скопировано", "Результат ИИ-анализа скопирован в буфер обмена.");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AiInsightsViewModel] CopyResultAsync error: {ex}");
        }
    }

    [RelayCommand]
    public Task OpenSettingsAsync() => ShellUiHelper.SafeGoToAsync(nameof(SettingsPage));

    private async Task RunAiTaskAsync(
        string title,
        string busyLabel,
        Func<CancellationToken, Task<AiAnalysisResult>> action)
    {
        if (IsBusy) return;

        RefreshProviderInfo();
        HasError = false;
        ErrorMessage = string.Empty;
        HasResult = false;
        IsBusy = true;
        BusyText = busyLabel;

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();

        try
        {
            var result = await action(_activeCts.Token);
            if (result.IsSuccess && !string.IsNullOrWhiteSpace(result.Content))
            {
                ResultTitle = title;
                ResultModelText = string.IsNullOrWhiteSpace(result.ModelUsed)
                    ? string.Empty
                    : $"Модель: {result.ModelUsed}";
                ResultContent = result.Content;
                HasResult = true;
            }
            else
            {
                ErrorMessage = result.ErrorMessage ?? "Не удалось получить ответ от ИИ-модели.";
                HasError = true;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            HasError = true;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
