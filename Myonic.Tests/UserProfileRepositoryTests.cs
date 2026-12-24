using Myonic.Core.Models;
using Myonic.Data;
using Myonic.Data.Migrations;
using Myonic.Data.Repositories;
using Myonic.Data.Services;
using SQLite;

namespace Myonic.Tests;

public class UserProfileRepositoryTests : IAsyncLifetime
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"myonic-profile-{Guid.NewGuid():N}.db3");

    private MyonicDatabase _db = null!;
    private UserProfileRepository _profileRepo = null!;
    private DataBackupService _backupService = null!;

    public async Task InitializeAsync()
    {
        _db = new MyonicDatabase(_dbPath);
        _profileRepo = new UserProfileRepository(_db);
        _backupService = new DataBackupService(_db);
        await _db.GetConnectionAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        foreach (var path in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
        {
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { }
            }
        }
    }

    [Fact]
    public async Task GetAsync_WhenEmpty_ReturnsDefaultSingletonProfile()
    {
        var profile = await _profileRepo.GetAsync();

        Assert.Equal(UserProfile.SingletonId, profile.Id);
        Assert.Equal(string.Empty, profile.Name);
        Assert.Null(profile.BirthDate);
        Assert.Null(profile.HeightCm);
        Assert.Equal(UserProfile.DefaultDisplayName, profile.GetDisplayName());
        Assert.Equal("M", profile.GetInitial());
    }

    [Fact]
    public async Task SaveAndGet_RoundTripsFields_AndKeepsSingleRow()
    {
        await _profileRepo.SaveAsync(new UserProfile
        {
            Id = 999, // Repository enforces singleton Id = 1
            Name = "  александр  ",
            BirthDate = new DateTime(1998, 5, 14, 15, 30, 0),
            HeightCm = 182.46
        });

        await _profileRepo.SaveAsync(new UserProfile
        {
            Name = "Максим",
            BirthDate = new DateTime(2000, 12, 24),
            HeightCm = 180.0
        });

        var loaded = await _profileRepo.GetAsync();
        var conn = await _db.GetConnectionAsync();
        var count = await conn.Table<UserProfile>().CountAsync();

        Assert.Equal(1, count);
        Assert.Equal(UserProfile.SingletonId, loaded.Id);
        Assert.Equal("Максим", loaded.Name);
        Assert.Equal("Максим", loaded.GetDisplayName());
        Assert.Equal("М", loaded.GetInitial());
        Assert.Equal(new DateTime(2000, 12, 24), loaded.BirthDate);
        Assert.Equal(DateTimeKind.Unspecified, loaded.BirthDate!.Value.Kind);
        Assert.Equal(180.0, loaded.HeightCm);
        Assert.Equal(DateTimeKind.Utc, loaded.UpdatedAt.Kind);
    }

    [Fact]
    public void GetAge_CalculatesCorrectlyBeforeOnAndAfterBirthday()
    {
        var profile = new UserProfile { BirthDate = new DateTime(2000, 6, 15) };

        Assert.Equal(25, profile.GetAge(new DateTime(2026, 6, 14)));
        Assert.Equal(26, profile.GetAge(new DateTime(2026, 6, 15)));
        Assert.Equal(26, profile.GetAge(new DateTime(2026, 6, 16)));
        Assert.Null(new UserProfile().GetAge(new DateTime(2026, 6, 15)));
        Assert.Null(profile.GetAge(new DateTime(1999, 1, 1)));
    }

    [Theory]
    [InlineData(49.9)]
    [InlineData(260.1)]
    [InlineData(double.NaN)]
    public async Task SaveAsync_InvalidHeight_ThrowsArgumentOutOfRangeException(double invalidHeight)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _profileRepo.SaveAsync(new UserProfile { Name = "Test", HeightCm = invalidHeight }));
    }

    [Fact]
    public async Task SaveAsync_FutureBirthDate_ThrowsArgumentOutOfRangeException()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _profileRepo.SaveAsync(new UserProfile { Name = "Test", BirthDate = DateTime.Today.AddDays(1) }));
    }

    [Fact]
    public async Task SqliteConstraint_RejectsSecondProfileRow()
    {
        var conn = await _db.GetConnectionAsync();
        await Assert.ThrowsAsync<SQLiteException>(() =>
            conn.ExecuteAsync(
                "INSERT INTO UserProfile (Id, Name, UpdatedAt) VALUES (2, 'Second', '2026-01-01T00:00:00Z')"));
    }

    [Fact]
    public async Task JsonBackup_ExportAndImport_PreservesUserProfile()
    {
        var exportPath = Path.Combine(Path.GetTempPath(), $"myonic-profile-export-{Guid.NewGuid():N}.json");
        try
        {
            await _profileRepo.SaveAsync(new UserProfile
            {
                Name = "Иван",
                BirthDate = new DateTime(1995, 3, 10),
                HeightCm = 178.5
            });

            await _backupService.ExportToJsonAsync(exportPath);
            var json = await File.ReadAllTextAsync(exportPath);

            await _backupService.ClearAllUserDataAsync(keepDefaultExercises: true);
            var cleared = await _profileRepo.GetAsync();
            Assert.Equal(string.Empty, cleared.Name);
            Assert.Null(cleared.BirthDate);
            Assert.Null(cleared.HeightCm);

            var summary = await _backupService.ImportFromJsonAsync(json);
            Assert.True(summary.Success, summary.ErrorMessage);

            var restored = await _profileRepo.GetAsync();
            Assert.Equal("Иван", restored.Name);
            Assert.Equal(new DateTime(1995, 3, 10), restored.BirthDate);
            Assert.Equal(178.5, restored.HeightCm);
        }
        finally
        {
            if (File.Exists(exportPath)) File.Delete(exportPath);
        }
    }

    [Fact]
    public async Task JsonBackup_WithoutUserProfileSection_ImportsSuccessfully()
    {
        const string legacyJson = """
            {
              "metadata": {
                "schemaVersion": 1,
                "appName": "Myonic"
              },
              "exercises": [
                { "id": 1, "name": "Жим лёжа", "type": 0, "isCustom": false }
              ]
            }
            """;

        var summary = await _backupService.ImportFromJsonAsync(legacyJson);
        Assert.True(summary.Success, summary.ErrorMessage);

        var profile = await _profileRepo.GetAsync();
        Assert.Equal(string.Empty, profile.Name);
    }

    [Fact]
    public async Task Migration9_IsLatestVersion_AndCreatesUserProfileTable()
    {
        var conn = await _db.GetConnectionAsync();
        var version = await conn.ExecuteScalarAsync<int>("PRAGMA user_version");
        Assert.Equal(Migrations.LatestVersion, version);
        Assert.True(version >= 9);

        var tableCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'UserProfile'");
        Assert.Equal(1, tableCount);
    }
}
