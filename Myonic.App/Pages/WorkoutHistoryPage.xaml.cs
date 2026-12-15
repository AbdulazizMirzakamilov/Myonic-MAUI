using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class WorkoutHistoryPage : ContentPage
{
    private readonly WorkoutHistoryViewModel _vm;

    public WorkoutHistoryPage(WorkoutHistoryViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    private void OnRequestChartsRedraw()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            VolumeChartView?.Invalidate();
            FrequencyChartView?.Invalidate();
        });
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            _vm.RequestChartsRedraw -= OnRequestChartsRedraw;
            _vm.RequestChartsRedraw += OnRequestChartsRedraw;
            _vm.SubscribeThemeEvents();

            _vm.NotifyThemeChanged();
            await _vm.LoadHistoryAsync();
            VolumeChartView?.Invalidate();
            FrequencyChartView?.Invalidate();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WorkoutHistoryPage] OnAppearing error: {ex}");
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.RequestChartsRedraw -= OnRequestChartsRedraw;
        _vm.UnsubscribeThemeEvents();
        _vm.CancelPendingLoads();
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (Navigation?.NavigationStack is { } stack && !stack.Contains(this))
        {
            _vm.Dispose();
        }
    }
}
