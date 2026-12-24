using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class TexasMethodPage : ContentPage
{
    public TexasMethodPage(TexasMethodViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
