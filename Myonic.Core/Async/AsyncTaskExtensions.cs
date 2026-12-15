using System.Diagnostics;

namespace Myonic.Core.Async;

/// <summary>
/// Thread-safe non-reentrant execution gate to prevent concurrent double-taps
/// and overlapping asynchronous actions.
/// </summary>
public sealed class AsyncExecutionGate
{
    private int _isRunning;

    public bool IsRunning => Volatile.Read(ref _isRunning) == 1;

    /// <summary>
    /// Executes <paramref name="action"/> if no execution is currently in progress.
    /// Always releases the gate in a <c>finally</c> block.
    /// </summary>
    public async Task<bool> TryRunAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (Interlocked.CompareExchange(ref _isRunning, 1, 0) != 0)
            return false;

        try
        {
            await action();
            return true;
        }
        finally
        {
            Volatile.Write(ref _isRunning, 0);
        }
    }
}

/// <summary>
/// Coordinates rapid consecutive requests so older in-flight requests are
/// cancelled cleanly and their stale results can be ignored.
/// </summary>
public sealed class LatestRequestCoordinator : IDisposable
{
    private readonly object _lock = new();
    private CancellationTokenSource? _currentCts;
    private long _version;
    private bool _isDisposed;

    public long CurrentVersion => Volatile.Read(ref _version);

    /// <summary>
    /// Starts a new request generation, cancels any previous in-flight request,
    /// and returns a <see cref="CancellationToken"/> tied to the new request.
    /// </summary>
    public CancellationToken BeginRequest(out long version)
    {
        var nextCts = new CancellationTokenSource();
        CancellationTokenSource? previousCts;

        lock (_lock)
        {
            if (_isDisposed)
            {
                nextCts.Cancel();
                nextCts.Dispose();
                version = Volatile.Read(ref _version);
                return new CancellationToken(canceled: true);
            }

            version = Interlocked.Increment(ref _version);
            previousCts = _currentCts;
            _currentCts = nextCts;
        }

        if (previousCts != null)
        {
            try
            {
                previousCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                previousCts.Dispose();
            }
        }

        return nextCts.Token;
    }

    /// <summary>
    /// Checks whether <paramref name="version"/> is still the latest active request
    /// and cancellation has not been requested.
    /// </summary>
    public bool IsCurrent(long version, CancellationToken token = default)
    {
        return !_isDisposed
            && !token.IsCancellationRequested
            && Volatile.Read(ref _version) == version;
    }

    /// <summary>
    /// Cancels the active request without disposing the coordinator itself.
    /// </summary>
    public void CancelCurrent()
    {
        CancellationTokenSource? current;
        lock (_lock)
        {
            Interlocked.Increment(ref _version);
            current = _currentCts;
            _currentCts = null;
        }

        if (current != null)
        {
            try
            {
                current.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                current.Dispose();
            }
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? current;
        lock (_lock)
        {
            if (_isDisposed) return;
            _isDisposed = true;
            Interlocked.Increment(ref _version);
            current = _currentCts;
            _currentCts = null;
        }

        if (current != null)
        {
            try
            {
                current.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                current.Dispose();
            }
        }
    }
}

public static class AsyncTaskExtensions
{
    /// <summary>
    /// Safely observes a fire-and-forget task so exceptions never become unobserved,
    /// while ignoring expected <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async void SafeFireAndForget(
        this Task task,
        Action<Exception>? onException = null,
        string? context = null)
    {
        if (task is null) return;

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancellation is an expected control-flow signal
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SafeFireAndForget{(string.IsNullOrEmpty(context) ? "" : $":{context}")}] {ex}");
            onException?.Invoke(ex);
        }
    }
}
