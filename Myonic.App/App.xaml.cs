using CommunityToolkit.Mvvm.Messaging;
using Myonic.Core.Async;
using Myonic.Core.Repositories;
using Myonic.Core.Services;
using Myonic.Pages;
using Myonic.Services;
using Myonic.ViewModels;

namespace Myonic
{
    public partial class App : Application
    {
        private readonly IThemeService _themeService;
        private readonly INotificationService _notificationService;
        private readonly IActiveWorkoutTracker _activeWorkoutTracker;
        private readonly IUserProfileRepository _userProfileRepository;

        public App(
            IThemeService themeService,
            INotificationService notificationService,
            IActiveWorkoutTracker activeWorkoutTracker,
            IUserProfileRepository userProfileRepository)
        {
            InitializeComponent();
            _themeService = themeService;
            _themeService.Initialize();
            _notificationService = notificationService;
            _activeWorkoutTracker = activeWorkoutTracker;
            _userProfileRepository = userProfileRepository;

            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            // Background initial sync of scheduled notifications
            SyncRemindersSafeAsync().SafeFireAndForget(context: "App.Startup");
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            Window window = null!;
            Page initialPage;
            if (WelcomeViewModel.IsCompleted())
            {
                initialPage = new AppShell();
            }
            else
            {
                var welcomeVm = new WelcomeViewModel(_userProfileRepository);
                initialPage = new WelcomePage(welcomeVm, () =>
                {
                    if (window != null)
                    {
                        window.Page = new AppShell();
                    }
                });
            }

            window = new Window(initialPage);

            void OnWindowResumed(object? s, EventArgs e)
            {
                _activeWorkoutTracker.SyncClockOnResume();
                WeakReferenceMessenger.Default.Send(new AppResumedMessage());
                SyncRemindersSafeAsync().SafeFireAndForget(context: "App.WindowResumed");
            }

            window.Resumed += OnWindowResumed;

#if WINDOWS
            window.MinimumWidth = 980;
            window.MinimumHeight = 640;
            window.Width = 1200;
            window.Height = 800;
            window.Title = "Myonic";

            void OnWindowHandlerChanged(object? s, EventArgs e)
            {
                ApplyWindowsTitleBar(window, _themeService.IsDark);
            }

            void OnWindowCreated(object? s, EventArgs e)
            {
                ApplyWindowsTitleBar(window, _themeService.IsDark);
            }

            void OnThemeChanged(bool isDark)
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    ApplyWindowsTitleBar(window, isDark);
                });
            }

            window.HandlerChanged += OnWindowHandlerChanged;
            window.Created += OnWindowCreated;
            _themeService.ThemeChanged += OnThemeChanged;
#endif

            void OnWindowDestroying(object? s, EventArgs e)
            {
                window.Resumed -= OnWindowResumed;
                window.Destroying -= OnWindowDestroying;
#if WINDOWS
                window.HandlerChanged -= OnWindowHandlerChanged;
                window.Created -= OnWindowCreated;
                _themeService.ThemeChanged -= OnThemeChanged;
#endif
            }

            window.Destroying += OnWindowDestroying;

            return window;
        }

        private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            System.Diagnostics.Debug.WriteLine($"[App] UnobservedTaskException: {e.Exception}");
            e.SetObserved();
        }

        private async Task SyncRemindersSafeAsync()
        {
            try
            {
                await _notificationService.SyncScheduledRemindersAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[App] SyncRemindersSafeAsync error: {ex}");
            }
        }

#if WINDOWS
        public static void ApplyWindowsTitleBar(Window window, bool isDark)
        {
            try
            {
                if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWindow)
                {
                    if (nativeWindow.Content is Microsoft.UI.Xaml.FrameworkElement rootElement)
                    {
                        rootElement.RequestedTheme = isDark
                            ? Microsoft.UI.Xaml.ElementTheme.Dark
                            : Microsoft.UI.Xaml.ElementTheme.Light;
                    }

                    var handle = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
                    var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(handle);
                    var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);

                    if (appWindow != null)
                    {
                        var iconPath = Path.Combine(AppContext.BaseDirectory, "appicon.ico");
                        if (File.Exists(iconPath))
                        {
                            appWindow.SetIcon(iconPath);
                        }
                    }

                    if (appWindow?.TitleBar != null && Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported())
                    {
                        var titleBar = appWindow.TitleBar;
                        // Light: #F6F7F6 canvas; Dark: #042325 canvas
                        var bg = isDark
                            ? global::Windows.UI.Color.FromArgb(255, 4, 35, 37)
                            : global::Windows.UI.Color.FromArgb(255, 246, 247, 246);
                        var fg = isDark
                            ? global::Windows.UI.Color.FromArgb(255, 242, 247, 246)
                            : global::Windows.UI.Color.FromArgb(255, 16, 46, 45);
                        var hoverBg = isDark
                            ? global::Windows.UI.Color.FromArgb(255, 11, 74, 77)
                            : global::Windows.UI.Color.FromArgb(255, 221, 245, 242);
                        var inactiveBg = bg;
                        var inactiveFg = global::Windows.UI.Color.FromArgb(255, 132, 147, 145);

                        titleBar.BackgroundColor = bg;
                        titleBar.ForegroundColor = fg;
                        titleBar.ButtonBackgroundColor = bg;
                        titleBar.ButtonForegroundColor = fg;
                        titleBar.ButtonHoverBackgroundColor = hoverBg;
                        titleBar.ButtonHoverForegroundColor = fg;
                        titleBar.ButtonPressedBackgroundColor = hoverBg;
                        titleBar.ButtonPressedForegroundColor = fg;
                        titleBar.ButtonInactiveBackgroundColor = inactiveBg;
                        titleBar.ButtonInactiveForegroundColor = inactiveFg;
                        titleBar.InactiveBackgroundColor = inactiveBg;
                        titleBar.InactiveForegroundColor = inactiveFg;
                    }
                }
            }
            catch
            {
                // Fallback for safety
            }
        }
#endif
    }
}
