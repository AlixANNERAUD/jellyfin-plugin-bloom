using Jellyfin.Plugin.Bloom.Models;
using Jellyfin.Plugin.Bloom.Services;
using Xunit;

namespace Jellyfin.Plugin.Bloom.Tests;

public sealed class FriendAccessTests
{
    private static readonly Guid Me = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Kid = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private static FederationState State(params PeerRecord[] peers) => new() { Peers = [.. peers] };

    private static PeerRecord Alice(List<Guid>? visibleTo) => new() { Id = "alice", Name = "Alice", VisibleTo = visibleTo };

    [Fact]
    public void UsersWhoDontSeeAFriendHaveItsTagBlockedInEveryLanguage()
    {
        var state = State(Alice([Me]));

        Assert.True(FriendAccess.Prepare(state, null, null));
        var restricted = state.Peers;

        // Their own blocked tags stay, first.
        Assert.Equal(["Horror", "Shared by Alice", "Fédération : Alice"], FriendAccess.BlockedTagsFor(Kid, ["Horror"], restricted, []));
        Assert.Equal(["Horror"], FriendAccess.BlockedTagsFor(Me, ["Horror"], restricted, []));

        // Nothing moves once in line.
        Assert.False(FriendAccess.Prepare(state, null, null));
        Assert.Equal(["Horror", "Shared by Alice", "Fédération : Alice"], FriendAccess.BlockedTagsFor(Kid, ["Horror", "Shared by Alice", "Fédération : Alice"], restricted, []));
    }

    [Fact]
    public void AUserAllowedToSeeAFriendLosesItsTagEvenIfBlockedInJellyfin()
    {
        var state = State(Alice([Me, Kid]));
        FriendAccess.Prepare(state, null, null);

        // Jellyfin compares tags case and accents aside.
        Assert.Equal(["Horror"], FriendAccess.BlockedTagsFor(Kid, ["SHARED BY ALICE", "Horror", "federation : alice"], state.Peers, []));
    }

    [Fact]
    public void WhenEveryoneSeesAFriendAgainItsTagsAreReleased()
    {
        var state = State(Alice([Me]));
        FriendAccess.Prepare(state, null, null);
        state.Peers[0].VisibleTo = null;

        Assert.True(FriendAccess.Prepare(state, null, null));

        Assert.Empty(state.Peers[0].BlockedTags);
        Assert.Equal(["Shared by Alice", "Fédération : Alice"], state.ReleasedTags);
        Assert.Equal(["Horror"], FriendAccess.BlockedTagsFor(Kid, ["Horror", "Shared by Alice", "Fédération : Alice"], [], state.ReleasedTags));
    }

    [Fact]
    public void AFriendWhoIsRemovedReleasesItsTags()
    {
        var state = State(Alice([Me]));
        FriendAccess.Prepare(state, null, null);

        Assert.True(FriendAccess.Release(state, state.Peers[0]));
        Assert.False(FriendAccess.Release(state, state.Peers[0]));

        Assert.Equal(["Shared by Alice", "Fédération : Alice"], state.ReleasedTags);
    }

    [Fact]
    public void ARenamedFriendStaysHiddenUnderItsOldAndNewNames()
    {
        // Its items keep the old tag until Jellyfin reads them again.
        var state = State(Alice([Me]));
        FriendAccess.Prepare(state, null, null);
        state.Peers[0].Alias = "Alicia";

        Assert.True(FriendAccess.Prepare(state, null, null));

        Assert.Equal(["Shared by Alice", "Fédération : Alice", "Shared by Alicia", "Fédération : Alicia"], state.Peers[0].BlockedTags);
    }

    [Fact]
    public void AFriendsNewNameIsBlockedBeforeItsItemsAreWritten()
    {
        // During a sync: the friend renamed its server, the store doesn't know yet.
        var state = State(Alice([Me]));

        FriendAccess.Prepare(state, "alice", "Alice B.");

        Assert.Contains("Shared by Alice B.", state.Peers[0].BlockedTags);
        Assert.Contains("Shared by Alice", state.Peers[0].BlockedTags);
    }

    [Fact]
    public void FriendsEveryoneSeesChangeNothing()
    {
        var state = State(Alice(null));

        Assert.False(FriendAccess.Prepare(state, "alice", "Alice"));
        Assert.Empty(state.ReleasedTags);
        Assert.Equal(["Shared by Alice"], FriendAccess.BlockedTagsFor(Kid, ["Shared by Alice"], [], []));
    }
}
