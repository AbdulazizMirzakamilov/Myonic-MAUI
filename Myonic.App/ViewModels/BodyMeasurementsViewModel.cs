using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Async;
using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Drawables;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public record MeasurementListItem(
    int Id,
    string DateText,
    string WeightText,
    string? DeltaText,
    bool DeltaIsNegative,
    bool DeltaIsPositive,
    bool HasBodyFat,
    string? BodyFatText,
    bool HasNotes,
    string? Notes);

public partial class BodyMeasurementsViewModel : ObservableObject, IHasActiveWorkoutTracker, IDisposable
{
    private const int PageSize = 25;
    private readonly IBodyMeasurementRepository _repo;
    private readonly IThemeService? _themeService;
    private readonly Action<bool>? _themeChangedHandler;
    private readonly AsyncExecutionGate _navigationGate = new();
    private readonly AsyncExecutionGate _actionGate = new();
    private IReadOnlyList<BodyMeasurement> _allSourceMeasurements = [];
    private int _loadedCount;
    private int _loadRequestId;
    private bool _isDisposed;
    public IActiveWorkoutTracker? ActiveWorkoutTracker { get; }

    public BodyMeasurementsViewModel(
        IBodyMeasurementRepository repo,
        IActiveWorkoutTracker? activeWorkoutTracker = null,
        IThemeService? themeService = null)
    {
        _repo = repo;
        ActiveWorkoutTracker = activeWorkoutTracker;
        _themeService = themeService ?? IPlatformApplication.Current?.Services?.GetService<IThemeService>();
        Drawable = new WeightTrendDrawable();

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

    public void CancelPendingLoads()
    {
        Interlocked.Increment(ref _loadRequestId);
    }

    public void NotifyThemeChanged()
    {
        if (_isDisposed) return;
        OnPropertyChanged(nameof(IsPeriod30));
        OnPropertyChanged(nameof(IsPeriod90));
        OnPropertyChanged(nameof(IsPeriod180));
        OnPropertyChanged(nameof(IsPeriodAll));
        RequestChartRedraw?.Invoke();
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        UnsubscribeThemeEvents();
        CancelPendingLoads();
        RequestChartRedraw = null;
    }

    public ObservableCollection<MeasurementListItem> Measurements { get; } = [];

    public WeightTrendDrawable Drawable { get; }

    public event Action? RequestChartRedraw;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasLoadError;

    [ObservableProperty]
    private string _loadErrorMessage = string.Empty;

    [ObservableProperty]
    private bool _hasMeasurements;

    [ObservableProperty]
    private bool _hasNoMeasurements;

    // Trend stats
    [ObservableProperty]
    private string _currentWeightText = "–";

    [ObservableProperty]
    private string _deltaText = "–";

    [ObservableProperty]
    private bool _deltaIsNegative;

    [ObservableProperty]
    private bool _deltaIsPositive;

    [ObservableProperty]
    private string _minMaxText = "–";

    [ObservableProperty]
    private string _measurementsCountText = "0 замеров";

    // Period filter
    [ObservableProperty]
    private int _periodIndex; // 0 = 30d, 1 = 90d, 2 = 180d, 3 = all

    private int PeriodDays => PeriodIndex switch
    {
        0 => 30,
        1 => 90,
        2 => 180,
        3 => 3650, // ~10 years = all
        _ => 30
    };

    public bool IsPeriod30 => PeriodIndex == 0;
    public bool IsPeriod90 => PeriodIndex == 1;
    public bool IsPeriod180 => PeriodIndex == 2;
    public bool IsPeriodAll => PeriodIndex == 3;

    [RelayCommand]
    public void SelectPeriod(string indexStr)
    {
        if (int.TryParse(indexStr, out var idx) && idx >= 0 && idx <= 3)
        {
            PeriodIndex = idx;
            OnPropertyChanged(nameof(IsPeriod30));
            OnPropertyChanged(nameof(IsPeriod90));
            OnPropertyChanged(nameof(IsPeriod180));
            OnPropertyChanged(nameof(IsPeriodAll));
            LoadAsync().SafeFireAndForget(context: "BodyMeasurementsViewModel.SelectPeriod");
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (_isDisposed) return;

        var requestId = Interlocked.Increment(ref _loadRequestId);
        IsLoading = true;
        HasLoadError = false;
        LoadErrorMessage = string.Empty;
        try
        {
            var days = PeriodDays;
            var fromDate = DateTime.Today.AddDays(-days);

            var statsTask = _repo.GetWeightTrendStatsAsync(days);
            var chartTask = _repo.GetWeightHistoryAsync(fromDate, 60);
            var allTask = _repo.GetAllAsync(limit: 500);

            await Task.WhenAll(statsTask, chartTask, allTask);
            if (_isDisposed || requestId != _loadRequestId) return;

            var stats = await statsTask;
            var chartData = await chartTask;
            var all = await allTask;

            if (stats.MeasurementsCount > 0)
            {
                CurrentWeightText = $"{stats.CurrentWeight:F1} кг";
                var sign = stats.DeltaKg >= 0 ? "+" : "";
                DeltaText = $"{sign}{stats.DeltaKg:F1} кг";
                DeltaIsNegative = stats.DeltaKg < 0;
                DeltaIsPositive = stats.DeltaKg > 0;
                MinMaxText = $"{stats.MinWeight:F1} – {stats.MaxWeight:F1} кг";
                MeasurementsCountText = RussianPluralHelper.Measurements(stats.MeasurementsCount);
            }
            else
            {
                CurrentWeightText = "–";
                DeltaText = "–";
                DeltaIsNegative = false;
                DeltaIsPositive = false;
                MinMaxText = "–";
                MeasurementsCountText = "0 замеров";
            }

            var chartPoints = new List<WeightDataPoint>(chartData.Count);
            foreach (var m in chartData)
            {
                if (m.WeightKg > 0)
                {
                    chartPoints.Add(new WeightDataPoint(m.Date, m.WeightKg));
                }
            }
            Drawable.DataPoints = chartPoints;

            _allSourceMeasurements = all;
            _loadedCount = 0;
            Measurements.Clear();
            LoadMoreMeasurements();

            HasMeasurements = _allSourceMeasurements.Count > 0;
            HasNoMeasurements = !HasMeasurements;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (requestId == _loadRequestId && !_isDisposed)
            {
                System.Diagnostics.Debug.WriteLine($"[BodyMeasurementsViewModel] LoadAsync error: {ex}");
                HasLoadError = true;
                LoadErrorMessage = ShellUiHelper.FormatLoadErrorMessage(ex, "Не удалось загрузить замеры тела.");
            }
        }
        finally
        {
            if (requestId == _loadRequestId)
            {
                IsLoading = false;
                if (!_isDisposed)
                {
                    RequestChartRedraw?.Invoke();
                }
            }
        }
    }

    [RelayCommand]
    public void LoadMoreMeasurements()
    {
        if (_loadedCount >= _allSourceMeasurements.Count) return;

        int end = Math.Min(_loadedCount + PageSize, _allSourceMeasurements.Count);
        for (int i = _loadedCount; i < end; i++)
        {
            var m = _allSourceMeasurements[i];
            var prev = i + 1 < _allSourceMeasurements.Count ? _allSourceMeasurements[i + 1] : null;

            string? deltaText = null;
            bool deltaNeg = false, deltaPos = false;
            if (prev != null && m.WeightKg > 0 && prev.WeightKg > 0)
            {
                var d = Math.Round(m.WeightKg - prev.WeightKg, 1);
                if (d != 0)
                {
                    var s = d > 0 ? "+" : "";
                    deltaText = $"{s}{d:F1} кг";
                    deltaNeg = d < 0;
                    deltaPos = d > 0;
                }
            }

            Measurements.Add(new MeasurementListItem(
                m.Id,
                m.Date.ToString("dd.MM.yyyy"),
                $"{m.WeightKg:F1} кг",
                deltaText,
                deltaNeg,
                deltaPos,
                m.BodyFatPercentage.HasValue,
                m.BodyFatPercentage.HasValue ? $"{m.BodyFatPercentage.Value:F1}% жира" : null,
                !string.IsNullOrWhiteSpace(m.Notes),
                m.Notes));
        }
        _loadedCount = end;
    }

    [RelayCommand]
    private Task AddAsync() =>
        ShellUiHelper.SafeGoToAsync(nameof(BodyMeasurementEditPage), gate: _navigationGate, context: "BodyMeasurementsViewModel.Add");

    [RelayCommand]
    private Task EditAsync(MeasurementListItem? item)
    {
        if (item == null) return Task.CompletedTask;
        return ShellUiHelper.SafeGoToAsync(
            $"{nameof(BodyMeasurementEditPage)}?id={item.Id}",
            gate: _navigationGate,
            context: "BodyMeasurementsViewModel.Edit");
    }

    [RelayCommand]
    private Task DeleteAsync(MeasurementListItem? item)
    {
        if (item == null) return Task.CompletedTask;

        return _actionGate.TryRunAsync(async () =>
        {
            try
            {
                bool confirmed = await ShellUiHelper.SafeDisplayConfirmAsync(
                    "Удаление замера",
                    $"Удалить замер от {item.DateText}?",
                    "Удалить", "Отмена");

                if (!confirmed) return;

                await _repo.DeleteAsync(item.Id);
                await LoadAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[BodyMeasurementsViewModel] DeleteAsync error: {ex}");
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось удалить замер: {ex.Message}");
            }
        });
    }
}
