using Myonic.Core.Calendar;
using Myonic.Services;
using Myonic.ViewModels;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Myonic.Pages;

public partial class SchedulePage : ContentPage
{
    private readonly ScheduleViewModel _viewModel;
    private readonly IThemeService? _themeService;
    private Border? _hoveredNavBorder;
    private Border? _pressedNavBorder;
    public ScheduleViewModel ViewModel => _viewModel;

    public SchedulePage(ScheduleViewModel viewModel, IThemeService? themeService = null)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _themeService = themeService ?? IPlatformApplication.Current?.Services?.GetService<IThemeService>();

        UpdateNavArrowStates();
    }

    private void OnThemeChanged(bool _)
    {
        MainThread.BeginInvokeOnMainThread(UpdateNavArrowStates);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            if (_themeService != null)
            {
                _themeService.ThemeChanged -= OnThemeChanged;
                _themeService.ThemeChanged += OnThemeChanged;
            }

            _viewModel.NotifyAllThemeElements();
            UpdateNavArrowStates();
            await _viewModel.RefreshCalendarAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SchedulePage] OnAppearing error: {ex}");
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (_themeService != null)
        {
            _themeService.ThemeChanged -= OnThemeChanged;
        }
        _viewModel.CancelPreload();
    }

    private async void OnNavArrowTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            if (sender is Border border)
            {
                if (border.ClassId == "Prev")
                    await _viewModel.PreviousPeriodAsync();
                else if (border.ClassId == "Next")
                    await _viewModel.NextPeriodAsync();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SchedulePage] OnNavArrowTapped error: {ex}");
        }
    }

    private void OnNavArrowPointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Border border)
        {
            _hoveredNavBorder = border;
            UpdateNavArrowStates();
        }
    }

    private void OnNavArrowPointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is Border border)
        {
            bool changed = false;
            if (_hoveredNavBorder == border)
            {
                _hoveredNavBorder = null;
                changed = true;
            }
            if (_pressedNavBorder == border)
            {
                _pressedNavBorder = null;
                changed = true;
            }
            if (changed) UpdateNavArrowStates();
        }
    }

    private void OnNavArrowPointerPressed(object? sender, PointerEventArgs e)
    {
        if (sender is Border border)
        {
            _pressedNavBorder = border;
            UpdateNavArrowStates();
        }
    }

    private void OnNavArrowPointerReleased(object? sender, PointerEventArgs e)
    {
        if (sender is Border border && _pressedNavBorder == border)
        {
            _pressedNavBorder = null;
            UpdateNavArrowStates();
        }
    }

    private void UpdateNavArrowStates()
    {
        ApplyNavArrowState(PrevPeriodBorder, PrevPeriodArrow);
        ApplyNavArrowState(NextPeriodBorder, NextPeriodArrow);
    }

    private void ApplyNavArrowState(Border? border, Path? arrow)
    {
        if (border == null || arrow == null) return;

        bool isDark = _themeService?.IsDark ?? false;
        var bgKey = _pressedNavBorder == border
            ? "KineticSurfaceHigh"
            : _hoveredNavBorder == border
                ? "KineticWell"
                : "KineticPrimaryLight";

        border.BackgroundColor = GetThemeColor(bgKey, isDark ? Color.FromArgb("#0B4A4D") : Color.FromArgb("#DDF5F2"));
        border.Stroke = new SolidColorBrush(GetThemeColor("KineticBorder", isDark ? Color.FromArgb("#165A5D") : Color.FromArgb("#E6ECEA")));
        arrow.Stroke = new SolidColorBrush(GetThemeColor("KineticVolt", isDark ? Color.FromArgb("#16C7C7") : Color.FromArgb("#06474A")));
    }

    private static Color GetThemeColor(string key, Color fallback)
    {
        if (Application.Current?.Resources != null
            && Application.Current.Resources.TryGetValue(key, out var val)
            && val is Color c)
        {
            return c;
        }
        return fallback;
    }

    private async void OnDayTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            if (sender is VisualElement { BindingContext: CalendarDayItem dayItem })
            {
                await _viewModel.SelectDayAsync(dayItem);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SchedulePage] OnDayTapped error: {ex}");
        }
    }

    // NOTE: Swipe gestures were removed to ensure maximum performance, responsiveness,
    // and seamless vertical scrolling across mobile devices and desktop.
    // If swipe-based navigation is desired in the future, gestures can be re-attached
    // to CalendarOuterCard calling _viewModel.NextPeriodAsync() / PreviousPeriodAsync().
}
