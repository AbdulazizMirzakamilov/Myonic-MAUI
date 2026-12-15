using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class WorkoutSessionDetailPage : ContentPage
{
    private readonly WorkoutSessionDetailViewModel _viewModel;

    public WorkoutSessionDetailPage(WorkoutSessionDetailViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            await _viewModel.LoadCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WorkoutSessionDetailPage] OnAppearing error: {ex}");
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.CancelPendingAiAnalysis();
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (Navigation?.NavigationStack is { } stack && !stack.Contains(this))
        {
            _viewModel.Dispose();
        }
    }
}
