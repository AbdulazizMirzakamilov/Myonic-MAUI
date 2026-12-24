using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class WelcomePage : ContentPage
{
    private readonly WelcomeViewModel _viewModel;
    private readonly Action _onCompleted;

    public WelcomePage(WelcomeViewModel viewModel, Action onCompleted)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _onCompleted = onCompleted;
        BindingContext = viewModel;
        _viewModel.OnboardingCompleted += HandleCompleted;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            await _viewModel.CheckExistingProfileAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WelcomePage] OnAppearing error: {ex}");
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.OnboardingCompleted -= HandleCompleted;
    }

    private void HandleCompleted()
    {
        _viewModel.OnboardingCompleted -= HandleCompleted;
        MainThread.BeginInvokeOnMainThread(_onCompleted);
    }
}
