using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Time;

namespace Myonic.Data.Repositories;

public sealed class UserProfileRepository : IUserProfileRepository
{
    private readonly MyonicDatabase _database;

    public UserProfileRepository(MyonicDatabase database) => _database = database;

    public Task<UserProfile> GetAsync()
    {
        return _database.ReadAsync(async db =>
        {
            var found = await db.FindAsync<UserProfile?>(UserProfile.SingletonId);
            if (found == null)
            {
                return new UserProfile
                {
                    Id = UserProfile.SingletonId,
                    Name = string.Empty,
                    UpdatedAt = DateTime.UtcNow
                };
            }

            return NormalizeLoaded(found);
        });
    }

    public Task SaveAsync(UserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var trimmedName = (profile.Name ?? string.Empty).Trim();
        if (trimmedName.Length > 100)
        {
            trimmedName = trimmedName[..100];
        }

        DateTime? normalizedBirthDate = null;
        if (profile.BirthDate.HasValue)
        {
            var birth = DateTimeNormalization.NormalizeCalendarDate(profile.BirthDate.Value);
            if (birth.Year < UserProfile.MinBirthYear || birth > DateTime.Today)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(profile.BirthDate),
                    $"Дата рождения должна быть между {UserProfile.MinBirthYear} годом и сегодняшним днём.");
            }
            normalizedBirthDate = birth;
        }

        double? normalizedHeight = null;
        if (profile.HeightCm.HasValue)
        {
            var height = profile.HeightCm.Value;
            if (double.IsNaN(height) || double.IsInfinity(height) ||
                height < UserProfile.MinHeightCm || height > UserProfile.MaxHeightCm)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(profile.HeightCm),
                    $"Рост должен быть в диапазоне от {UserProfile.MinHeightCm:0} до {UserProfile.MaxHeightCm:0} см.");
            }
            normalizedHeight = Math.Round(height, 1);
        }

        var toSave = new UserProfile
        {
            Id = UserProfile.SingletonId,
            Name = trimmedName,
            BirthDate = normalizedBirthDate,
            HeightCm = normalizedHeight,
            UpdatedAt = DateTime.UtcNow
        };

        return _database.WriteAsync(conn =>
        {
            conn.InsertOrReplace(toSave);
        });
    }

    private static UserProfile NormalizeLoaded(UserProfile profile)
    {
        profile.Id = UserProfile.SingletonId;
        profile.Name ??= string.Empty;
        profile.BirthDate = DateTimeNormalization.NormalizeCalendarDate(profile.BirthDate);
        profile.UpdatedAt = DateTimeNormalization.NormalizeStorageToUtc(profile.UpdatedAt);
        return profile;
    }
}
