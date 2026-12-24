using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Myonic.Core.Models;
using Myonic.Core.Services;
using Myonic.Core.Time;
using Myonic.Data.Migrations;

namespace Myonic.Data.Services;

public sealed class DataBackupService : IDataBackupService
{
    private const long MaxBackupJsonBytes = 100 * 1024 * 1024; // 100 MB safety guard
    private const int MinSqliteFileBytes = 100; // Minimum SQLite header size
    private static readonly byte[] SqliteHeaderMagic = Encoding.ASCII.GetBytes("SQLite format 3\0");
    private static readonly CultureInfo RussianCulture = new("ru-RU");

    private static readonly string[] CoreRequiredTables =
    [
        "Exercise",
        "TrainingProgram",
        "ProgramWorkout",
        "ProgramExercise",
        "ScheduledWorkout",
        "WorkoutSession",
        "WorkoutExercise",
        "SetEntry",
        "PersonalRecord"
    ];

    private static readonly string[] V6RequiredTables =
    [
        "BodyMeasurement",
        "Goal"
    ];

    private static readonly string[] V9RequiredTables =
    [
        "UserProfile"
    ];

    private static readonly string[] V10RequiredTables =
    [
        "ProgramCycle"
    ];

    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions ImportJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly MyonicDatabase _database;

    public DataBackupService(MyonicDatabase database)
    {
        _database = database;
    }

    public async Task<string> ExportToJsonAsync(string? targetFilePath = null)
    {
        var snapshot = await _database.ReadTransactionAsync(conn =>
        {
            var exercises = conn.Table<Exercise>().ToList();
            var programs = conn.Table<TrainingProgram>().ToList();
            var workouts = conn.Table<ProgramWorkout>().ToList();
            var programExercises = conn.Table<ProgramExercise>().ToList();
            var schedules = conn.Table<ScheduledWorkout>().ToList();
            var sessions = conn.Table<WorkoutSession>().ToList();
            var workoutExercises = conn.Table<WorkoutExercise>().ToList();
            var setEntries = conn.Table<SetEntry>().ToList();
            var prs = conn.Table<PersonalRecord>().ToList();
            var measurements = conn.Table<BodyMeasurement>().ToList();
            var goals = conn.Table<Goal>().ToList();
            var userProfile = conn.Find<UserProfile?>(UserProfile.SingletonId);
            var programCycles = conn.Table<ProgramCycle>().ToList();

            // Восстанавливаем явный DateTimeKind (UTC для меток времени и Unspecified для календарных дат)
            foreach (var s in schedules)
            {
                s.Date = DateTimeNormalization.NormalizeCalendarDate(s.Date);
                s.OriginalDate = DateTimeNormalization.NormalizeCalendarDate(s.OriginalDate);
            }
            foreach (var s in sessions)
            {
                s.StartedAt = DateTimeNormalization.NormalizeStorageToUtc(s.StartedAt);
                s.FinishedAt = DateTimeNormalization.NormalizeStorageToUtc(s.FinishedAt);
            }
            foreach (var se in setEntries)
            {
                se.CompletedAt = DateTimeNormalization.NormalizeStorageToUtc(se.CompletedAt);
            }
            foreach (var pr in prs)
            {
                pr.AchievedAt = DateTimeNormalization.NormalizeStorageToUtc(pr.AchievedAt);
            }
            foreach (var bm in measurements)
            {
                bm.Date = DateTimeNormalization.NormalizeCalendarDate(bm.Date);
                bm.CreatedAt = DateTimeNormalization.NormalizeStorageToUtc(bm.CreatedAt);
            }
            foreach (var g in goals)
            {
                g.TargetDate = DateTimeNormalization.NormalizeCalendarDate(g.TargetDate);
                g.CreatedAt = DateTimeNormalization.NormalizeStorageToUtc(g.CreatedAt);
                g.AchievedAt = DateTimeNormalization.NormalizeStorageToUtc(g.AchievedAt);
            }
            if (userProfile != null)
            {
                userProfile.Id = UserProfile.SingletonId;
                userProfile.Name ??= string.Empty;
                userProfile.BirthDate = DateTimeNormalization.NormalizeCalendarDate(userProfile.BirthDate);
                userProfile.UpdatedAt = DateTimeNormalization.NormalizeStorageToUtc(userProfile.UpdatedAt);
            }
            foreach (var pc in programCycles)
            {
                pc.UpdatedAt = DateTimeNormalization.NormalizeStorageToUtc(pc.UpdatedAt);
            }

            return new BackupDataRoot
            {
                Metadata = new BackupMetadata
                {
                    SchemaVersion = 1,
                    AppVersion = "1.0",
                    ExportedAt = DateTime.UtcNow,
                    AppName = "Myonic",
                    TotalWorkoutsCount = sessions.Count,
                    TotalSetsCount = setEntries.Count,
                    TotalProgramsCount = programs.Count,
                    TotalExercisesCount = exercises.Count,
                    TotalMeasurementsCount = measurements.Count,
                    TotalGoalsCount = goals.Count
                },
                Exercises = exercises,
                Programs = programs,
                Workouts = workouts,
                ProgramExercises = programExercises,
                Schedules = schedules,
                Sessions = sessions,
                WorkoutExercises = workoutExercises,
                SetEntries = setEntries,
                PersonalRecords = prs,
                BodyMeasurements = measurements,
                Goals = goals,
                UserProfile = userProfile,
                ProgramCycles = programCycles
            };
        });

        var root = snapshot;

        if (string.IsNullOrWhiteSpace(targetFilePath))
        {
            var baseDir = Path.GetDirectoryName(_database.DatabasePath) ?? "";
            var backupDir = Path.Combine(baseDir, "Backups");
            Directory.CreateDirectory(backupDir);
            targetFilePath = Path.Combine(backupDir, $"myonic_export_{DateTime.Now:yyyyMMdd_HHmmss_fff}.json");
        }
        else
        {
            var parent = Path.GetDirectoryName(targetFilePath);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Directory.CreateDirectory(parent);
            }
        }

