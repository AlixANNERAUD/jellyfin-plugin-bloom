using System.Threading.Tasks;
using Jellyfin.Data.Events.Users;
using MediaBrowser.Controller.Events;

namespace Jellyfin.Plugin.Bloom.Services;

/// <summary>
/// A user created on this server doesn't see the items of the friends only some users see.
/// </summary>
public sealed class FriendAccessForNewUsers : IEventConsumer<UserCreatedEventArgs>
{
    private readonly FriendAccess _access;

    /// <summary>
    /// Initializes a new instance of the <see cref="FriendAccessForNewUsers"/> class.
    /// </summary>
    /// <param name="access">Friend access.</param>
    public FriendAccessForNewUsers(FriendAccess access)
    {
        _access = access;
    }

    /// <inheritdoc />
    public Task OnEvent(UserCreatedEventArgs eventArgs) => _access.ApplyAsync(newUser: eventArgs.Argument);
}
