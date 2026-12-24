using System.Text.Json;
using Myonic.Core.Models;
using Myonic.Data;
using Myonic.Data.Services;
using Xunit;

namespace Myonic.Tests;

public class FkViolation
{
    public string TableName { get; set; } = string.Empty;
    public long RowId { get; set; }
    public string ParentName { get; set; } = string.Empty;
}

public class DataBackupServiceTests : IAsyncLifetime
{
    private readonly string _dbPath;
    private readonly string _backupsDir;
    private MyonicDatabase _database = null!;
    private DataBackupService _service = null!;

    public DataBackupServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"myonic_test_backup_{Guid.NewGuid():N}.db3");
        _backupsDir = Path.Combine(Path.GetTempPath(), $"myonic_test_backups_{Guid.NewGuid():N}");
    }

    public async Task InitializeAsync()
    {
        _database = new MyonicDatabase(_dbPath);
        _service = new DataBackupService(_database);
        Directory.CreateDirectory(_backupsDir);

        // Ensure database initialized with migrations
        await _database.GetConnectionAsync();
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();

        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }

        if (Directory.Exists(_backupsDir))
        {
            try { Directory.Delete(_backupsDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ExportToJsonAsync_ReturnsValidJsonWithAllData()
    {
        var db = await _database.GetConnectionAsync();

        // Get an existing exercise
        var exercise = await db.Table<Exercise>().FirstAsync();

        // Arrange: Insert some test data with valid foreign keys
        var session = new WorkoutSession
        {
            Title = "Грудь + Трицепс",
            StartedAt = DateTime.UtcNow.AddHours(-1),
            FinishedAt = DateTime.UtcNow,
            Comment = "Отличная тренировка"
        };
        await db.InsertAsync(session);

        var workoutExercise = new WorkoutExercise
        {
            WorkoutSessionId = session.Id,
            ExerciseId = exercise.Id,
            Order = 1
        };
        await db.InsertAsync(workoutExercise);

        var set = new SetEntry
        {
            WorkoutExerciseId = workoutExercise.Id,
            SetNumber = 1,
            Weight = 100,
            Reps = 5,
            Rpe = 8.5
        };
        await db.InsertAsync(set);

        var measurement = new BodyMeasurement
        {
            Date = DateTime.Today,
            WeightKg = 82.5,
            BicepsCm = 41.0,
            ChestCm = 112.0
        };
        await db.InsertAsync(measurement);

        var goal = new Goal
        {
            Title = "Жим 120 кг",
            Type = GoalType.ExerciseWeight,
            StartValue = 100,
            TargetValue = 120,
            CurrentValue = 105,
            Status = GoalStatus.Active
        };
        await db.InsertAsync(goal);

        var exportPath = Path.Combine(_backupsDir, "test_export.json");

        // Act
        var resultPath = await _service.ExportToJsonAsync(exportPath);

        // Assert
        Assert.True(File.Exists(resultPath));
        var jsonContent = await File.ReadAllTextAsync(resultPath);
        Assert.False(string.IsNullOrWhiteSpace(jsonContent));

        var root = JsonSerializer.Deserialize<BackupDataRoot>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(root);
        Assert.NotNull(root.Metadata);
        Assert.Equal("Myonic", root.Metadata.AppName);
        Assert.True(root.Metadata.TotalWorkoutsCount >= 1);
        Assert.True(root.Metadata.TotalSetsCount >= 1);
        Assert.True(root.Metadata.TotalMeasurementsCount >= 1);
        Assert.True(root.Metadata.TotalGoalsCount >= 1);

        Assert.Contains(root.Sessions, s => s.Title == "Грудь + Трицепс");
        Assert.Contains(root.SetEntries, s => s.Weight == 100 && s.Reps == 5);
        Assert.Contains(root.BodyMeasurements, m => m.WeightKg == 82.5);
        Assert.Contains(root.Goals, g => g.Title == "Жим 120 кг");
    }

    [Fact]
    public async Task ImportFromJsonAsync_RoundTripRestoresData()
    {
        var db = await _database.GetConnectionAsync();

        // Arrange: Insert initial data
        var session = new WorkoutSession
        {
            Title = "Ноги + Плечи",
            StartedAt = DateTime.UtcNow.AddDays(-2),
            FinishedAt = DateTime.UtcNow.AddDays(-2).AddHours(1)
        };
        await db.InsertAsync(session);

        var goal = new Goal
        {
            Title = "Присед 160 кг",
            Type = GoalType.ExerciseWeight,
            StartValue = 140,
            TargetValue = 160,
            CurrentValue = 150
        };
        await db.InsertAsync(goal);

        var exportPath = Path.Combine(_backupsDir, "roundtrip_export.json");
        await _service.ExportToJsonAsync(exportPath);
        var json = await File.ReadAllTextAsync(exportPath);

        // Clear data
        await _service.ClearAllUserDataAsync(keepDefaultExercises: false);

        var sessionsAfterClear = await db.Table<WorkoutSession>().ToListAsync();
        var goalsAfterClear = await db.Table<Goal>().ToListAsync();
        Assert.Empty(sessionsAfterClear);
        Assert.Empty(goalsAfterClear);

        // Act: Import from JSON
        var summary = await _service.ImportFromJsonAsync(json);

        // Assert
        Assert.True(summary.Success);
        Assert.True(summary.SessionsCount >= 1);
        Assert.True(summary.GoalsCount >= 1);

        var restoredSessions = await db.Table<WorkoutSession>().ToListAsync();
        Assert.Contains(restoredSessions, s => s.Title == "Ноги + Плечи");

        var restoredGoals = await db.Table<Goal>().ToListAsync();
        Assert.Contains(restoredGoals, g => g.Title == "Присед 160 кг");

        // Verify SQLite PRAGMA integrity
        var integrity = await db.ExecuteScalarAsync<string>("PRAGMA integrity_check");
        Assert.Equal("ok", integrity, ignoreCase: true);
    }

    [Fact]
    public async Task ImportFromJsonAsync_CorruptedJson_ReturnsFailureSummary()
    {
        var result = await _service.ImportFromJsonAsync("This is totally not JSON!");
        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task CreateSqliteBackupAsync_And_RestoreSqliteBackupAsync_RestoresState()
    {
        var db = await _database.GetConnectionAsync();

        var goal = new Goal
        {
            Title = "Становая 200 кг",
            Type = GoalType.ExerciseWeight,
            StartValue = 180,
            TargetValue = 200
        };
        await db.InsertAsync(goal);

        // Act: Create SQLite backup
        var backupInfo = await _service.CreateSqliteBackupAsync(_backupsDir);

        Assert.True(File.Exists(backupInfo.FilePath));
        Assert.True(backupInfo.SizeBytes > 0);
        Assert.EndsWith(".db3", backupInfo.FileName);

        // Wipe data in original database
        await _service.ClearAllUserDataAsync(keepDefaultExercises: true);
        var goalsAfterWipe = await (await _database.GetConnectionAsync()).Table<Goal>().ToListAsync();
        Assert.Empty(goalsAfterWipe);

        // Restore from backup
        var restored = await _service.RestoreSqliteBackupAsync(backupInfo.FilePath);
        Assert.True(restored);

        var conn = await _database.GetConnectionAsync();
        var restoredGoals = await conn.Table<Goal>().ToListAsync();
        Assert.Contains(restoredGoals, g => g.Title == "Становая 200 кг");

        var integrity = await conn.ExecuteScalarAsync<string>("PRAGMA integrity_check");
        Assert.Equal("ok", integrity, ignoreCase: true);
    }

    [Fact]
    public async Task RestoreSqliteBackupAsync_NonSqliteFile_ThrowsInvalidDataException()
    {
        var fakePath = Path.Combine(_backupsDir, "fake_backup.db3");
        await File.WriteAllTextAsync(fakePath, "This is not an SQLite database file at all!");

        await Assert.ThrowsAsync<InvalidDataException>(() => _service.RestoreSqliteBackupAsync(fakePath));
    }

    [Fact]
    public async Task ClearAllUserDataAsync_KeepsDefaultExercises()
    {
        var db = await _database.GetConnectionAsync();

        // Custom exercise
        var custom = new Exercise
        {
            Name = "Моё кастомное упражнение",
            Type = ExerciseType.Isolation,
            IsCustom = true
        };
        await db.InsertAsync(custom);

        var goal = new Goal { Title = "Цель для удаления", StartValue = 10, TargetValue = 20 };
        await db.InsertAsync(goal);

        // Act: Clear data keeping default exercises
        await _service.ClearAllUserDataAsync(keepDefaultExercises: true);

        var remainingExercises = await db.Table<Exercise>().ToListAsync();
        Assert.NotEmpty(remainingExercises);
        Assert.All(remainingExercises, e => Assert.False(e.IsCustom));
        Assert.DoesNotContain(remainingExercises, e => e.Name == "Моё кастомное упражнение");

        var remainingGoals = await db.Table<Goal>().ToListAsync();
        Assert.Empty(remainingGoals);
    }

    [Fact]
    public async Task GetAvailableBackupsAsync_ListsFilesAndAllowsDeletion()
    {
        // Create 2 backups with distinct millisecond timestamps
        var b1 = await _service.CreateSqliteBackupAsync(_backupsDir);
        await Task.Delay(20);
        var b2 = await _service.CreateSqliteBackupAsync(_backupsDir);

        var list = await _service.GetAvailableBackupsAsync(_backupsDir);
        Assert.True(list.Count >= 2);
        Assert.Contains(list, x => x.FileName == b1.FileName);
        Assert.Contains(list, x => x.FileName == b2.FileName);

        // Delete one
        var deleted = await _service.DeleteBackupFileAsync(b1.FilePath);
        Assert.True(deleted);

        var listAfterDelete = await _service.GetAvailableBackupsAsync(_backupsDir);
        Assert.DoesNotContain(listAfterDelete, x => x.FileName == b1.FileName);
    }

    [Fact]
    public async Task LargeVolumeRoundtrip_PreservesAllRelationsAndIntegrity()
    {
        var db = await _database.GetConnectionAsync();

        // Insert full training program with workouts and exercises
        var program = new TrainingProgram { Name = "Push Pull Legs 2026", Description = "Годовой цикл", IsArchived = false };
        await db.InsertAsync(program);

        var workout = new ProgramWorkout { ProgramId = program.Id, Name = "День А: Жимовой", Order = 1 };
        await db.InsertAsync(workout);

        var exercise = await db.Table<Exercise>().FirstAsync();
        var progExercise = new ProgramExercise
        {
            ProgramWorkoutId = workout.Id,
            ExerciseId = exercise.Id,
            Order = 1,
            Sets = 4,
            Reps = 8,
            RepsMax = 10
        };
        await db.InsertAsync(progExercise);

        // Insert 5 workout sessions with 15 sets each
        for (int s = 1; s <= 5; s++)
        {
            var session = new WorkoutSession
            {
                Title = $"Сессия {s}",
                StartedAt = DateTime.UtcNow.AddDays(-s),
                FinishedAt = DateTime.UtcNow.AddDays(-s).AddHours(1)
            };
            await db.InsertAsync(session);

            var wExercise = new WorkoutExercise
            {
                WorkoutSessionId = session.Id,
                ExerciseId = exercise.Id,
                Order = 1
            };
            await db.InsertAsync(wExercise);

            for (int r = 1; r <= 15; r++)
            {
                await db.InsertAsync(new SetEntry
                {
                    WorkoutExerciseId = wExercise.Id,
                    SetNumber = r,
                    Weight = 80 + r,
                    Reps = 10,
                    Rpe = 8.0
                });
            }
        }

        // Export to JSON
        var exportPath = Path.Combine(_backupsDir, "large_export.json");
        await _service.ExportToJsonAsync(exportPath);
        var json = await File.ReadAllTextAsync(exportPath);

        // Clear all
        await _service.ClearAllUserDataAsync(keepDefaultExercises: false);

        // Import back
        var summary = await _service.ImportFromJsonAsync(json);
        Assert.True(summary.Success, summary.ErrorMessage);
        Assert.Equal(5, summary.SessionsCount);
        Assert.Equal(75, summary.SetsCount); // 5 sessions * 15 sets
        Assert.Equal(1, summary.ProgramsCount);

        // Check PRAGMA integrity
        var integrity = await db.ExecuteScalarAsync<string>("PRAGMA integrity_check");
        Assert.Equal("ok", integrity, ignoreCase: true);

        // Check foreign key consistency (0 violations)
        var fkCheck = await db.QueryAsync<FkViolation>("SELECT [table] as TableName, rowid as RowId, parent as ParentName FROM pragma_foreign_key_check;");
        Assert.True(fkCheck.Count == 0, $"FK violations: {string.Join(", ", fkCheck.Select(v => $"{v.TableName} row {v.RowId} -> {v.ParentName}"))}");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"hello\":\"world\"}")]
    [InlineData("{\"metadata\":{\"schemaVersion\":1,\"appName\":\"OtherApp\"},\"exercises\":[]}")]
    [InlineData("{\"metadata\":{\"schemaVersion\":1,\"appName\":\"Myonic\"}}")]
    public async Task ImportFromJsonAsync_UnrelatedOrEmptyStructureJson_PreservesExistingData(string badJson)
    {
        var db = await _database.GetConnectionAsync();
        await db.InsertAsync(new Goal { Title = "Важная цель", StartValue = 10, TargetValue = 20 });

        var result = await _service.ImportFromJsonAsync(badJson);

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
        var goals = await db.Table<Goal>().ToListAsync();
        Assert.Single(goals);
        Assert.Equal("Важная цель", goals[0].Title);
    }

    [Fact]
    public async Task ImportFromJsonAsync_ForeignKeyViolation_RollsBackAndPreservesExistingData()
    {
        var db = await _database.GetConnectionAsync();
        await db.InsertAsync(new TrainingProgram { Name = "Моя программа" });
        await db.InsertAsync(new Goal { Title = "Сохранить данные", StartValue = 50, TargetValue = 100 });

        // Construct backup with a SetEntry referencing a non-existent WorkoutExerciseId (999999)
        var invalidRoot = new BackupDataRoot
        {
            Metadata = new BackupMetadata { SchemaVersion = 1, AppName = "Myonic" },
            Exercises = [new Exercise { Id = 1, Name = "Жим лёжа", Type = ExerciseType.Compound }],
            SetEntries =
            [
                new SetEntry
                {
                    Id = 1,
                    WorkoutExerciseId = 999999,
                    SetNumber = 1,
                    Weight = 100,
                    Reps = 5,
                    CompletedAt = DateTime.UtcNow
                }
            ]
        };

        var json = JsonSerializer.Serialize(invalidRoot);
        var result = await _service.ImportFromJsonAsync(json);

        Assert.False(result.Success);
        var programs = await db.Table<TrainingProgram>().ToListAsync();
        var goals = await db.Table<Goal>().ToListAsync();
        Assert.Contains(programs, p => p.Name == "Моя программа");
        Assert.Contains(goals, g => g.Title == "Сохранить данные");
    }

    [Fact]
    public async Task ImportFromJsonAsync_DuplicateIds_PreservesExistingData()
    {
        var db = await _database.GetConnectionAsync();
        await db.InsertAsync(new Goal { Title = "Не удалиться", StartValue = 1, TargetValue = 10 });

        var duplicateRoot = new BackupDataRoot
        {
            Metadata = new BackupMetadata { SchemaVersion = 1, AppName = "Myonic" },
            Exercises =
            [
                new Exercise { Id = 1, Name = "Упр 1", Type = ExerciseType.Compound },
                new Exercise { Id = 1, Name = "Упр 2", Type = ExerciseType.Isolation }
            ]
        };

        var json = JsonSerializer.Serialize(duplicateRoot);
        var result = await _service.ImportFromJsonAsync(json);

        Assert.False(result.Success);
        var goals = await db.Table<Goal>().ToListAsync();
        Assert.Contains(goals, g => g.Title == "Не удалиться");
    }

    [Fact]
    public async Task ImportFromJsonStreamAsync_ValidAndCorruptedStreams_BehaveSafely()
    {
        var db = await _database.GetConnectionAsync();
        await db.InsertAsync(new Goal { Title = "Потоковый тест", StartValue = 10, TargetValue = 30 });

        // 1. Corrupt stream preserves existing data
        using (var badStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"metadata\": { truncated")))
        {
            var failResult = await _service.ImportFromJsonStreamAsync(badStream);
            Assert.False(failResult.Success);
        }

        var afterFail = await db.Table<Goal>().ToListAsync();
        Assert.Contains(afterFail, g => g.Title == "Потоковый тест");

        // 2. Empty stream fails safely
        using (var emptyStream = new MemoryStream())
        {
            var emptyResult = await _service.ImportFromJsonStreamAsync(emptyStream);
            Assert.False(emptyResult.Success);
        }

        // 3. Valid exported stream restores cleanly
        var exportPath = Path.Combine(_backupsDir, "stream_export.json");
        await _service.ExportToJsonAsync(exportPath);
        await _service.ClearAllUserDataAsync(keepDefaultExercises: false);

        await using (var goodStream = File.OpenRead(exportPath))
        {
            var okResult = await _service.ImportFromJsonStreamAsync(goodStream);
            Assert.True(okResult.Success, okResult.ErrorMessage);
        }

        var restored = await db.Table<Goal>().ToListAsync();
        Assert.Contains(restored, g => g.Title == "Потоковый тест");
    }

    [Fact]
    public async Task ImportFromJsonAsync_LegacyV1BackupWithoutOptionalSections_ImportsAndNormalizes()
    {
        // Older v1 export before BodyMeasurements/Goals and PersonalRecord.Reps existed
        const string legacyJson = """
        {
          "metadata": { "schemaVersion": 1, "appName": "Myonic" },
          "exercises": [
            { "id": 1, "name": "Жим лёжа", "type": 0, "isCustom": false, "isArchived": false }
          ],
          "personalRecords": [
            { "id": 1, "exerciseId": 1, "type": 2, "weight": 120, "achievedAt": "2026-01-01T10:00:00Z" }
          ]
        }
        """;

        var result = await _service.ImportFromJsonAsync(legacyJson);

        Assert.True(result.Success, result.ErrorMessage);
        var db = await _database.GetConnectionAsync();
        var prs = await db.Table<PersonalRecord>().ToListAsync();
        Assert.Single(prs);
        Assert.Equal(1, prs[0].Reps);
    }

    [Fact]
    public async Task RestoreSqliteBackupAsync_RejectsEmptyOrForeignSqliteDatabase_AndPreservesLiveData()
    {
        var db = await _database.GetConnectionAsync();
        await db.InsertAsync(new TrainingProgram { Name = "Живая программа" });

        // 1. Empty valid SQLite file (user_version = 0, no tables)
        var emptySqlitePath = Path.Combine(_backupsDir, "empty.db3");
        var emptyConn = new SQLite.SQLiteAsyncConnection(emptySqlitePath);
        await emptyConn.ExecuteAsync("CREATE TABLE Dummy (Id INTEGER PRIMARY KEY)");
        await emptyConn.CloseAsync();

        await Assert.ThrowsAsync<InvalidDataException>(() => _service.RestoreSqliteBackupAsync(emptySqlitePath));

        // 2. Foreign SQLite file with user_version = 1 and unrelated schema
        var foreignSqlitePath = Path.Combine(_backupsDir, "foreign.db3");
        var foreignConn = new SQLite.SQLiteAsyncConnection(foreignSqlitePath);
        await foreignConn.ExecuteAsync("CREATE TABLE Users (Id INTEGER PRIMARY KEY, Email TEXT)");
        await foreignConn.ExecuteAsync("PRAGMA user_version = 1");
        await foreignConn.CloseAsync();

        await Assert.ThrowsAsync<InvalidDataException>(() => _service.RestoreSqliteBackupAsync(foreignSqlitePath));

        // 3. Future schema version
        var futureSqlitePath = Path.Combine(_backupsDir, "future.db3");
        File.Copy(_dbPath, futureSqlitePath, overwrite: true);
        var futureConn = new SQLite.SQLiteAsyncConnection(futureSqlitePath);
        await futureConn.ExecuteAsync("PRAGMA user_version = 999");
        await futureConn.CloseAsync();

        await Assert.ThrowsAsync<InvalidDataException>(() => _service.RestoreSqliteBackupAsync(futureSqlitePath));

        // Verify live database is untouched
        var liveConn = await _database.GetConnectionAsync();
        var programs = await liveConn.Table<TrainingProgram>().ToListAsync();
        Assert.Contains(programs, p => p.Name == "Живая программа");
    }

    [Fact]
    public async Task RestoreSqliteBackupAsync_LegacyV5Backup_RestoresAndMigratesForward()
    {
        var db = await _database.GetConnectionAsync();
        await db.InsertAsync(new TrainingProgram { Name = "До отката" });

        // Create a valid legacy v5 Myonic SQLite database
        var v5Path = Path.Combine(_backupsDir, "legacy_v5.db3");
        var v5Conn = new SQLite.SQLiteAsyncConnection(v5Path, storeDateTimeAsTicks: false);
        foreach (var mig in Myonic.Data.Migrations.Migrations.All.Where(m => m.Version <= 5).OrderBy(m => m.Version))
        {
            await v5Conn.RunInTransactionAsync(conn =>
            {
                foreach (var sql in mig.Statements)
                    conn.Execute(sql);
                conn.Execute($"PRAGMA user_version = {mig.Version}");
            });
        }
        await v5Conn.ExecuteAsync("INSERT INTO TrainingProgram (Name, IsArchived) VALUES (?, 0)", "Из старого бэкапа v5");
        await v5Conn.CloseAsync();

        var restored = await _service.RestoreSqliteBackupAsync(v5Path);

        Assert.True(restored);
        var liveConn = await _database.GetConnectionAsync();
        var version = await liveConn.ExecuteScalarAsync<int>("PRAGMA user_version");
        Assert.Equal(Myonic.Data.Migrations.Migrations.LatestVersion, version);

        var programs = await liveConn.Table<TrainingProgram>().ToListAsync();
        Assert.Contains(programs, p => p.Name == "Из старого бэкапа v5");
        Assert.DoesNotContain(programs, p => p.Name == "До отката");
    }
}
