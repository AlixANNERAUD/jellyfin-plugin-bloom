using Jellyfin.Database.Implementations.Entities;

namespace Jellyfin.Plugin.Bloom.Models;

/// <summary>Metadata for one resolution of a video's trickplay preview sheets.</summary>
public sealed record TrickplayResolution(int Width, int Height, int TileWidth, int TileHeight, int ThumbnailCount, int Interval, int Bandwidth)
{
    internal int ThumbnailsPerSheet => TileWidth * TileHeight;

    internal int SheetCount => (ThumbnailCount - 1) / ThumbnailsPerSheet + 1;

    internal bool IsValid => Width is > 0 and <= 4096
        && Height is > 0 and <= 4096
        && TileWidth is > 0 and <= 100
        && TileHeight is > 0 and <= 100
        && Width * TileWidth <= 16384
        && Height * TileHeight <= 16384
        && ThumbnailCount > 0
        && SheetCount <= 10000
        && Interval > 0
        && Bandwidth >= 0;

    internal static TrickplayResolution From(TrickplayInfo info)
        => new(info.Width, info.Height, info.TileWidth, info.TileHeight, info.ThumbnailCount, info.Interval, info.Bandwidth);

    internal TrickplayInfo ToJellyfin() => new()
    {
        Width = Width,
        Height = Height,
        TileWidth = TileWidth,
        TileHeight = TileHeight,
        ThumbnailCount = ThumbnailCount,
        Interval = Interval,
        Bandwidth = Bandwidth
    };
}
