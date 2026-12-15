using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Async;
using Myonic.Core.Repositories;
using Myonic.Core.Time;
using Myonic.Pages;

namespace Myonic.Services;

public interface IActiveWorkoutTracker : INotifyPropertyChanged
{
    bool HasActiveSession { get; }
    int? ActiveSessionId { get; }
    string Title { get; }
    string DurationText { get; }
    ICommand ResumeCommand { get; }

    Task RefreshAsync();
    void NotifySessionStarted(int sessionId, string title);
    void SyncWithSession(int sessionId, string title, DateTime startedAtUtc);
    void NotifySessionFinished();
    void SyncClockOnResume();
}

public interface IHasActiveWorkoutTracker
{
    IActiveWorkoutTracker? ActiveWorkoutTracker { get; }
}

public class ActiveWorkoutTracker : ObservableObject, IActiveWorkoutTracker
{
    private readonly IWorkoutSessionRepository _sessionRepo;
    private readonly AsyncExecutionGate _resumeGate = new();
    private IDispatcherTimer? _timer;
    private DateTime? _startedAt;
    private long _stateVersion;

    private bool _hasActiveSession;
    public bool HasActiveSession
    {
        get => _hasActiveSession;
        private set => SetProperty(ref _hasActiveSession, value);
    }

    private int? _activeSessionId;
    public int? ActiveSessionId
    {
        get => _activeSessionId;
        private set => SetProperty(ref _activeSessionId, value);
    }

    private string _title = string.Empty;
    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    private string _durationText = "00:00:00";
    public string DurationText
    {
        get => _durationText;
        private set => SetProperty(ref _durationText, value);
    }

    public ICommand ResumeCommand { get; }

    public ActiveWorkoutTracker(IWorkoutSessionRepository sessionRepo)
    {
        _sessionRepo = sessionRepo;
        ResumeCommand = new AsyncRelayCommand(() =>
        {
            if (!ActiveSessionId.HasValue) return Task.CompletedTask;
            return ShellUiHelper.SafeGoToAsync(
                $"{nameof(ActiveWorkoutPage)}?sessionId={ActiveSessionId.Value}",
                gate: _resumeGate,
                context: "ActiveWorkoutTracker.Resume");
        });
    }

    public async Task RefreshAsync()
    {
        var versionAtStart = Interlocked.Read(ref _stateVersion);
        try
        {
            var active = await _sessionRepo.GetActiveSessionSummaryAsync();
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (Interlocked.Read(ref _stateVersion) != versionAtStart)
                {
                    return;
                }

                if (active != null)
                {
                    ApplyStartedStateOnMainThread(active.Id, active.Title, active.StartedAt);
                }
                else
                {
                    ApplyFinishedStateOnMainThread();
                }
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ActiveWorkoutTracker] RefreshAsync error: {ex}");
        }
    }

    public void NotifySessionStarted(int sessionId, string title)
    {
        Interlocked.Increment(ref _stateVersion);
        var startedAt = DateTime.UtcNow;
        MainThread.BeginInvokeOnMainThread(() => ApplyStartedStateOnMainThread(sessionId, title, startedAt));
    }

    public void SyncWithSession(int sessionId, string title, DateTime startedAtUtc)
    {
        Interlocked.Increment(ref _stateVersion);
        var normalized = DateTimeNormalization.NormalizeStorageToUtc(startedAtUtc);
        MainThread.BeginInvokeOnMainThread(() => ApplyStartedStateOnMainThread(sessionId, title, normalized));
    }

    public void NotifySessionFinished()
    {
        Interlocked.Increment(ref _stateVersion);
        MainThread.BeginInvokeOnMainThread(ApplyFinishedStateOnMainThread);
    }

    public void SyncClockOnResume()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (HasActiveSession && _startedAt.HasValue)
            {
                UpdateDuration();
                EnsureTimerStarted();
            }
        });

        RefreshAsync().SafeFireAndForget(context: "ActiveWorkoutTracker.SyncClockOnResume");
    }

    private void ApplyStartedStateOnMainThread(int sessionId, string title, DateTime startedAt)
    {
        _startedAt = DateTimeNormalization.NormalizeStorageToUtc(startedAt);
        ActiveSessionId = sessionId;
        Title = title;
        HasActiveSession = true;
        UpdateDuration();
        EnsureTimerStarted();
    }

    private void EnsureTimerStarted()
    {
        if (_timer == null)
        {
            var dispatcher = Application.Current?.Dispatcher ?? Dispatcher.GetForCurrentThread();
            if (dispatcher != null)
            {
                _timer = dispatcher.CreateTimer();
                _timer.Interval = TimeSpan.FromSeconds(1);
                _timer.Tick += OnTimerTick;
                _timer.Start();
            }
        }
        else if (!_timer.IsRunning)
        {
            _timer.Start();
        }
    }

    private void ApplyFinishedStateOnMainThread()
    {
        if (_timer != null)
        {
            _timer.Tick -= OnTimerTick;
            _timer.Stop();
            _timer = null;
        }

        HasActiveSession = false;
        ActiveSessionId = null;
        Title = string.Empty;
        DurationText = "00:00:00";
        _startedAt = null;
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        UpdateDuration();
    }

    private void UpdateDuration()
    {
        if (!_startedAt.HasValue) return;

        var elapsed = DateTime.UtcNow - _startedAt.Value;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

        DurationText = elapsed.ToString(@"hh\:mm\:ss");
    }
}
