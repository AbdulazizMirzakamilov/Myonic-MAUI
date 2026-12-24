using Myonic.Core.Models;
using Myonic.Data.Migrations;
using SQLite;

namespace Myonic.Data;

public sealed class MyonicDatabase : IAsyncDisposable
{
    private static readonly Type[] ModelTypes =
    [
        typeof(Exercise), typeof(TrainingProgram), typeof(ProgramWorkout),
        typeof(ProgramExercise), typeof(ScheduledWorkout), typeof(WorkoutSession),
        typeof(WorkoutExercise), typeof(SetEntry), typeof(PersonalRecord),
        typeof(BodyMeasurement), typeof(Goal), typeof(UserProfile), typeof(ProgramCycle)
    ];

    private readonly string _path;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _lifecycleSync = new();
    private readonly Queue<TaskCompletionSource> _waitingShared = new();
    private readonly Queue<TaskCompletionSource> _waitingExclusive = new();
    private int _activeOperations;
    private bool _exclusiveActive;
    private SQLiteAsyncConnection? _connection;
    private bool _disposing;
    private bool _disposed;

    public MyonicDatabase(string databasePath) => _path = databasePath;

    public string DatabasePath => _path;

    /// <summary>Открывает базу при первом обращении и применяет единый механизм миграций.</summary>
    public async Task<SQLiteAsyncConnection> GetConnectionAsync()
    {
        await EnterSharedAsync();
        try
        {
            return await GetOrOpenConnectionCoreAsync();
        }
        finally
        {
            ExitShared();
        }
    }

    public async Task<T> ReadAsync<T>(Func<SQLiteAsyncConnection, Task<T>> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        await EnterSharedAsync();
        try
        {
            var conn = await GetOrOpenConnectionCoreAsync();
            return await operation(conn);
        }
        finally
        {
            ExitShared();
        }
    }

    public async Task<T> ReadTransactionAsync<T>(Func<SQLiteConnection, T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        await EnterSharedAsync();
        try
        {
            var conn = await GetOrOpenConnectionCoreAsync();
            T result = default!;
            await conn.RunInTransactionAsync(syncConn =>
            {
                result = action(syncConn);
            });
            return result;
        }
        finally
        {
            ExitShared();
        }
    }

    public async Task WriteAsync(Action<SQLiteConnection> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        await WriteAsync<object?>(syncConn =>
        {
            action(syncConn);
            return null;
        });
    }

    public async Task<T> WriteAsync<T>(Func<SQLiteConnection, T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        await EnterSharedAsync();
        try
        {
            await _writeLock.WaitAsync();
            try
            {
                var conn = await GetOrOpenConnectionCoreAsync();
                T result = default!;
                await conn.RunInTransactionAsync(syncConn =>
                {
                    result = action(syncConn);
                });
                return result;
            }
            finally
            {
                _writeLock.Release();
            }
        }
        finally
        {
            ExitShared();
        }
    }

    public async Task WriteConnectionAsync(Func<SQLiteAsyncConnection, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        await EnterSharedAsync();
        try
        {
            await _writeLock.WaitAsync();
            try
            {
                var conn = await GetOrOpenConnectionCoreAsync();
                await action(conn);
            }
            finally
            {
                _writeLock.Release();
            }
        }
        finally
        {
            ExitShared();
        }
    }

