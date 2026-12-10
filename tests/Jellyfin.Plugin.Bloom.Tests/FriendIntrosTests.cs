using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Plugin.Bloom.Api;
using Jellyfin.Plugin.Bloom.Models;
using Jellyfin.Plugin.Bloom.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Bloom.Tests;

public sealed class FriendIntrosTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bloom-intros-" + Guid.NewGuid().ToString("N"));
    private readonly FederationPaths _paths;
    private readonly FederationStore _store;
    private readonly ILibraryManager _library;
    private readonly LibraryStub _stub;
    private readonly FriendIntroProvider _provider;

    public FriendIntrosTests()
    {
        _paths = new FederationPaths(_root);
        _store = new FederationStore(_paths, null, NullLogger<FederationStore>.Instance);
        _library = DispatchProxy.Create<ILibraryManager, LibraryStub>();
        _stub = (LibraryStub)_library;
        var catalog = new CatalogService(_library, _store, null!, NullLogger<CatalogService>.Instance);
        _provider = new FriendIntroProvider(_store, _paths, catalog, _library, NullLogger<FriendIntroProvider>.Instance);
    }

    private string OwnIntroPath => Path.Combine(_paths.IntroDir, "intro.mp4");

    private Movie OurMovie => new() { Path = Path.Combine(_root, "library", "Movie.mkv") };

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public async Task OurIntroPlaysBeforeOurMovies()
    {
        SetOwnIntro();

        var intro = Assert.Single(await _provider.GetIntros(OurMovie, null!));

        Assert.Equal(OwnIntroPath, _stub.Items[intro.ItemId!.Value].Path);
    }

    [Fact]
    public async Task OurIntroIsOffByDefault()
    {
        SetOwnIntro();
        _store.Update(s => s.Settings.PlayOwnIntro = new FederationSettings().PlayOwnIntro);

        Assert.Empty(await _provider.GetIntros(OurMovie, null!));
        Assert.Empty(_stub.Items);
    }

    [Fact]
    public async Task OurIntroPlaysBeforeOurEpisodes()
    {
        SetOwnIntro();

        var intro = Assert.Single(await _provider.GetIntros(new Episode { Path = Path.Combine(_root, "shows", "S01E01.mkv") }, null!));

        Assert.Equal(OwnIntroPath, _stub.Items[intro.ItemId!.Value].Path);
    }

    [Fact]
    public async Task OurIntroDoesNotPlayBeforeOtherVideos()
    {
        SetOwnIntro();

        Assert.Empty(await _provider.GetIntros(new Video { Path = Path.Combine(_root, "library", "Extra.mkv") }, null!));
    }

    [Fact]
    public async Task OurIntroNeedsItsFile()
    {
        SetOwnIntro();
        File.Delete(OwnIntroPath);
        Assert.Empty(await _provider.GetIntros(OurMovie, null!));

        _store.Update(s => s.Settings.IntroFile = null);
        Assert.Empty(await _provider.GetIntros(OurMovie, null!));
    }

    [Fact]
    public async Task AFriendsMovieNeverGetsOurIntro()
    {
        SetOwnIntro();
        var theirs = Path.Combine(_paths.FriendIntroDir, "alice-1234.mp4");
        Directory.CreateDirectory(_paths.FriendIntroDir);
        File.WriteAllText(theirs, "theirs");
        _store.Update(s => s.Peers.Add(new PeerRecord { Id = "alice", Name = "Alice", IntroFile = "alice-1234.mp4" }));
        var movie = new Movie { Path = Path.Combine(_store.GetMediaRoot(), "alice", "Films", "Movie.strm") };

        var intro = Assert.Single(await _provider.GetIntros(movie, null!));
        Assert.Equal(theirs, _stub.Items[intro.ItemId!.Value].Path);

        _store.Update(s => s.Settings.PlayFriendIntros = false);
        Assert.Empty(await _provider.GetIntros(movie, null!));
    }

    [Fact]
    public async Task ReplacingOrRemovingOurIntroDropsItsItem()
    {
        var admin = new AdminController(_store, null!, null!, null!, null!, null!, null!, null!, _paths, null!, null!, null!, null!, _library, null!, NullLogger<AdminController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        await Upload(admin, "first");
        _store.Update(s => s.Settings.PlayOwnIntro = true);
        var first = Assert.Single(await _provider.GetIntros(OurMovie, null!)).ItemId!.Value;

        // Same name, so same item id: without a new item, Jellyfin would keep what it knows of the first video.
        await Upload(admin, "second");
        Assert.DoesNotContain(first, _stub.Items.Keys);
        Assert.Equal("second", File.ReadAllText(OwnIntroPath));
        Assert.Equal(first, Assert.Single(await _provider.GetIntros(OurMovie, null!)).ItemId);

        admin.DeleteIntro();
        Assert.Empty(_stub.Items);
        Assert.False(File.Exists(OwnIntroPath));
        Assert.All(_stub.Deletions, d => Assert.False(d.DeleteFileLocation));
    }

    [Fact]
    public async Task AnIntroOfAnotherTypeReplacesTheOldFileAndItem()
    {
        var admin = new AdminController(_store, null!, null!, null!, null!, null!, null!, null!, _paths, null!, null!, null!, null!, _library, null!, NullLogger<AdminController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        await Upload(admin, "first");
        _store.Update(s => s.Settings.PlayOwnIntro = true);
        var first = Assert.Single(await _provider.GetIntros(OurMovie, null!)).ItemId!.Value;

        await Upload(admin, "second", "video/webm");

        Assert.False(File.Exists(OwnIntroPath));
        Assert.DoesNotContain(first, _stub.Items.Keys);
        var intro = Assert.Single(await _provider.GetIntros(OurMovie, null!));
        Assert.Equal(Path.Combine(_paths.IntroDir, "intro.webm"), _stub.Items[intro.ItemId!.Value].Path);
    }

    private static async Task Upload(AdminController admin, string content, string mediaType = "video/mp4")
    {
        admin.Request.ContentType = mediaType;
        admin.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(content));
        Assert.Null((await admin.UploadIntro(CancellationToken.None)).Result);
    }

    private void SetOwnIntro()
    {
        Directory.CreateDirectory(_paths.IntroDir);
        File.WriteAllText(OwnIntroPath, "ours");
        _store.Update(s =>
        {
            s.Settings.IntroFile = "intro.mp4";
            s.Settings.PlayOwnIntro = true;
        });
    }

    public class LibraryStub : DispatchProxy
    {
        public Dictionary<Guid, BaseItem> Items { get; } = [];

        public List<DeleteOptions> Deletions { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(ILibraryManager.GetNewItemId):
                    return new Guid(MD5.HashData(Encoding.UTF8.GetBytes((string)args![0]!)));
                case nameof(ILibraryManager.GetItemById):
                    return Items.GetValueOrDefault((Guid)args![0]!);
                case nameof(ILibraryManager.CreateItem):
                    var created = (BaseItem)args![0]!;
                    Items.Add(created.Id, created);
                    return null;
                case nameof(ILibraryManager.DeleteItem):
                    Items.Remove(((BaseItem)args![0]!).Id);
                    Deletions.Add((DeleteOptions)args[1]!);
                    return null;
                default:
                    throw new NotSupportedException(targetMethod?.Name);
            }
        }
    }
}
