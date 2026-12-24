using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;
using Myonic.Core.Calendar;
using Myonic.Core.Repositories;
using Myonic.Data;
using Myonic.Data.Repositories;
using Myonic.Data.Services;
using Myonic.Pages;
using Myonic.ViewModels;

namespace Myonic
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .UseMauiCommunityToolkit()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                })
                .ConfigureMauiHandlers(handlers =>
                {
#if ANDROID
                    handlers.AddHandler(typeof(Shell), typeof(Myonic.Platforms.Android.CustomShellRenderer));
#endif
                });

#if DEBUG
    		builder.Logging.AddDebug();
#endif

            builder.Services.AddSingleton(_ => new MyonicDatabase(
                Path.Combine(FileSystem.AppDataDirectory, "myonic.db3")));

            // Exercise Library & Records
            builder.Services.AddSingleton<IExerciseRepository, ExerciseRepository>();
            builder.Services.AddSingleton<IPersonalRecordRepository, PersonalRecordRepository>();
            builder.Services.AddTransient<ExercisesViewModel>();
            builder.Services.AddTransient<ExerciseEditViewModel>();
            builder.Services.AddTransient<ExerciseDetailViewModel>();
            builder.Services.AddTransient<PersonalRecordsViewModel>();
            builder.Services.AddTransient<ExercisesPage>();
            builder.Services.AddTransient<ExerciseEditPage>();
            builder.Services.AddTransient<ExerciseDetailPage>();
            builder.Services.AddTransient<PersonalRecordsPage>();

            // Training Programs & Workouts
            builder.Services.AddSingleton<IProgramCycleRepository, ProgramCycleRepository>();
            builder.Services.AddSingleton<Myonic.Core.Services.ITexasMethodProgramBuilder, TexasMethodProgramBuilder>();
            builder.Services.AddTransient<TexasMethodViewModel>();
            builder.Services.AddTransient<TexasMethodPage>();
            builder.Services.AddSingleton<ITrainingProgramRepository, TrainingProgramRepository>();
            builder.Services.AddTransient<ProgramsViewModel>();
            builder.Services.AddTransient<ProgramEditViewModel>();
            builder.Services.AddTransient<WorkoutEditViewModel>();
            builder.Services.AddTransient<ProgramsPage>();
            builder.Services.AddTransient<ProgramEditPage>();
            builder.Services.AddTransient<WorkoutEditPage>();

            // Program Exercises
            builder.Services.AddSingleton<IProgramExerciseRepository, ProgramExerciseRepository>();
            builder.Services.AddTransient<ExercisePickerViewModel>();
            builder.Services.AddTransient<ExercisePickerPage>();
            builder.Services.AddTransient<ProgramExerciseEditViewModel>();
            builder.Services.AddTransient<ProgramExerciseEditPage>();

            // 1RM Calculator
            builder.Services.AddTransient<OneRepMaxViewModel>();
            builder.Services.AddTransient<OneRepMaxPage>();

            // Live Workout Sessions & History
            builder.Services.AddSingleton<IWorkoutSessionRepository, WorkoutSessionRepository>();
            builder.Services.AddTransient<ActiveWorkoutViewModel>();
            builder.Services.AddTransient<ActiveWorkoutPage>();
            builder.Services.AddTransient<WorkoutHistoryViewModel>();
            builder.Services.AddTransient<WorkoutHistoryPage>();
            builder.Services.AddTransient<WorkoutSessionDetailViewModel>();
            builder.Services.AddTransient<WorkoutSessionDetailPage>();

            // Schedule & Unified Calendar
            builder.Services.AddSingleton<IWorkoutScheduleRepository, WorkoutScheduleRepository>();
            builder.Services.AddSingleton<ICalendarService, CalendarService>();
            builder.Services.AddSingleton<ScheduleViewModel>();
            builder.Services.AddTransient<SchedulePage>();

            // Body Measurements & Anthropometry
            builder.Services.AddSingleton<IBodyMeasurementRepository, BodyMeasurementRepository>();
            builder.Services.AddTransient<BodyMeasurementsViewModel>();
            builder.Services.AddTransient<BodyMeasurementEditViewModel>();
            builder.Services.AddTransient<BodyMeasurementsPage>();
            builder.Services.AddTransient<BodyMeasurementEditPage>();

            // Goals & Targets
            builder.Services.AddSingleton<IGoalRepository, GoalRepository>();
            builder.Services.AddTransient<GoalsViewModel>();
            builder.Services.AddTransient<GoalEditViewModel>();
            builder.Services.AddTransient<GoalsPage>();
            builder.Services.AddTransient<GoalEditPage>();

            // Profile
            builder.Services.AddSingleton<IUserProfileRepository, UserProfileRepository>();
            builder.Services.AddTransient<ProgressViewModel>();
            builder.Services.AddTransient<ProgressPage>();
            builder.Services.AddTransient<ProfileViewModel>();
            builder.Services.AddTransient<ProfilePage>();
            builder.Services.AddTransient<ProfileEditViewModel>();
            builder.Services.AddTransient<ProfileEditPage>();
            builder.Services.AddTransient<WelcomeViewModel>();

            // Theme Service, Haptics & Settings
            builder.Services.AddSingleton<Myonic.Services.IThemeService, Myonic.Services.ThemeService>();
            builder.Services.AddSingleton<Myonic.Services.IHapticService, Myonic.Services.HapticService>();
            builder.Services.AddSingleton<Myonic.Services.IActiveWorkoutTracker, Myonic.Services.ActiveWorkoutTracker>();
            builder.Services.AddSingleton<Myonic.Core.Services.IDataBackupService, Myonic.Data.Services.DataBackupService>();
            builder.Services.AddSingleton<Myonic.Core.Services.IAiSettingsService, Myonic.Services.AiSettingsService>();
            builder.Services.AddSingleton<Myonic.Core.Services.IAiAnalysisService>(sp =>
                new Myonic.Data.Services.GeminiAiAnalysisService(
                    sp.GetRequiredService<Myonic.Core.Services.IAiSettingsService>(),
                    sp.GetRequiredService<IWorkoutSessionRepository>(),
                    httpClient: null,
                    goalRepository: sp.GetService<IGoalRepository>(),
                    bodyMeasurementRepository: sp.GetService<IBodyMeasurementRepository>(),
                    personalRecordRepository: sp.GetService<IPersonalRecordRepository>(),
                    userProfileRepository: sp.GetService<IUserProfileRepository>()));
            builder.Services.AddTransient<AiInsightsViewModel>();
            builder.Services.AddTransient<AiInsightsPage>();
            builder.Services.AddSingleton<Myonic.Core.Services.INotificationScheduler, Myonic.Core.Services.NotificationScheduler>();
            builder.Services.AddSingleton<Myonic.Core.Services.INotificationSettingsService, Myonic.Services.NotificationSettingsService>();
            builder.Services.AddSingleton<Myonic.Core.Services.INotificationService, Myonic.Services.NotificationService>();
            builder.Services.AddTransient<SettingsViewModel>();
            builder.Services.AddTransient<SettingsPage>();

            return builder.Build();
        }
    }
}
