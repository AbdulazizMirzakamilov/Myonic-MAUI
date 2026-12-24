using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Maui.Controls;
using Myonic.Core.Async;
using Myonic.Core.Repositories;
using Myonic.Services;

namespace Myonic
{
    public partial class AppShell : Shell, INotifyPropertyChanged
    {
        private bool _isScheduleActive = true;
        private bool _isProgressActive;
        private bool _isProgramsActive;
        private bool _isProfileActive;
        private Border? _hoveredBorder;
        private Border? _pressedBorder;
        private readonly Myonic.Services.IThemeService? _themeService;
        private readonly IUserProfileRepository? _userProfileRepo;
        private readonly Action<bool>? _themeChangedHandler;

        public bool IsScheduleActive
        {
            get => _isScheduleActive;
            set => SetProperty(ref _isScheduleActive, value);
        }

        public bool IsProgressActive
        {
            get => _isProgressActive;
            set => SetProperty(ref _isProgressActive, value);
        }

        public bool IsProgramsActive
        {
            get => _isProgramsActive;
            set => SetProperty(ref _isProgramsActive, value);
        }

        public bool IsProfileActive
        {
            get => _isProfileActive;
            set => SetProperty(ref _isProfileActive, value);
        }

        public ICommand NavigateDesktopCommand { get; }

        public AppShell()
        {
            InitializeComponent();
            BindingContext = this;
            NavigateDesktopCommand = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand<string>(NavigateDesktopAsync);

            Routing.RegisterRoute(nameof(Pages.ExerciseDetailPage), typeof(Pages.ExerciseDetailPage));
            Routing.RegisterRoute(nameof(Pages.ExercisesPage), typeof(Pages.ExercisesPage));
            Routing.RegisterRoute(nameof(Pages.PersonalRecordsPage), typeof(Pages.PersonalRecordsPage));
            Routing.RegisterRoute(nameof(Pages.ExerciseEditPage), typeof(Pages.ExerciseEditPage));
            Routing.RegisterRoute(nameof(Pages.ProgramEditPage), typeof(Pages.ProgramEditPage));
            Routing.RegisterRoute(nameof(Pages.WorkoutEditPage), typeof(Pages.WorkoutEditPage));
            Routing.RegisterRoute(nameof(Pages.ProgramExerciseEditPage), typeof(Pages.ProgramExerciseEditPage));
            Routing.RegisterRoute(nameof(Pages.ActiveWorkoutPage), typeof(Pages.ActiveWorkoutPage));
            Routing.RegisterRoute(nameof(Pages.WorkoutHistoryPage), typeof(Pages.WorkoutHistoryPage));
            Routing.RegisterRoute(nameof(Pages.WorkoutSessionDetailPage), typeof(Pages.WorkoutSessionDetailPage));
            Routing.RegisterRoute(nameof(Pages.SettingsPage), typeof(Pages.SettingsPage));
            Routing.RegisterRoute(nameof(Pages.BodyMeasurementsPage), typeof(Pages.BodyMeasurementsPage));
            Routing.RegisterRoute(nameof(Pages.BodyMeasurementEditPage), typeof(Pages.BodyMeasurementEditPage));
            Routing.RegisterRoute(nameof(Pages.GoalsPage), typeof(Pages.GoalsPage));
            Routing.RegisterRoute(nameof(Pages.GoalEditPage), typeof(Pages.GoalEditPage));
            Routing.RegisterRoute(nameof(Pages.OneRepMaxPage), typeof(Pages.OneRepMaxPage));
            Routing.RegisterRoute(nameof(Pages.ProfileEditPage), typeof(Pages.ProfileEditPage));
            Routing.RegisterRoute(nameof(Pages.TexasMethodPage), typeof(Pages.TexasMethodPage));
            Routing.RegisterRoute(nameof(Pages.AiInsightsPage), typeof(Pages.AiInsightsPage));

            if (DeviceInfo.Idiom != DeviceIdiom.Phone)
            {
                Shell.SetTabBarIsVisible(this, false);
            }

            _themeService = IPlatformApplication.Current?.Services.GetService<Myonic.Services.IThemeService>();
            _userProfileRepo = IPlatformApplication.Current?.Services.GetService<IUserProfileRepository>();
            if (_themeService != null)
            {
                _themeChangedHandler = _ => MainThread.BeginInvokeOnMainThread(NotifyThemeChanged);
                _themeService.ThemeChanged += _themeChangedHandler;
            }

            Loaded += OnShellLoaded;
            Unloaded += OnShellUnloaded;

            UpdateAllSidebarItemStates();
            RefreshFooterProfileAsync().SafeFireAndForget(context: "AppShell.Startup");
        }

