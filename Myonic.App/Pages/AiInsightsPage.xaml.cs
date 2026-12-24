using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class AiInsightsPage : ContentPage
{
    private readonly AiInsightsViewModel _viewModel;

    public AiInsightsPage(AiInsightsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.RefreshProviderInfo();
    }
}
