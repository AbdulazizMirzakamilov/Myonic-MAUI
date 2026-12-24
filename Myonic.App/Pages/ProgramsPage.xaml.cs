using Myonic.ViewModels;

namespace Myonic.Pages;

public partial class ProgramsPage : ContentPage
{
    private readonly ProgramsViewModel _viewModel;
    public ProgramsViewModel ViewModel => _viewModel;

    public ProgramsPage(ProgramsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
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
            System.Diagnostics.Debug.WriteLine($"[ProgramsPage] OnAppearing error: {ex}");
        }
    }

    private void OnProgramHeaderTapped(object? sender, TappedEventArgs e)
    {
        if (sender is VisualElement { BindingContext: ProgramCardItem program })
        {
            _viewModel.ToggleProgramExpandedCommand.Execute(program);
        }
    }

    private async void OnSetActiveProgramClicked(object? sender, EventArgs e)
    {
        try
        {
            if (sender is VisualElement { BindingContext: ProgramCardItem program })
            {
                await _viewModel.SetActiveProgramCommand.ExecuteAsync(program);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramsPage] OnSetActiveProgramClicked error: {ex}");
        }
    }

    private async void OnCycleWeekSelectedIndexChanged(object? sender, EventArgs e)
    {
        try
        {
            if (sender is Picker picker &&
                picker.BindingContext is ProgramCardItem program &&
                !program.SuppressWeekChangeEvent &&
                picker.SelectedIndex >= 0 &&
                picker.SelectedIndex + 1 != program.CurrentWeekIndex)
            {
                await _viewModel.SelectCycleWeekAsync(program, picker.SelectedIndex);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramsPage] OnCycleWeekSelectedIndexChanged error: {ex}");
        }
    }

    private async void OnCyclePlanClicked(object? sender, EventArgs e)
    {
        try
        {
            if (sender is VisualElement { BindingContext: ProgramCardItem program })
            {
                await _viewModel.OpenCyclePlanCommand.ExecuteAsync(program);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramsPage] OnCyclePlanClicked error: {ex}");
        }
    }

    private async void OnEditProgramClicked(object? sender, EventArgs e)
    {
        try
        {
            if (sender is VisualElement { BindingContext: ProgramCardItem program })
            {
                await _viewModel.EditProgramCommand.ExecuteAsync(program);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramsPage] OnEditProgramClicked error: {ex}");
        }
    }

    private async void OnAddWorkoutClicked(object? sender, EventArgs e)
    {
        try
        {
            if (sender is VisualElement { BindingContext: ProgramCardItem program })
            {
                await _viewModel.AddWorkoutToProgramCommand.ExecuteAsync(program);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramsPage] OnAddWorkoutClicked error: {ex}");
        }
    }

    private async void OnWorkoutRowTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            if (sender is VisualElement { BindingContext: WorkoutDayCardItem item })
            {
                await _viewModel.OpenWorkoutCommand.ExecuteAsync(item);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramsPage] OnWorkoutRowTapped error: {ex}");
        }
    }

    private async void OnStartWorkoutClicked(object? sender, EventArgs e)
    {
        try
        {
            if (sender is VisualElement { BindingContext: WorkoutDayCardItem item })
            {
                await _viewModel.StartWorkoutCommand.ExecuteAsync(item);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProgramsPage] OnStartWorkoutClicked error: {ex}");
        }
    }
}