    private async Task<SQLiteAsyncConnection> GetOrOpenConnectionCoreAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed || _disposing, this);

        var existing = Volatile.Read(ref _connection);
        if (existing is not null) return existing;

        await _initLock.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed || _disposing, this);

            existing = Volatile.Read(ref _connection);
            if (existing is not null) return existing;

            // false = даты хранятся читаемым текстом, а не тиками
            var connection = new SQLiteAsyncConnection(_path, storeDateTimeAsTicks: false);
            try
            {
                await ApplyPragmasAsync(connection);

                // Единый механизм миграций: создание и версионирование всех таблиц схемы
                await Migrator.MigrateAsync(connection);

                // Регистрируем сопоставление моделей sqlite-net (ImplicitPK | AutoIncPK)
                await InitializeMappingsAndHealAsync(connection);

                Volatile.Write(ref _connection, connection);
                return connection;
            }
            catch
            {
                try { await connection.CloseAsync(); } catch { }
                throw;
            }
        }
        finally
        {
            _initLock.Release();
        }
    }

    /// <summary>
    /// Создает атомарную резервную копию базы данных без блокировки и риска повреждения данных.
    /// </summary>
    public async Task BackupAsync(string destinationPath)
    {
        await EnterSharedAsync();
        try
        {
            var conn = await GetOrOpenConnectionCoreAsync();
            var dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tempPath = destinationPath + $".{Guid.NewGuid():N}.tmp";
            try
            {
                await conn.ExecuteAsync("VACUUM INTO ?", tempPath);
                File.Move(tempPath, destinationPath, overwrite: true);
            }
            catch
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { }
                }
                throw;
            }
        }
        finally
        {
            ExitShared();
        }
    }

    public async Task ReplaceDatabaseFileAsync(string validatedBackupPath)
    {
        await EnterExclusiveAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed || _disposing, this);

            var currentConn = Volatile.Read(ref _connection);
            if (currentConn is not null)
            {
                try
                {
                    await currentConn.ExecuteScalarAsync<string>("PRAGMA wal_checkpoint(TRUNCATE)");
                }
                catch
                {
                }

                await currentConn.CloseAsync();
                Volatile.Write(ref _connection, null);
            }

            var rollbackPath = _path + $".prerestore.{Guid.NewGuid():N}.bak";
            var stagingPath = _path + $".staging.{Guid.NewGuid():N}.tmp";
            bool hadExisting = File.Exists(_path);
            if (hadExisting)
            {
                File.Copy(_path, rollbackPath, overwrite: true);
            }

            SQLiteAsyncConnection? newConnection = null;
            try
            {
                // Stage on the same volume and atomically move over the target path
                File.Copy(validatedBackupPath, stagingPath, overwrite: true);
                DeleteWalSidecars(_path);
                File.Move(stagingPath, _path, overwrite: true);
                DeleteWalSidecars(_path);

                newConnection = new SQLiteAsyncConnection(_path, storeDateTimeAsTicks: false);
                await ApplyPragmasAsync(newConnection);

                await Migrator.MigrateAsync(newConnection);
                await InitializeMappingsAndHealAsync(newConnection);

                var integrity = await newConnection.ExecuteScalarAsync<string>("PRAGMA integrity_check");
                if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Восстановленная база данных повреждена: {integrity}");
                }

                var fkViolations = await newConnection.QueryScalarsAsync<string>("PRAGMA foreign_key_check");
                if (fkViolations.Count > 0)
                {
                    throw new InvalidDataException("Нарушена ссылочная целостность в восстановленной базе данных.");
                }

                Volatile.Write(ref _connection, newConnection);
                newConnection = null;
            }
            catch
            {
                if (newConnection is not null)
                {
                    try { await newConnection.CloseAsync(); } catch { }
                }

                if (hadExisting && File.Exists(rollbackPath))
                {
                    try
                    {
                        DeleteWalSidecars(_path);
                        File.Copy(rollbackPath, _path, overwrite: true);
                    }
                    catch
                    {
                    }
                }
                throw;
            }
            finally
            {
                if (File.Exists(stagingPath))
                {
                    try { File.Delete(stagingPath); } catch { }
                }
                if (File.Exists(rollbackPath))
                {
                    try { File.Delete(rollbackPath); } catch { }
                }
            }
        }
        finally
        {
            ExitExclusive();
        }
    }

    private static void DeleteWalSidecars(string dbPath)
    {
        var walPath = dbPath + "-wal";
        var shmPath = dbPath + "-shm";
        if (File.Exists(walPath))
        {
            try { File.Delete(walPath); } catch { }
        }
        if (File.Exists(shmPath))
        {
            try { File.Delete(shmPath); } catch { }
        }
    }

    private static async Task InitializeMappingsAndHealAsync(SQLiteAsyncConnection connection)
    {
        // Регистрируем table mapping (ImplicitPK | AutoIncPK) в памяти без 11 отдельных запросов CreateTable к SQLite;
        // проверку и лечение битых строк (Id = 0) запускаем только если они реально обнаружены чтением.
        await connection.RunInTransactionAsync(conn =>
        {
            foreach (var type in ModelTypes)
            {
                conn.GetMapping(type, CreateFlags.ImplicitPK | CreateFlags.AutoIncPK);
            }

            var hasZeroSession = conn.ExecuteScalar<int>(
                "SELECT EXISTS (SELECT 1 FROM WorkoutSession WHERE Id = 0 AND FinishedAt IS NULL)") > 0;

            if (hasZeroSession)
            {
                conn.Execute("""
                    DELETE FROM PersonalRecord
                    WHERE SetEntryId IN (
                        SELECT se.Id FROM SetEntry se
                        INNER JOIN WorkoutExercise we ON we.Id = se.WorkoutExerciseId
                        INNER JOIN WorkoutSession ws ON ws.Id = we.WorkoutSessionId
                        WHERE ws.Id = 0 AND ws.FinishedAt IS NULL
                    )
                    """);
                conn.Execute("DELETE FROM WorkoutSession WHERE Id = 0 AND FinishedAt IS NULL");
            }

            if (conn.ExecuteScalar<int>("SELECT EXISTS (SELECT 1 FROM ProgramExercise WHERE Id = 0)") > 0)
            {
                var zeroRowIds = conn.QueryScalars<long>("SELECT rowid FROM ProgramExercise WHERE Id = 0 ORDER BY rowid");
                if (zeroRowIds.Count > 0)
                {
                    var nextId = conn.ExecuteScalar<long>("SELECT COALESCE(MAX(Id), 0) + 1 FROM ProgramExercise");
                    foreach (var rowId in zeroRowIds)
                    {
                        conn.Execute("UPDATE ProgramExercise SET Id = ? WHERE rowid = ?", nextId, rowId);
                        nextId++;
                    }
                }
            }
        });
    }

    private static async Task ApplyPragmasAsync(SQLiteAsyncConnection connection)
    {
        await connection.ExecuteScalarAsync<string>("PRAGMA journal_mode = WAL");
        await connection.ExecuteAsync(
            "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA synchronous = NORMAL; PRAGMA temp_store = MEMORY; PRAGMA cache_size = -64000;");
    }

    public async Task CloseConnectionAsync()
    {
        await EnterExclusiveAsync();
        try
        {
            var conn = Volatile.Read(ref _connection);
            if (conn is not null)
            {
                try
                {
                    await conn.ExecuteScalarAsync<string>("PRAGMA wal_checkpoint(TRUNCATE)");
                }
                catch
                {
                }

                await conn.CloseAsync();
                Volatile.Write(ref _connection, null);
            }
        }
        finally
        {
            ExitExclusive();
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_lifecycleSync)
        {
            if (_disposed || _disposing) return;
            _disposing = true;
        }

        await EnterExclusiveAsync(allowDuringDispose: true);
        try
        {
            if (_disposed) return;

            var conn = Volatile.Read(ref _connection);
            if (conn is not null)
            {
                try
                {
                    await conn.CloseAsync();
                }
                catch
                {
                }
                Volatile.Write(ref _connection, null);
            }

            _disposed = true;
        }
        finally
        {
            ExitExclusive();
            _initLock.Dispose();
            _writeLock.Dispose();
        }
    }

    private Task EnterSharedAsync()
    {
        lock (_lifecycleSync)
        {
            ObjectDisposedException.ThrowIf(_disposed || _disposing, this);

            if (!_exclusiveActive && _waitingExclusive.Count == 0)
            {
                _activeOperations++;
                return Task.CompletedTask;
            }

            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waitingShared.Enqueue(tcs);
            return tcs.Task;
        }
    }

    private void ExitShared()
    {
        TaskCompletionSource? nextExclusive = null;
        lock (_lifecycleSync)
        {
            _activeOperations--;
            if (_activeOperations == 0 && !_exclusiveActive && _waitingExclusive.Count > 0)
            {
                _exclusiveActive = true;
                nextExclusive = _waitingExclusive.Dequeue();
            }
        }

        nextExclusive?.TrySetResult();
    }

    private Task EnterExclusiveAsync(bool allowDuringDispose = false)
    {
        lock (_lifecycleSync)
        {
            if (_disposed || (!allowDuringDispose && _disposing))
            {
                throw new ObjectDisposedException(nameof(MyonicDatabase));
            }

            if (!_exclusiveActive && _activeOperations == 0)
            {
                _exclusiveActive = true;
                return Task.CompletedTask;
            }

            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waitingExclusive.Enqueue(tcs);
            return tcs.Task;
        }
    }

    private void ExitExclusive()
    {
        TaskCompletionSource? nextExclusive = null;
        List<TaskCompletionSource>? toWakeShared = null;
        List<TaskCompletionSource>? disposedWaiters = null;

        lock (_lifecycleSync)
        {
            _exclusiveActive = false;

            if (_disposed)
            {
                if (_waitingExclusive.Count > 0 || _waitingShared.Count > 0)
                {
                    disposedWaiters = new List<TaskCompletionSource>(_waitingExclusive.Count + _waitingShared.Count);
                    while (_waitingExclusive.Count > 0) disposedWaiters.Add(_waitingExclusive.Dequeue());
                    while (_waitingShared.Count > 0) disposedWaiters.Add(_waitingShared.Dequeue());
                }
            }
            else if (_disposing)
            {
                if (_waitingShared.Count > 0)
                {
                    disposedWaiters = new List<TaskCompletionSource>(_waitingShared);
                    _waitingShared.Clear();
                }

                if (_waitingExclusive.Count > 0)
                {
                    _exclusiveActive = true;
                    nextExclusive = _waitingExclusive.Dequeue();
                }
            }
            else if (_waitingExclusive.Count > 0)
            {
                _exclusiveActive = true;
                nextExclusive = _waitingExclusive.Dequeue();
            }
            else if (_waitingShared.Count > 0)
            {
                _activeOperations = _waitingShared.Count;
                toWakeShared = new List<TaskCompletionSource>(_waitingShared);
                _waitingShared.Clear();
            }
        }

        if (disposedWaiters != null)
        {
            foreach (var w in disposedWaiters)
            {
                w.TrySetException(new ObjectDisposedException(nameof(MyonicDatabase)));
            }
        }

        nextExclusive?.TrySetResult();

        if (toWakeShared != null)
        {
            foreach (var s in toWakeShared)
            {
                s.TrySetResult();
            }
        }
    }
}
