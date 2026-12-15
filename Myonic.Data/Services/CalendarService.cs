using Myonic.Core.Calendar;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Time;

namespace Myonic.Data.Services;

public sealed class CalendarService : ICalendarService
{
    private readonly IWorkoutSessionRepository _sessionRepo;
    private readonly IWorkoutScheduleRepository _scheduleRepo;

    public CalendarService(
        IWorkoutSessionRepository sessionRepo,
        IWorkoutScheduleRepository scheduleRepo)
    {
        _sessionRepo = sessionRepo;
        _scheduleRepo = scheduleRepo;
    }

    public async Task<IReadOnlyList<CalendarWorkoutItem>> GetWorkoutsForDateAsync(DateTime date)
    {
        var targetDate = DateTimeNormalization.NormalizeCalendarDate(date);
        var today = DateTimeNormalization.NormalizeCalendarDate(DateTime.Today);
        var result = new List<CalendarWorkoutItem>();

        // 1. Completed sessions for this date
        var completedSessions = await _sessionRepo.GetSessionsForDateAsync(targetDate);
        var completedTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var completedScheduledWorkoutIds = new HashSet<int>();

        foreach (var session in completedSessions)
        {
            if (session.ScheduledWorkoutId.HasValue)
                completedScheduledWorkoutIds.Add(session.ScheduledWorkoutId.Value);

            var title = string.IsNullOrWhiteSpace(session.Title) ? "Тренировка" : session.Title.Trim();
            completedTitles.Add(title);

            var startedUtc = DateTimeNormalization.NormalizeStorageToUtc(session.StartedAt);
            var startedLocal = startedUtc.ToLocalTime();
            var timeText = startedLocal.ToString("HH:mm");
            var durationText = string.Empty;
            if (session.FinishedAt.HasValue)
            {
                var finishedUtc = DateTimeNormalization.NormalizeStorageToUtc(session.FinishedAt.Value);
                var duration = finishedUtc - startedUtc;
                var minutes = (int)Math.Max(1, Math.Round(duration.TotalMinutes));
                durationText = $"{minutes} мин";
            }

            var exercisesCount = session.Exercises?.Count ?? 0;
            var setsCount = session.Exercises?.Sum(e => e.Sets?.Count ?? 0) ?? 0;
            var summaryText = exercisesCount > 0
                ? $"{exercisesCount} упр. • {setsCount} подходов"
                : "Без упражнений";

            var completedExercises = new List<CalendarCompletedExerciseItem>();
            if (session.Exercises != null)
            {
                foreach (var ex in session.Exercises)
                {
                    var setsSummary = ex.Sets?
                        .Select(s => s.Rpe.HasValue
                            ? $"{s.Weight} кг × {s.Reps} @ {s.Rpe.Value:0.#}"
                            : $"{s.Weight} кг × {s.Reps}")
                        .ToList() ?? [];

                    completedExercises.Add(new CalendarCompletedExerciseItem
                    {
                        ExerciseName = ex.ExerciseName,
                        SetsSummary = setsSummary
                    });
                }
            }

            result.Add(new CalendarWorkoutItem
            {
                SessionId = session.Id,
                Title = title,
                ScheduledDate = startedLocal.Date,
                TimeText = timeText,
                DurationText = durationText,
                Status = CalendarWorkoutStatus.Completed,
                ExercisesCount = exercisesCount,
                SetsCount = setsCount,
                SummaryText = summaryText,
                CompletedExercises = completedExercises
            });
        }

        // 2. Planned workouts for this date
        var plannedWorkouts = await _scheduleRepo.GetPlannedWorkoutsForDateAsync(targetDate);

        foreach (var p in plannedWorkouts)
        {
            var pTitle = p.WorkoutName?.Trim() ?? string.Empty;

            // Check if this planned workout was completed via link, status, or exact title match
            var isCompleted = p.Status == ScheduledWorkoutStatus.Completed ||
                (p.ScheduledWorkoutId.HasValue && completedScheduledWorkoutIds.Contains(p.ScheduledWorkoutId.Value)) ||
                completedTitles.Contains(pTitle);

            // If already completed, do NOT add a duplicate card
            if (isCompleted)
            {
                continue;
            }

            var status = targetDate < today
                ? CalendarWorkoutStatus.Missed
                : CalendarWorkoutStatus.Planned;

            var summaryText = p.ExerciseCount > 0
                ? $"{p.ExerciseCount} запланированных упражнений"
                : "План не содержит упражнений";

            result.Add(new CalendarWorkoutItem
            {
                ScheduledWorkoutId = p.ScheduledWorkoutId,
                ProgramWorkoutId = p.ProgramWorkoutId,
                Title = pTitle,
                ProgramName = p.ProgramName,
                ScheduledDate = targetDate.Date,
                Status = status,
                ExercisesCount = p.ExerciseCount,
                SummaryText = summaryText,
                PlannedExercises = p.Exercises
            });
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<DateTime, CalendarDayIndicators>> GetIndicatorsForRangeAsync(
        DateTime fromDate,
        DateTime toDate)
    {
        var start = DateTimeNormalization.NormalizeCalendarDate(fromDate);
        var end = DateTimeNormalization.NormalizeCalendarDate(toDate);

        // 1. Completed dates in range (passing local dates returns local calendar dates)
        var completedDates = (await _sessionRepo.GetCompletedSessionDatesAsync(
                DateTime.SpecifyKind(start, DateTimeKind.Local),
                DateTime.SpecifyKind(end.AddDays(1), DateTimeKind.Local)))
            .ToHashSet();

        // 2. Per-workout active scheduled dates in range (accounts for moves, cancellations, and completions)
        var scheduledDates = await _scheduleRepo.GetActiveScheduledDatesForRangeAsync(start, end);

        var today = DateTimeNormalization.NormalizeCalendarDate(DateTime.Today);
        var indicators = new Dictionary<DateTime, CalendarDayIndicators>();

        for (var date = start; date <= end; date = date.AddDays(1))
        {
            var hasCompleted = completedDates.Contains(date);
            var isScheduledDay = scheduledDates.Contains(date);

            var hasPlanned = false;
            var hasMissed = false;

            if (isScheduledDay && !hasCompleted)
            {
                if (date < today)
                {
                    hasMissed = true;
                }
                else
                {
                    hasPlanned = true;
                }
            }

            indicators[date] = new CalendarDayIndicators
            {
                HasCompleted = hasCompleted,
                HasPlanned = hasPlanned,
                HasMissed = hasMissed
            };
        }

        return indicators;
    }
}

