using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class ProfileEditPage : ContentPage
{
    private readonly ProfileEditViewModel _viewModel;

    public ProfileEditPage(ProfileEditViewModel viewModel)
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
            System.Diagnostics.Debug.WriteLine($"[ProfileEditPage] OnAppearing error: {ex}");
        }
    }
}