        var tempPath = targetFilePath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var fileStream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(fileStream, root, ExportJsonOptions);
                await fileStream.FlushAsync();
            }

            File.Move(tempPath, targetFilePath, overwrite: true);
            return targetFilePath;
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

    public async Task<BackupSummary> ImportFromJsonAsync(string jsonContent)
    {
        if (string.IsNullOrWhiteSpace(jsonContent))
        {
            return FailureSummary("Файл пуст или содержит некорректные данные.");
        }

        if (Encoding.UTF8.GetByteCount(jsonContent) > MaxBackupJsonBytes)
        {
            return FailureSummary("Размер JSON-файла превышает допустимый предел (100 МБ).");
        }

        ImportBackupEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<ImportBackupEnvelope>(jsonContent, ImportJsonOptions);
        }
        catch (Exception ex)
        {
            return FailureSummary($"Ошибка разбора JSON: {ex.Message}");
        }

        return await ImportEnvelopeAsync(envelope);
    }

    public async Task<BackupSummary> ImportFromJsonStreamAsync(Stream jsonStream)
    {
        ArgumentNullException.ThrowIfNull(jsonStream);

        if (jsonStream.CanSeek)
        {
            if (jsonStream.Length == 0)
            {
                return FailureSummary("Файл пуст или содержит некорректные данные.");
            }

            if (jsonStream.Length > MaxBackupJsonBytes)
            {
                return FailureSummary("Размер JSON-файла превышает допустимый предел (100 МБ).");
            }
        }

        ImportBackupEnvelope? envelope;
        try
        {
            envelope = await JsonSerializer.DeserializeAsync<ImportBackupEnvelope>(jsonStream, ImportJsonOptions);
        }
        catch (Exception ex)
        {
            return FailureSummary($"Ошибка разбора JSON: {ex.Message}");
        }

        return await ImportEnvelopeAsync(envelope);
    }

    private async Task<BackupSummary> ImportEnvelopeAsync(ImportBackupEnvelope? envelope)
    {
        var validationError = ValidateAndNormalizeEnvelope(envelope);
        if (validationError != null)
        {
            return FailureSummary(validationError);
        }

        var valid = envelope!;

        try
        {
            // All deletions, insertions, and integrity verification execute serialized with lifecycle/write locks
            await _database.WriteAsync(conn =>
            {
                // 1. Clear current tables in reverse topological order (children first)
                conn.Execute("DELETE FROM PersonalRecord");
                conn.Execute("DELETE FROM SetEntry");
                conn.Execute("DELETE FROM WorkoutExercise");
                conn.Execute("DELETE FROM WorkoutSession");
                conn.Execute("DELETE FROM ScheduledWorkout");
                conn.Execute("DELETE FROM ProgramCycle");
                conn.Execute("DELETE FROM ProgramExercise");
                conn.Execute("DELETE FROM ProgramWorkout");
                conn.Execute("DELETE FROM TrainingProgram");
                conn.Execute("DELETE FROM BodyMeasurement");
                conn.Execute("DELETE FROM Goal");
                conn.Execute("DELETE FROM UserProfile");
                conn.Execute("DELETE FROM Exercise");

                // 2. Bulk insert in forward topological order (parents first) preserving explicit IDs
                InsertOrReplaceList(conn, valid.Exercises);
                InsertOrReplaceList(conn, valid.Programs);
                InsertOrReplaceList(conn, valid.Workouts);
                InsertOrReplaceList(conn, valid.ProgramExercises);
                InsertOrReplaceList(conn, valid.Schedules);
                InsertOrReplaceList(conn, valid.Sessions);
                InsertOrReplaceList(conn, valid.WorkoutExercises);
                InsertOrReplaceList(conn, valid.SetEntries);
                InsertOrReplaceList(conn, valid.PersonalRecords);
                InsertOrReplaceList(conn, valid.BodyMeasurements);
                InsertOrReplaceList(conn, valid.Goals);
                if (valid.UserProfile != null)
                {
                    conn.InsertOrReplace(valid.UserProfile);
                }
                InsertOrReplaceList(conn, valid.ProgramCycles);

                // 3. Verify referential integrity BEFORE committing the transaction
                var fkViolations = conn.Query<FkCheckRow>("PRAGMA foreign_key_check");
                if (fkViolations.Count > 0)
                {
                    throw new InvalidDataException("Нарушена ссылочная целостность данных в резервной копии.");
                }
            });

            var integrity = await _database.ReadAsync(db => db.ExecuteScalarAsync<string>("PRAGMA integrity_check"));
            if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
            {
                return FailureSummary($"Ошибка целостности базы после импорта: {integrity}");
            }

            return new BackupSummary
            {
                Success = true,
                ExercisesCount = valid.Exercises?.Count ?? 0,
                ProgramsCount = valid.Programs?.Count ?? 0,
                SessionsCount = valid.Sessions?.Count ?? 0,
                SetsCount = valid.SetEntries?.Count ?? 0,
                RecordsCount = valid.PersonalRecords?.Count ?? 0,
                MeasurementsCount = valid.BodyMeasurements?.Count ?? 0,
                GoalsCount = valid.Goals?.Count ?? 0
            };
        }
        catch (InvalidDataException ex)
        {
            return FailureSummary(ex.Message);
        }
        catch (Exception ex)
        {
            return FailureSummary($"Критическая ошибка при записи в базу: {ex.Message}");
        }
    }

    private static string? ValidateAndNormalizeEnvelope(ImportBackupEnvelope? envelope)
    {
        if (envelope == null || envelope.Metadata == null)
        {
            return "Неверная структура резервной копии Myonic.";
        }

        if (!string.IsNullOrWhiteSpace(envelope.Metadata.AppName) &&
            !string.Equals(envelope.Metadata.AppName.Trim(), "Myonic", StringComparison.OrdinalIgnoreCase))
        {
            return $"Неверный источник резервной копии: {envelope.Metadata.AppName}.";
        }

        if (envelope.Metadata.SchemaVersion < 1 || envelope.Metadata.SchemaVersion > 1)
        {
            return $"Неподдерживаемая версия схемы резервной копии: {envelope.Metadata.SchemaVersion}.";
        }

        bool hasAnySection =
            envelope.Exercises != null ||
            envelope.Programs != null ||
            envelope.Workouts != null ||
            envelope.ProgramExercises != null ||
            envelope.Schedules != null ||
            envelope.Sessions != null ||
            envelope.WorkoutExercises != null ||
            envelope.SetEntries != null ||
            envelope.PersonalRecords != null ||
            envelope.BodyMeasurements != null ||
            envelope.Goals != null ||
            envelope.UserProfile != null ||
            envelope.ProgramCycles != null;

        if (!hasAnySection)
        {
            return "Резервная копия не содержит разделов данных Myonic.";
        }

        if (HasInvalidOrDuplicateIds(envelope.Exercises, e => e.Id) ||
            HasInvalidOrDuplicateIds(envelope.Programs, p => p.Id) ||
            HasInvalidOrDuplicateIds(envelope.Workouts, w => w.Id) ||
            HasInvalidOrDuplicateIds(envelope.ProgramExercises, pe => pe.Id) ||
            HasInvalidOrDuplicateIds(envelope.Schedules, s => s.Id) ||
            HasInvalidOrDuplicateIds(envelope.Sessions, s => s.Id) ||
            HasInvalidOrDuplicateIds(envelope.WorkoutExercises, we => we.Id) ||
            HasInvalidOrDuplicateIds(envelope.SetEntries, se => se.Id) ||
            HasInvalidOrDuplicateIds(envelope.PersonalRecords, pr => pr.Id) ||
            HasInvalidOrDuplicateIds(envelope.BodyMeasurements, bm => bm.Id) ||
            HasInvalidOrDuplicateIds(envelope.Goals, g => g.Id) ||
            HasInvalidOrDuplicateIds(envelope.ProgramCycles, pc => pc.Id))
        {
            return "Резервная копия содержит дублирующиеся или некорректные идентификаторы записей.";
        }

        if (envelope.Exercises?.Any(e => string.IsNullOrWhiteSpace(e.Name)) == true ||
            envelope.Programs?.Any(p => string.IsNullOrWhiteSpace(p.Name)) == true ||
            envelope.Workouts?.Any(w => string.IsNullOrWhiteSpace(w.Name)) == true)
        {
            return "Резервная копия содержит повреждённые записи с пустыми обязательными названиями.";
        }

        // Normalize backward-compatible defaults and DateTime values for older v1 exports
        if (envelope.Schedules != null && envelope.Schedules.Count > 0)
        {
            var idRemap = new Dictionary<int, int>();
            var deduped = new Dictionary<(int ProgramWorkoutId, DateTime Date), ScheduledWorkout>();
            foreach (var sw in envelope.Schedules)
            {
                sw.Date = DateTimeNormalization.NormalizeCalendarDate(sw.Date);
                sw.OriginalDate = DateTimeNormalization.NormalizeCalendarDate(sw.OriginalDate);

                var key = (sw.ProgramWorkoutId, sw.Date);
                if (!deduped.TryGetValue(key, out var existing))
                {
                    deduped[key] = sw;
                }
                else
                {
                    static int StatusPriority(ScheduledWorkoutStatus status) => status switch
                    {
                        ScheduledWorkoutStatus.Completed => 3,
                        ScheduledWorkoutStatus.Cancelled => 2,
                        _ => 1
                    };

                    if (StatusPriority(sw.Status) > StatusPriority(existing.Status))
                    {
                        idRemap[existing.Id] = sw.Id;
                        deduped[key] = sw;
                    }
                    else
                    {
                        idRemap[sw.Id] = existing.Id;
                    }
                }
            }

            if (idRemap.Count > 0 && envelope.Sessions != null)
            {
                foreach (var session in envelope.Sessions)
                {
                    if (session.ScheduledWorkoutId.HasValue &&
                        idRemap.TryGetValue(session.ScheduledWorkoutId.Value, out var keptId))
                    {
                        session.ScheduledWorkoutId = keptId;
                    }
                }
            }

            envelope.Schedules = deduped.Values.OrderBy(s => s.Id).ToList();
        }

        if (envelope.PersonalRecords != null)
        {
            foreach (var pr in envelope.PersonalRecords)
            {
                if (pr.Reps <= 0) pr.Reps = 1;
                pr.AchievedAt = DateTimeNormalization.NormalizeInputToUtc(pr.AchievedAt);
            }
        }

        if (envelope.Sessions != null)
        {
            foreach (var s in envelope.Sessions)
            {
                s.Title ??= string.Empty;
                s.StartedAt = DateTimeNormalization.NormalizeInputToUtc(s.StartedAt);
                s.FinishedAt = DateTimeNormalization.NormalizeInputToUtc(s.FinishedAt);
            }
        }

        if (envelope.SetEntries != null)
        {
            foreach (var se in envelope.SetEntries)
            {
                se.CompletedAt = DateTimeNormalization.NormalizeInputToUtc(se.CompletedAt);
            }
        }

        if (envelope.BodyMeasurements != null)
        {
            foreach (var bm in envelope.BodyMeasurements)
            {
                bm.Date = DateTimeNormalization.NormalizeCalendarDate(bm.Date);
                bm.CreatedAt = DateTimeNormalization.NormalizeInputToUtc(bm.CreatedAt);
            }
        }

        if (envelope.Goals != null)
        {
            foreach (var g in envelope.Goals)
            {
                g.TargetDate = DateTimeNormalization.NormalizeCalendarDate(g.TargetDate);
                g.CreatedAt = DateTimeNormalization.NormalizeInputToUtc(g.CreatedAt);
                g.AchievedAt = DateTimeNormalization.NormalizeInputToUtc(g.AchievedAt);
            }
        }

        if (envelope.UserProfile != null)
        {
            envelope.UserProfile.Id = UserProfile.SingletonId;
            envelope.UserProfile.Name = (envelope.UserProfile.Name ?? string.Empty).Trim();
            if (envelope.UserProfile.Name.Length > 100)
            {
                envelope.UserProfile.Name = envelope.UserProfile.Name[..100];
            }
            envelope.UserProfile.BirthDate = DateTimeNormalization.NormalizeCalendarDate(envelope.UserProfile.BirthDate);
            if (envelope.UserProfile.BirthDate.HasValue &&
                (envelope.UserProfile.BirthDate.Value.Year < UserProfile.MinBirthYear ||
                 envelope.UserProfile.BirthDate.Value > DateTime.Today))
            {
                return "Резервная копия содержит некорректную дату рождения в профиле.";
            }
            if (envelope.UserProfile.HeightCm.HasValue &&
                (double.IsNaN(envelope.UserProfile.HeightCm.Value) ||
                 double.IsInfinity(envelope.UserProfile.HeightCm.Value) ||
                 envelope.UserProfile.HeightCm.Value < UserProfile.MinHeightCm ||
                 envelope.UserProfile.HeightCm.Value > UserProfile.MaxHeightCm))
            {
                return "Резервная копия содержит некорректный рост в профиле.";
            }
            envelope.UserProfile.UpdatedAt = DateTimeNormalization.NormalizeInputToUtc(envelope.UserProfile.UpdatedAt);
        }

        if (envelope.ProgramCycles != null)
        {
            foreach (var pc in envelope.ProgramCycles)
            {
                pc.CycleType ??= string.Empty;
                pc.ConfigJson ??= string.Empty;
                pc.UpdatedAt = DateTimeNormalization.NormalizeInputToUtc(pc.UpdatedAt);
            }
        }

        return null;
    }

    private static bool HasInvalidOrDuplicateIds<T>(IReadOnlyList<T>? items, Func<T, int> idSelector)
    {
        if (items == null || items.Count == 0) return false;
        var seen = new HashSet<int>(items.Count);
        foreach (var item in items)
        {
            if (item == null) return true;
            var id = idSelector(item);
            if (id <= 0 || !seen.Add(id))
            {
                return true;
            }
        }
        return false;
    }

    private static BackupSummary FailureSummary(string errorMessage) => new()
    {
        Success = false,
        ErrorMessage = errorMessage
    };

    public async Task<BackupFileInfo> CreateSqliteBackupAsync(string? targetDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            var baseDir = Path.GetDirectoryName(_database.DatabasePath) ?? "";
            targetDirectory = Path.Combine(baseDir, "Backups");
        }

        Directory.CreateDirectory(targetDirectory);
        var fileName = $"myonic_backup_{DateTime.Now:yyyyMMdd_HHmmss_fff}.db3";
        var destPath = Path.Combine(targetDirectory, fileName);

        await _database.BackupAsync(destPath);

        var fi = new FileInfo(destPath);
        return MapToFileInfo(fi);
    }

    public async Task<bool> RestoreSqliteBackupAsync(string backupFilePath)
    {
        if (!File.Exists(backupFilePath))
        {
            throw new FileNotFoundException("Файл резервной копии не найден.", backupFilePath);
        }

        // Validate SQLite header and minimum size
        await using (var stream = File.OpenRead(backupFilePath))
        {
            if (stream.Length < MinSqliteFileBytes)
            {
                throw new InvalidDataException("Файл повреждён или не является базой данных SQLite.");
            }

            var buffer = new byte[16];
            await stream.ReadExactlyAsync(buffer, 0, 16);
            if (!buffer.SequenceEqual(SqliteHeaderMagic))
            {
                throw new InvalidDataException("Файл не является корректной базой данных SQLite (неверная сигнатура заголовка).");
            }
        }

        // Validate integrity, Myonic schema, migration compatibility, and FK consistency in an isolated copy
        var tempVerifyPath = Path.Combine(Path.GetTempPath(), $"myonic_verify_{Guid.NewGuid():N}.db3");
        try
        {
            File.Copy(backupFilePath, tempVerifyPath, overwrite: true);
            var verifyConn = new SQLite.SQLiteAsyncConnection(tempVerifyPath, storeDateTimeAsTicks: false);
            try
            {
                var verifyIntegrity = await verifyConn.ExecuteScalarAsync<string>("PRAGMA integrity_check");
                if (!string.Equals(verifyIntegrity, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Файл резервной копии повреждён: {verifyIntegrity}");
                }

                var userVersion = await verifyConn.ExecuteScalarAsync<int>("PRAGMA user_version");
                if (userVersion < 1 || userVersion > Migrator.LatestVersion)
                {
                    throw new InvalidDataException(
                        $"Файл не соответствует поддерживаемой схеме Myonic (версия схемы: {userVersion}).");
                }

                var tableNames = (await verifyConn.QueryScalarsAsync<string>(
                    "SELECT name FROM sqlite_master WHERE type = 'table'"))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var requiredTable in CoreRequiredTables)
                {
                    if (!tableNames.Contains(requiredTable))
                    {
                        throw new InvalidDataException(
                            $"Файл не является базой данных Myonic (отсутствует таблица {requiredTable}).");
                    }
                }

                if (userVersion >= 6)
                {
                    foreach (var v6Table in V6RequiredTables)
                    {
                        if (!tableNames.Contains(v6Table))
                        {
                            throw new InvalidDataException(
                                $"Файл не соответствует схеме Myonic (отсутствует таблица {v6Table}).");
                        }
                    }
                }

                if (userVersion >= 9)
                {
                    foreach (var v9Table in V9RequiredTables)
                    {
                        if (!tableNames.Contains(v9Table))
                        {
                            throw new InvalidDataException(
                                $"Файл не соответствует схеме Myonic (отсутствует таблица {v9Table}).");
                        }
                    }
                }

                if (userVersion >= 10)
                {
                    foreach (var v10Table in V10RequiredTables)
                    {
                        if (!tableNames.Contains(v10Table))
                        {
                            throw new InvalidDataException(
                                $"Файл не соответствует схеме Myonic (отсутствует таблица {v10Table}).");
                        }
                    }
                }

                // Verify forward migration and referential integrity before touching the live DB
                await verifyConn.ExecuteAsync("PRAGMA foreign_keys = ON");
                await Migrator.MigrateAsync(verifyConn);

                var fkViolations = await verifyConn.QueryScalarsAsync<string>("PRAGMA foreign_key_check");
                if (fkViolations.Count > 0)
                {
                    throw new InvalidDataException("Нарушена ссылочная целостность в файле резервной копии.");
                }
            }
            finally
            {
                await verifyConn.CloseAsync();
            }
        }
        finally
        {
            DeleteFileAndSidecars(tempVerifyPath);
        }

        // Atomically replace database file under exclusive init lock with rollback protection
        await _database.ReplaceDatabaseFileAsync(backupFilePath);

        return true;
    }

    private static void DeleteFileAndSidecars(string dbPath)
    {
        foreach (var path in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
        {
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { }
            }
        }
    }

    public Task<IReadOnlyList<BackupFileInfo>> GetAvailableBackupsAsync(string? directory = null)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            var baseDir = Path.GetDirectoryName(_database.DatabasePath) ?? "";
            directory = Path.Combine(baseDir, "Backups");
        }

        if (!Directory.Exists(directory))
        {
            return Task.FromResult<IReadOnlyList<BackupFileInfo>>([]);
        }

        var dirInfo = new DirectoryInfo(directory);
        var files = dirInfo.GetFiles("*.*")
            .Where(f => f.Extension.Equals(".db3", StringComparison.OrdinalIgnoreCase)
                     || f.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.CreationTimeUtc)
            .Select(MapToFileInfo)
            .ToList();

        return Task.FromResult<IReadOnlyList<BackupFileInfo>>(files);
    }

    public Task<bool> DeleteBackupFileAsync(string backupFilePath)
    {
        if (File.Exists(backupFilePath))
        {
            File.Delete(backupFilePath);
            return Task.FromResult(true);
        }
        return Task.FromResult(false);
    }

    public Task ClearAllUserDataAsync(bool keepDefaultExercises = true)
    {
        return _database.WriteConnectionAsync(async db =>
        {
            await db.ExecuteAsync("PRAGMA foreign_keys = ON");

            await db.RunInTransactionAsync(conn =>
            {
                conn.Execute("DELETE FROM PersonalRecord");
                conn.Execute("DELETE FROM SetEntry");
                conn.Execute("DELETE FROM WorkoutExercise");
                conn.Execute("DELETE FROM WorkoutSession");
                conn.Execute("DELETE FROM ProgramCycle");
                conn.Execute("DELETE FROM ProgramExercise");
                conn.Execute("DELETE FROM ProgramWorkout");
                conn.Execute("DELETE FROM TrainingProgram");
                conn.Execute("DELETE FROM ScheduledWorkout");
                conn.Execute("DELETE FROM BodyMeasurement");
                conn.Execute("DELETE FROM Goal");
                conn.Execute("DELETE FROM UserProfile");

                if (keepDefaultExercises)
                {
                    conn.Execute("DELETE FROM Exercise WHERE IsCustom = 1");
                }
                else
                {
                    conn.Execute("DELETE FROM Exercise");
                }
            });

            await db.ExecuteAsync("VACUUM");
        });
    }

    private static void InsertOrReplaceList<T>(SQLite.SQLiteConnection conn, IEnumerable<T>? items)
    {
        if (items == null) return;
        foreach (var item in items)
        {
            conn.InsertOrReplace(item);
        }
    }

    private static BackupFileInfo MapToFileInfo(FileInfo fi)
    {
        var sizeKb = fi.Length / 1024.0;
        var sizeText = sizeKb >= 1024
            ? $"{sizeKb / 1024.0:F2} МБ"
            : $"{Math.Max(1, Math.Round(sizeKb)):F0} КБ";

        return new BackupFileInfo
        {
            FilePath = fi.FullName,
            FileName = fi.Name,
            SizeBytes = fi.Length,
            CreatedAt = fi.CreationTime,
            SizeFormatted = sizeText,
            DateFormatted = fi.CreationTime.ToString("d MMMM yyyy, HH:mm", RussianCulture)
        };
    }

    private sealed class ImportBackupEnvelope
    {
        public BackupMetadata? Metadata { get; set; }
        public List<Exercise>? Exercises { get; set; }
        public List<TrainingProgram>? Programs { get; set; }
        public List<ProgramWorkout>? Workouts { get; set; }
        public List<ProgramExercise>? ProgramExercises { get; set; }
        public List<ScheduledWorkout>? Schedules { get; set; }
        public List<WorkoutSession>? Sessions { get; set; }
        public List<WorkoutExercise>? WorkoutExercises { get; set; }
        public List<SetEntry>? SetEntries { get; set; }
        public List<PersonalRecord>? PersonalRecords { get; set; }
        public List<BodyMeasurement>? BodyMeasurements { get; set; }
        public List<Goal>? Goals { get; set; }
        public UserProfile? UserProfile { get; set; }
        public List<ProgramCycle>? ProgramCycles { get; set; }
    }

    private sealed class FkCheckRow
    {
        public string Table { get; set; } = string.Empty;
    }
}
