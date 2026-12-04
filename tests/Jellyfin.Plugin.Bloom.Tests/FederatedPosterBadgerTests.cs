using System.Reflection;
using Jellyfin.Plugin.Bloom.Api;
using Jellyfin.Plugin.Bloom.Models;
using Jellyfin.Plugin.Bloom.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Xunit;

namespace Jellyfin.Plugin.Bloom.Tests;

public sealed class FederatedPosterBadgerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bloom-badger-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public async Task BadgesJellyfinGeneratedPosterAndAvoidsDoubleBadging()
    {
        var (badger, stub, store, paths) = CreateHarness();
        store.Update(s =>
        {
            s.Settings.BadgePosters = true;
            s.Settings.BadgeStyle = "classic";
            s.Peers.Add(new PeerRecord { Id = "alice-id", Name = "Alice" });
        });

        var metadataPoster = Path.Combine(_root, "metadata", "library", "aa", "poster.jpg");
        WriteUniformPoster(metadataPoster, new SKColor(200, 200, 200));

        var localPoster = Path.Combine(_root, "local", "poster.jpg");
        WriteUniformPoster(localPoster, new SKColor(200, 200, 200));

        var federatedMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "No Metadata Poster",
            Path = Path.Combine(paths.DefaultMediaRoot, "alice-id", "Movies", "No Metadata Poster", "movie.strm")
        };
        federatedMovie.SetImage(new ItemImageInfo { Path = metadataPoster, Type = ImageType.Primary }, 0);

        var localMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Local Movie",
            Path = Path.Combine(_root, "local", "movie.mkv")
        };
        localMovie.SetImage(new ItemImageInfo { Path = localPoster, Type = ImageType.Primary }, 0);

        stub.Items = [federatedMovie, localMovie];

        await new FederatedPosterBadgeTask(badger).Run(new Progress<double>(), CancellationToken.None);

        Assert.True(DarkestBottomBlue(metadataPoster) < 120, "federated item's Jellyfin-generated poster should receive the badge");
        Assert.True(DarkestBottomBlue(localPoster) > 185, "local item's poster must stay untouched");
        Assert.Contains(federatedMovie.Id, stub.UpdatedIds);

        // Second run must be a no-op (no double-badging and no redundant repository write).
        var firstWrite = File.ReadAllBytes(metadataPoster);
        stub.UpdatedIds.Clear();
        await badger.RunAsync(CancellationToken.None);

        Assert.Equal(firstWrite, File.ReadAllBytes(metadataPoster));
        Assert.Empty(stub.UpdatedIds);

        // If Jellyfin replaces the image file later (e.g. metadata refresh), it gets badged again.
        WriteUniformPoster(metadataPoster, new SKColor(190, 190, 190));
        await badger.RunAsync(CancellationToken.None);

        Assert.True(DarkestBottomBlue(metadataPoster) < 120, "refreshed poster should receive the badge again");
        Assert.Contains(federatedMovie.Id, stub.UpdatedIds);
    }

    [Fact]
    public async Task RespectsExistingSyncBadgeStampAndOwnedSeriesRule()
    {
        var (badger, stub, store, paths) = CreateHarness();
        store.Update(s =>
        {
            s.Settings.BadgePosters = true;
            s.Settings.BadgeStyle = "classic";
            s.Peers.Add(new PeerRecord { Id = "alice-id", Name = "Alice" });
        });

        var preBadged = Path.Combine(paths.DefaultMediaRoot, "alice-id", "lib1", "Movie (2020)", "poster.jpg");
        WriteUniformPoster(preBadged, new SKColor(200, 200, 200));
        store.SaveSyncState("alice-id", new PeerSyncState
        {
            Files = { ["remote-lib/Movie (2020)/poster.jpg"] = "Primary:tag#badge:Alice:classic:0" }
        });

        var alreadyBadgedMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Already Badged",
            Path = Path.Combine(paths.DefaultMediaRoot, "alice-id", "lib1", "Movie (2020)", "movie.strm")
        };
        alreadyBadgedMovie.SetImage(new ItemImageInfo { Path = preBadged, Type = ImageType.Primary }, 0);

        var ownedSeriesPoster = Path.Combine(_root, "metadata", "series-poster.jpg");
        WriteUniformPoster(ownedSeriesPoster, new SKColor(200, 200, 200));
        var fedSeries = new Series
        {
            Id = Guid.NewGuid(),
            Name = "Shared Show",
            Path = Path.Combine(paths.DefaultMediaRoot, "alice-id", "tv", "Shared Show"),
            ProviderIds = new Dictionary<string, string> { ["Tmdb"] = "555" }
        };
        fedSeries.SetImage(new ItemImageInfo { Path = ownedSeriesPoster, Type = ImageType.Primary }, 0);

        var localSeries = new Series
        {
            Id = Guid.NewGuid(),
            Name = "Shared Show",
            Path = Path.Combine(_root, "local-tv", "Shared Show"),
            ProviderIds = new Dictionary<string, string> { ["Tmdb"] = "555" }
        };

        var episodeThumb = Path.Combine(_root, "metadata", "ep-thumb.jpg");
        WriteUniformPoster(episodeThumb, new SKColor(200, 200, 200), 640, 360);
        var fedEpisode = new Episode
        {
            Id = Guid.NewGuid(),
            Name = "Ep 1",
            SeriesId = fedSeries.Id,
            Path = Path.Combine(paths.DefaultMediaRoot, "alice-id", "tv", "Shared Show", "S01E01.strm")
        };
        fedEpisode.SetImage(new ItemImageInfo { Path = episodeThumb, Type = ImageType.Primary }, 0);

        stub.Items = [alreadyBadgedMovie, fedSeries, localSeries, fedEpisode];

        await badger.RunAsync(CancellationToken.None);

        Assert.True(DarkestBottomBlue(preBadged) > 185, "file with existing #badge: sync stamp must not be drawn over");
        Assert.True(DarkestBottomBlue(ownedSeriesPoster) > 185, "series owned locally must not receive a friend badge");
        Assert.True(DarkestBottomBlue(episodeThumb, 320, 360) < 120, "federated episode thumbnail must still be badged");
    }

    [Fact]
    public async Task FilterMaterializesRemotePrimaryImageAndBadgesBeforeServing()
    {
        var (badger, stub, store, paths) = CreateHarness();
        store.Update(s =>
        {
            s.Settings.BadgePosters = true;
            s.Settings.BadgeStyle = "classic";
            s.Peers.Add(new PeerRecord { Id = "alice-id", Name = "Alice" });
        });

        var downloadedPoster = Path.Combine(_root, "metadata", "converted-poster.jpg");
        WriteUniformPoster(downloadedPoster, new SKColor(200, 200, 200));

        var movie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Lazy Remote Poster",
            Path = Path.Combine(paths.DefaultMediaRoot, "alice-id", "Movies", "Lazy", "movie.strm")
        };
        movie.SetImage(new ItemImageInfo { Path = "https://image.tmdb.org/t/p/original/abc.jpg", Type = ImageType.Primary }, 0);
        stub.Items = [movie];
        stub.ConvertedPath = downloadedPoster;

        var filter = new FederatedPosterBadgeFilter(badger);
        var context = new ActionExecutingContext(
            new ActionContext(new DefaultHttpContext(), new RouteData(), new ControllerActionDescriptor
            {
                ControllerName = "Image",
                ActionName = "GetItemImage"
            }),
            [],
            new Dictionary<string, object?>
            {
                ["itemId"] = movie.Id,
                ["imageType"] = ImageType.Primary,
                ["imageIndex"] = 0
            },
            new object());

        await filter.OnActionExecutionAsync(context, () =>
        {
            Assert.True(DarkestBottomBlue(downloadedPoster) < 120, "badge must be applied before ImageController serves the image");
            return Task.FromResult(new ActionExecutedContext(context, [], context.Controller));
        });

        Assert.True(stub.ConvertedCalled);
    }

    [Fact]
    public async Task CreatesBadgedPlaceholderWhenItemHasNoPosterAndRemovesWhenDisabled()
    {
        var (badger, stub, store, paths) = CreateHarness();
        store.Update(s =>
        {
            s.Settings.BadgePosters = true;
            s.Settings.BadgeStyle = "classic";
            s.Peers.Add(new PeerRecord { Id = "alice-id", Name = "Alice" });
        });

        var movieNoPoster = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "L.amour.est.dans.le.pre",
            Path = Path.Combine(paths.DefaultMediaRoot, "alice-id", "Movies", "L.amour.est.dans.le.pre (2005)", "movie.strm")
        };
        var seriesNoPoster = new Series
        {
            Id = Guid.NewGuid(),
            Name = "Show",
            Path = Path.Combine(paths.DefaultMediaRoot, "alice-id", "TV", "Show")
        };
        var seasonNoPoster = new Season
        {
            Id = Guid.NewGuid(),
            Name = "Season 1",
            Path = Path.Combine(paths.DefaultMediaRoot, "alice-id", "TV", "Show", "Season 01")
        };
        var episodeNoThumb = new Episode
        {
            Id = Guid.NewGuid(),
            Name = "Ep sans miniature",
            Path = Path.Combine(paths.DefaultMediaRoot, "alice-id", "TV", "Show", "S01E01.strm")
        };
        var localNoPoster = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Local Sans Poster",
            Path = Path.Combine(_root, "local", "movie.mkv")
        };

        stub.Items = [movieNoPoster, seriesNoPoster, seasonNoPoster, episodeNoThumb, localNoPoster];

        await badger.RunAsync(CancellationToken.None);

        var movieImg = movieNoPoster.GetImageInfo(ImageType.Primary, 0);
        Assert.NotNull(movieImg);
        Assert.True(File.Exists(movieImg.Path));
        using (var bmp = SKBitmap.Decode(movieImg.Path))
        {
            Assert.Equal(400, bmp.Width);
            Assert.Equal(600, bmp.Height);
        }
        Assert.True(DarkestBottomBlue(movieImg.Path) < 40, "placeholder movie poster should carry the badge");

        var seriesImg = seriesNoPoster.GetImageInfo(ImageType.Primary, 0);
        Assert.NotNull(seriesImg);
        Assert.True(File.Exists(seriesImg.Path));

        // Seasons and episodes keep Jellyfin's fallback to the show's (badged) artwork.
        Assert.Null(seasonNoPoster.GetImageInfo(ImageType.Primary, 0));
        Assert.Null(episodeNoThumb.GetImageInfo(ImageType.Primary, 0));

        Assert.Null(localNoPoster.GetImageInfo(ImageType.Primary, 0));

        // Second run is a no-op.
        stub.UpdatedIds.Clear();
        await badger.RunAsync(CancellationToken.None);
        Assert.Empty(stub.UpdatedIds);

        // Changing badge style regenerates the placeholder.
        store.Update(s => s.Settings.BadgeStyle = "label");
        await badger.RunAsync(CancellationToken.None);
        Assert.Contains(movieNoPoster.Id, stub.UpdatedIds);

        // Disabling badges removes the placeholder from the item and deletes the file.
        var placeholderPath = movieImg.Path;
        store.Update(s => s.Settings.BadgePosters = false);
        await badger.RunAsync(CancellationToken.None);

        Assert.Null(movieNoPoster.GetImageInfo(ImageType.Primary, 0));
        Assert.False(File.Exists(placeholderPath));
    }

    [Fact]
    public void BatchWritesStampsOnceAtTheEnd()
    {
        var (badger, _, _, paths) = CreateHarness();
        var posters = Enumerable.Range(0, 3).Select(i => Path.Combine(_root, "media", $"poster{i}.jpg")).ToList();
        posters.ForEach(p => WriteUniformPoster(p, new SKColor(200, 200, 200)));

        using (badger.Batch())
        {
            posters.ForEach(badger.Record);
            Assert.False(File.Exists(paths.BadgedPostersFile), "stamps are written when the batch ends, not per poster");
        }

        var written = File.ReadAllText(paths.BadgedPostersFile);
        Assert.All(posters, p => Assert.Contains(Path.GetFileName(p), written, StringComparison.Ordinal));

        // Outside a batch, a stamp is written right away.
        var single = Path.Combine(_root, "media", "single.jpg");
        WriteUniformPoster(single, new SKColor(200, 200, 200));
        badger.Record(single);
        Assert.Contains("single.jpg", File.ReadAllText(paths.BadgedPostersFile), StringComparison.Ordinal);
    }

    [Fact]
    public void BadgesExifRotatedPosterUpright()
    {
        var path = Path.Combine(_root, "exif-rotated.jpg");
        // Write 600x400 landscape JPEG with EXIF orientation 6 (RightTop -> upright is 400x600 portrait).
        WriteUniformPoster(path, new SKColor(200, 200, 200), width: 600, height: 400);
        InjectExifOrientation(path, 6);

        using (var codec = SKCodec.Create(path))
        {
            Assert.NotNull(codec);
            Assert.Equal(SKEncodedOrigin.RightTop, codec.EncodedOrigin);
        }

        var badge = new BadgeSpec("Simon", BadgeStyle.Classic, PosterBadge.FriendColor("simon"));
        Assert.True(PosterBadge.TryApply(path, badge, NullLogger.Instance));

        using var result = SKBitmap.Decode(path);
        Assert.Equal(400, result.Width);
        Assert.Equal(600, result.Height);
        Assert.True(DarkestBottomBlue(path) < 120, "badge should be drawn at the upright bottom");
    }

    [Theory]
    [InlineData(2044, 809)]
    [InlineData(1280, 720)]
    public void WidePosterPlacesBadgeInsideCenteredPortraitCrop(int width, int height)
    {
        var path = Path.Combine(_root, $"wide-{width}x{height}.jpg");
        WriteUniformPoster(path, new SKColor(220, 220, 220), width, height);
        Assert.True(PosterBadge.IsWidePoster(path));

        var badge = new BadgeSpec("Simon", BadgeStyle.Glass, PosterBadge.FriendColor("028aafd7c1bdc8f6f09348642a860ee5"));
        Assert.True(PosterBadge.TryApply(path, badge, NullLogger.Instance, portraitCard: true));

        using var bitmap = SKBitmap.Decode(path);
        var frameW = height * (2f / 3f);
        var frameX = (width - frameW) / 2f;
        var y = (int)Math.Round(height * 0.93);

        // Outer left edge (cropped off by Jellyfin's 2:3 card) must stay untouched.
        var leftEdgeMinBlue = Enumerable.Range(10, 60).Min(x => bitmap.GetPixel(x, y).Blue);
        Assert.True(leftEdgeMinBlue > 190, $"badge leaked outside centered 2:3 crop (min blue {leftEdgeMinBlue})");

        // Inside the centered 2:3 frame, the orange Glass pill lowers the blue channel markedly.
        var insideCropMinBlue = Enumerable.Range((int)frameX + 10, (int)frameW / 2).Min(x => bitmap.GetPixel(x, y).Blue);
        Assert.True(insideCropMinBlue < 120, $"badge expected inside centered 2:3 crop [{frameX}..{frameX + frameW}] (min blue {insideCropMinBlue})");
    }

    private static void InjectExifOrientation(string jpegPath, ushort orientation)
    {
        var original = File.ReadAllBytes(jpegPath);
        // Minimal little-endian TIFF/EXIF APP1 header containing a single IFD0 Orientation tag (0x0112).
        var app1 = new byte[]
        {
            0xFF, 0xE1, 0x00, 0x22, // APP1 marker + length (34 bytes)
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00,
            (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, // TIFF LE header, IFD0 at offset 8
            0x01, 0x00, // 1 IFD entry
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)(orientation & 0xFF), (byte)(orientation >> 8), 0x00, 0x00, // Tag 0x0112 (Orientation), SHORT, count 1
            0x00, 0x00, 0x00, 0x00 // next IFD = 0
        };
        var combined = new byte[original.Length + app1.Length];
        Buffer.BlockCopy(original, 0, combined, 0, 2); // SOI (FF D8)
        Buffer.BlockCopy(app1, 0, combined, 2, app1.Length);
        Buffer.BlockCopy(original, 2, combined, 2 + app1.Length, original.Length - 2);
        File.WriteAllBytes(jpegPath, combined);
    }

    private (FederatedPosterBadger Badger, LibraryStub Stub, FederationStore Store, FederationPaths Paths) CreateHarness()
    {
        var paths = new FederationPaths(_root);
        var store = new FederationStore(paths, null, NullLogger<FederationStore>.Instance);
        var library = DispatchProxy.Create<ILibraryManager, LibraryStub>();
        var stub = (LibraryStub)library;
        var catalog = new CatalogService(library, store, null!, NullLogger<CatalogService>.Instance);
        var badger = new FederatedPosterBadger(library, catalog, store, paths, NullLogger<FederatedPosterBadger>.Instance);
        return (badger, stub, store, paths);
    }

    private static void WriteUniformPoster(string path, SKColor color, int width = 400, int height = 600)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(color);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        using var output = File.Create(path);
        data.SaveTo(output);
    }

    private static byte DarkestBottomBlue(string path, int xEnd = 300, int height = 600)
    {
        using var bitmap = SKBitmap.Decode(path);
        var y = (int)Math.Round(height * 0.92);
        return Enumerable.Range(xEnd / 3, xEnd - (xEnd / 3)).Min(x => bitmap.GetPixel(x, y).Blue);
    }

    public class LibraryStub : DispatchProxy
    {
        public IReadOnlyList<BaseItem> Items { get; set; } = [];

        public List<Guid> UpdatedIds { get; } = [];

        public string? ConvertedPath { get; set; }

        public bool ConvertedCalled { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(ILibraryManager.GetItemList):
                    return Items;
                case nameof(ILibraryManager.GetItemById):
                    var id = (Guid)args![0]!;
                    return Items.FirstOrDefault(i => i.Id == id);
                case nameof(ILibraryManager.UpdateItemAsync):
                    UpdatedIds.Add(((BaseItem)args![0]!).Id);
                    return Task.CompletedTask;
                case nameof(ILibraryManager.ConvertImageToLocal):
                    ConvertedCalled = true;
                    var item = (BaseItem)args![0]!;
                    var converted = new ItemImageInfo { Path = ConvertedPath!, Type = ImageType.Primary };
                    item.SetImage(converted, 0);
                    return Task.FromResult(converted);
                default:
                    throw new NotSupportedException(targetMethod?.Name);
            }
        }
    }
}
