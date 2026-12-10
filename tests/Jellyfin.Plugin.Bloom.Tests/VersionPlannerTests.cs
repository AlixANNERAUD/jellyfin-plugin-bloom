using Jellyfin.Plugin.Bloom.Services;
using Xunit;

namespace Jellyfin.Plugin.Bloom.Tests;

public sealed class VersionPlannerTests
{
    private static readonly Guid Mine = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid MineToo = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Alice = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Claire = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    private static VersionCandidate Movie(Guid id, bool federated, int width, Guid? primary = null, params string[] keys)
        => new(id, federated, keys.Length == 0 ? ["tmdb:1"] : keys, width, primary);

    private static readonly Guid Me = Guid.Parse("00000000-0000-0000-0000-0000000000e1");
    private static readonly Guid Kid = Guid.Parse("00000000-0000-0000-0000-0000000000e2");

    private static VersionCandidate Restricted(Guid id, int width, Guid[] audience, Guid? primary = null)
        => new(id, true, ["tmdb:1"], width, primary, audience);

    [Fact]
    public void OurCopyStandsForAFriendOnlySomeUsersSee()
    {
        // Jellyfin leaves the friend's copy out of the version picker of those who don't see it.
        var plan = VersionPlanner.Plan([Movie(Mine, false, 1920), Restricted(Alice, 3840, [Me])], enabled: true);

        Assert.Equal(Mine, plan[Alice]);
    }

    [Fact]
    public void AFriendEveryoneSeesStandsForOneOnlySomeUsersSee()
    {
        // Even when that one is better, and was shown so far: users who don't see it would see neither.
        var plan = VersionPlanner.Plan([Restricted(Alice, 3840, [Me]), Movie(Claire, true, 1920, primary: Alice)], enabled: true);

        Assert.Equal(Claire, plan[Alice]);
        Assert.Null(plan[Claire]);
    }

    [Fact]
    public void CopiesSeenByDifferentUsersStayApart()
    {
        var plan = VersionPlanner.Plan([Restricted(Alice, 3840, [Me]), Restricted(Claire, 1920, [Kid])], enabled: true);

        Assert.Null(plan[Alice]);
        Assert.Null(plan[Claire]);
    }

    [Fact]
    public void ACopyGoesBehindOneSeenByMoreUsers()
    {
        var plan = VersionPlanner.Plan([Restricted(Alice, 3840, [Me]), Restricted(Claire, 1920, [Me, Kid])], enabled: true);

        Assert.Equal(Claire, plan[Alice]);
        Assert.True(VersionPlanner.Covers(null, [Me]));
        Assert.False(VersionPlanner.Covers([Me], null));
    }

    [Fact]
    public void AFriendsCopyBecomesAVersionOfOurs()
    {
        // Even when the friend's copy is better: ours stays the movie (and plays by default).
        var plan = VersionPlanner.Plan([Movie(Mine, false, 1920), Movie(Alice, true, 3840)], enabled: true);

        Assert.Equal(Mine, plan[Alice]);
        Assert.False(plan.ContainsKey(Mine));
    }

    [Fact]
    public void CopiesOfSeveralFriendsAreGroupedBehindTheBestOne()
    {
        var plan = VersionPlanner.Plan([Movie(Alice, true, 1920), Movie(Claire, true, 3840)], enabled: true);

        Assert.Equal(Claire, plan[Alice]);
        Assert.Null(plan[Claire]);
    }

    [Fact]
    public void CopiesOnlyFriendsHaveAreListedTogetherTheDefaultOneFirst()
    {
        var bruno = Guid.Parse("00000000-0000-0000-0000-00000000000b");
        var movies = new[]
        {
            Movie(Alice, true, 1280), Movie(bruno, true, 1920), Movie(Claire, true, 3840),
            Movie(Mine, false, 1920, null, "tmdb:2"), Movie(MineToo, true, 3840, null, "tmdb:2")
        };
        var plan = VersionPlanner.Plan(movies, enabled: true);

        var groups = VersionPlanner.FriendsOnlyGroups(movies, plan);

        // Claire's 4K plays by default, then from the best to the worst; every copy knows the whole group.
        Assert.Equal([Claire, bruno, Alice], groups[Alice]);
        Assert.Same(groups[Alice], groups[Claire]);
        Assert.Equal(3, groups.Count);

        // A movie we have shows our poster: not listed. Nor anything when versions are not grouped.
        Assert.Empty(VersionPlanner.FriendsOnlyGroups(movies, VersionPlanner.Plan(movies, enabled: false)));
    }

    [Fact]
    public void AnExistingGroupOfFriendsCopiesDoesNotMoveAround()
    {
        var plan = VersionPlanner.Plan([Movie(Alice, true, 1920), Movie(Claire, true, 3840, primary: Alice)], enabled: true);

        Assert.Null(plan[Alice]);
        Assert.Equal(Alice, plan[Claire]);
    }

    [Fact]
    public void WhenWeGetTheMovieOurCopyTakesOver()
    {
        var plan = VersionPlanner.Plan([Movie(Alice, true, 1920), Movie(Claire, true, 3840, primary: Alice), Movie(Mine, false, 1280)], enabled: true);

        Assert.Equal(Mine, plan[Alice]);
        Assert.Equal(Mine, plan[Claire]);
    }

    [Fact]
    public void OurOwnVersionsAreLeftAsTheyAre()
    {
        // MineToo is one of our versions of Mine: the friend's copy joins Mine, nothing else changes.
        var plan = VersionPlanner.Plan([Movie(MineToo, false, 3840, primary: Mine), Movie(Mine, false, 1920), Movie(Alice, true, 1280)], enabled: true);

        Assert.Equal(Mine, plan[Alice]);
        Assert.Single(plan);
    }

    [Fact]
    public void CopiesAreMatchedThroughAnyProviderId()
    {
        var plan = VersionPlanner.Plan(
            [Movie(Mine, false, 1920, null, "imdb:tt1"), Movie(Alice, true, 1920, null, "tmdb:1", "imdb:tt1"), Movie(Claire, true, 1920, null, "tmdb:1")],
            enabled: true);

        Assert.Equal(Mine, plan[Alice]);
        Assert.Equal(Mine, plan[Claire]);
    }

    [Fact]
    public void DifferentMoviesAreNeverGrouped()
    {
        var plan = VersionPlanner.Plan([Movie(Mine, false, 1920, null, "tmdb:1"), Movie(Alice, true, 1920, null, "tmdb:2"), Movie(Claire, true, 1920, null)], enabled: true);

        Assert.Null(plan[Alice]);
        Assert.Equal(Mine, plan[Claire]);
    }

    [Fact]
    public void TurningItOffDetachesEveryFriendsCopy()
    {
        var plan = VersionPlanner.Plan([Movie(Mine, false, 1920), Movie(Alice, true, 3840, primary: Mine)], enabled: false);

        Assert.Null(plan[Alice]);
    }

    [Fact]
    public void EpisodesAreMatchedBySeriesAndNumbers()
    {
        // Keys as the linker builds them: "<series provider id>/s<season>e<episode>".
        var plan = VersionPlanner.Plan(
            [
                Movie(Mine, false, 1280, null, "tvdb:79175/s1e2"),
                Movie(Alice, true, 1920, null, "tvdb:79175/s1e2", "tmdb:1234/s1e2"),
                Movie(Claire, true, 1920, null, "tvdb:79175/s1e3")
            ],
            enabled: true);

        Assert.Equal(Mine, plan[Alice]);
        Assert.Null(plan[Claire]);
    }
}