        private void OnShellLoaded(object? sender, EventArgs e)
        {
            if (_themeService != null && _themeChangedHandler != null)
            {
                _themeService.ThemeChanged -= _themeChangedHandler;
                _themeService.ThemeChanged += _themeChangedHandler;
                NotifyThemeChanged();
            }

            WeakReferenceMessenger.Default.Unregister<DataChangedMessage>(this);
            WeakReferenceMessenger.Default.Register<DataChangedMessage>(this, (_, msg) =>
            {
                if ((msg.Value & DataChangeKind.Profile) != 0)
                {
                    RefreshFooterProfileAsync().SafeFireAndForget(context: "AppShell.ProfileChanged");
                }
            });
            RefreshFooterProfileAsync().SafeFireAndForget(context: "AppShell.Loaded");
        }

        private void OnShellUnloaded(object? sender, EventArgs e)
        {
            if (_themeService != null && _themeChangedHandler != null)
            {
                _themeService.ThemeChanged -= _themeChangedHandler;
            }
            WeakReferenceMessenger.Default.Unregister<DataChangedMessage>(this);
        }

        private async Task RefreshFooterProfileAsync()
        {
            if (_userProfileRepo == null) return;
            try
            {
                var profile = await _userProfileRepo.GetAsync();
                var displayName = profile.GetDisplayName();
                var initial = profile.GetInitial();
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (FooterNameLabel != null) FooterNameLabel.Text = displayName;
                    if (FooterAvatarLabel != null) FooterAvatarLabel.Text = initial;
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AppShell] RefreshFooterProfileAsync error: {ex}");
            }
        }

        private readonly Myonic.Core.Async.AsyncExecutionGate _desktopNavigationGate = new();

        public void OnSidebarItemTapped(object? sender, TappedEventArgs e)
        {
            if (sender is Border border && border.ClassId is string route)
            {
                Myonic.Core.Async.AsyncTaskExtensions.SafeFireAndForget(
                    NavigateDesktopAsync(route),
                    context: "AppShell.OnSidebarItemTapped");
            }
        }

        public void OnSidebarPointerEntered(object? sender, PointerEventArgs e)
        {
            if (sender is Border border)
            {
                _hoveredBorder = border;
                UpdateAllSidebarItemStates();
            }
        }

        public void OnSidebarPointerExited(object? sender, PointerEventArgs e)
        {
            if (sender is Border border)
            {
                bool changed = false;
                if (_hoveredBorder == border)
                {
                    _hoveredBorder = null;
                    changed = true;
                }
                if (_pressedBorder == border)
                {
                    _pressedBorder = null;
                    changed = true;
                }
                if (changed)
                {
                    UpdateAllSidebarItemStates();
                }
            }
        }

        public void OnSidebarPointerPressed(object? sender, PointerEventArgs e)
        {
            if (sender is Border border)
            {
                _pressedBorder = border;
                UpdateAllSidebarItemStates();
            }
        }

        public void OnSidebarPointerReleased(object? sender, PointerEventArgs e)
        {
            if (sender is Border border && _pressedBorder == border)
            {
                _pressedBorder = null;
                UpdateAllSidebarItemStates();
            }
        }

        private Task NavigateDesktopAsync(string? route)
        {
            if (string.IsNullOrWhiteSpace(route)) return Task.CompletedTask;

            return _desktopNavigationGate.TryRunAsync(async () =>
            {
                try
                {
                    UpdateActiveDesktopTab(route);
                    // Absolute routing ("//Route") switches to target tab and resets child navigation stack to root
                    await GoToAsync($"//{route}");
                    await ResetSubpagesToRootAsync();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[AppShell] NavigateDesktopAsync error: {ex}");
                }
            });
        }

        protected override void OnNavigated(ShellNavigatedEventArgs args)
        {
            base.OnNavigated(args);
            UpdateActiveDesktopTab(args.Current?.Location?.ToString() ?? string.Empty);
        }

        private void UpdateActiveDesktopTab(string location)
        {
            var loc = location.ToLowerInvariant();

            bool schedule = false;
            bool progress = false;
            bool programs = false;
            bool profile = false;

            // Exclusive evaluation: specific subpages take precedence over the section they were pushed from
            if (loc.Contains("workoutsessiondetail") || loc.Contains("schedule"))
            {
                schedule = true;
            }
            else if (loc.Contains("progress") || loc.Contains("workouthistory")
                || loc.Contains("personalrecord") || loc.Contains("bodymeasurement") || loc.Contains("goal") || loc.Contains("aiinsight"))
            {
                progress = true;
            }
            else if (loc.Contains("activeworkout") || loc.Contains("exercise") || loc.Contains("program") || loc.Contains("workoutedit") || loc.Contains("texasmethod"))
            {
                programs = true;
            }
            else if (loc.Contains("profile") || loc.Contains("setting") || loc.Contains("onerepmax"))
            {
                profile = true;
            }
            else
            {
                schedule = true;
            }

            IsScheduleActive = schedule;
            IsProgressActive = progress;
            IsProgramsActive = programs;
            IsProfileActive = profile;
            UpdateAllSidebarItemStates();
        }

