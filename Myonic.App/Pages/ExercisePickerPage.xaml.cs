using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class ExercisePickerPage : ContentPage
{
    private readonly ExercisePickerViewModel _vm;
    public ExercisePickerViewModel ViewModel => _vm;

    public ExercisePickerPage(ExercisePickerViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            await _vm.LoadAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ExercisePickerPage] OnAppearing error: {ex}");
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (!_vm.IsClosing)
        {
            _vm.ClearCallbacks();
        }
    }
}
