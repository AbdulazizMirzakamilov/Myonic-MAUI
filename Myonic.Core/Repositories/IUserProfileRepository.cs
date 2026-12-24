using Myonic.Core.Models;

namespace Myonic.Core.Repositories;

public interface IUserProfileRepository
{
    Task<UserProfile> GetAsync();
    Task SaveAsync(UserProfile profile);
}