        public void ResetSubpagesToRoot()
        {
            _ = ResetSubpagesToRootSafeAsync();
        }

        private async Task ResetSubpagesToRootSafeAsync()
        {
            try
            {
                await MainThread.InvokeOnMainThreadAsync(ResetSubpagesToRootAsync);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AppShell] ResetSubpagesToRootSafeAsync error: {ex}");
            }
        }

        public async Task ResetSubpagesToRootAsync()
        {
            try
            {
                foreach (var item in Items)
                {
                    if (item?.Items == null) continue;
                    foreach (var section in item.Items)
                    {
                        var nav = section?.Navigation;
                        if (nav?.NavigationStack != null && nav.NavigationStack.Count > 1)
                        {
                            try
                            {
                                await nav.PopToRootAsync(false);
                            }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine($"[AppShell] PopToRootAsync error: {ex}");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AppShell] ResetSubpagesToRootAsync error: {ex}");
            }
        }

        public void NotifyThemeChanged()
        {
            OnPropertyChanged(nameof(IsScheduleActive));
            OnPropertyChanged(nameof(IsProgressActive));
            OnPropertyChanged(nameof(IsProgramsActive));
            OnPropertyChanged(nameof(IsProfileActive));
            UpdateAllSidebarItemStates();
        }

        private void UpdateAllSidebarItemStates()
        {
            ApplyNavItemState(ScheduleNavBorder, ScheduleNavLabel, IsScheduleActive);
            ApplyNavItemState(ProgressNavBorder, ProgressNavLabel, IsProgressActive);
            ApplyNavItemState(ProgramsNavBorder, ProgramsNavLabel, IsProgramsActive);
            ApplyNavItemState(ProfileNavBorder, ProfileNavLabel, IsProfileActive);
            ApplyFooterState(FooterNavBorder);
        }

        private void ApplyNavItemState(Border? border, Label? label, bool isSelected)
        {
            if (border == null || label == null) return;

            if (isSelected)
            {
                var volt = GetThemeColor("KineticVolt", Color.FromArgb("#06474A"));
                var voltText = GetThemeColor("KineticVoltText", Colors.White);
                border.BackgroundColor = volt;
                border.Stroke = new SolidColorBrush(volt);
                label.TextColor = voltText;
                label.FontAttributes = FontAttributes.Bold;
                return;
            }

            if (_pressedBorder == border)
            {
                border.BackgroundColor = GetThemeColor("KineticSurfaceHigh", Color.FromArgb("#DDF5F2"));
                border.Stroke = Brush.Transparent;
                label.TextColor = GetThemeColor("KineticText", Color.FromArgb("#102E2D"));
                label.FontAttributes = FontAttributes.None;
                return;
            }

            if (_hoveredBorder == border)
            {
                border.BackgroundColor = GetThemeColor("KineticWell", Color.FromArgb("#E8FAF8"));
                border.Stroke = Brush.Transparent;
                label.TextColor = GetThemeColor("KineticText", Color.FromArgb("#102E2D"));
                label.FontAttributes = FontAttributes.None;
                return;
            }

            border.BackgroundColor = Colors.Transparent;
            border.Stroke = Brush.Transparent;
            label.TextColor = GetThemeColor("KineticTextSecondary", Color.FromArgb("#5E706E"));
            label.FontAttributes = FontAttributes.None;
        }

        private void ApplyFooterState(Border? footer)
        {
            if (footer == null) return;

            var borderBrush = new SolidColorBrush(GetThemeColor("KineticBorder", Color.FromArgb("#E6ECEA")));

            if (_pressedBorder == footer)
            {
                footer.BackgroundColor = GetThemeColor("KineticBorder", Color.FromArgb("#E6ECEA"));
                footer.Stroke = borderBrush;
                return;
            }

            if (_hoveredBorder == footer)
            {
                footer.BackgroundColor = GetThemeColor("KineticSurfaceHigh", Color.FromArgb("#DDF5F2"));
                footer.Stroke = borderBrush;
                return;
            }

            footer.BackgroundColor = GetThemeColor("KineticWell", Color.FromArgb("#E8FAF8"));
            footer.Stroke = borderBrush;
        }

        private static Color GetThemeColor(string key, Color fallback)
        {
            if (Application.Current?.Resources != null
                && Application.Current.Resources.TryGetValue(key, out var value)
                && value is Color color)
            {
                return color;
            }

            return fallback;
        }

        private bool SetProperty<T>(ref T storage, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(storage, value))
                return false;

            storage = value;
            OnPropertyChanged(propertyName);
            return true;
        }
    }
}
