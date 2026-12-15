using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class ExerciseDetailPage : ContentPage
{
    private readonly ExerciseDetailViewModel _viewModel;
    public ExerciseDetailViewModel ViewModel => _viewModel;

    public ExerciseDetailPage(ExerciseDetailViewModel viewModel)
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
            System.Diagnostics.Debug.WriteLine($"[ExerciseDetailPage] OnAppearing error: {ex}");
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
