using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class GoalEditPage : ContentPage
{
    private readonly GoalEditViewModel _viewModel;

    public GoalEditPage(GoalEditViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.CancelAutofill();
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
