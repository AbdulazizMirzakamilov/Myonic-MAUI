using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class BodyMeasurementsPage : ContentPage
{
    private readonly BodyMeasurementsViewModel _vm;
    public BodyMeasurementsViewModel ViewModel => _vm;

    public BodyMeasurementsPage(BodyMeasurementsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _vm = viewModel;
    }

    private void OnRequestChartRedraw()
    {
        MainThread.BeginInvokeOnMainThread(() => ChartView?.Invalidate());
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            _vm.RequestChartRedraw -= OnRequestChartRedraw;
            _vm.RequestChartRedraw += OnRequestChartRedraw;
            _vm.SubscribeThemeEvents();

            if (_vm.ActiveWorkoutTracker != null)
            {
                await _vm.ActiveWorkoutTracker.RefreshAsync();
            }
            _vm.NotifyThemeChanged();
            await _vm.LoadAsync();
            ChartView?.Invalidate();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[BodyMeasurementsPage] OnAppearing error: {ex}");
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.RequestChartRedraw -= OnRequestChartRedraw;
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
