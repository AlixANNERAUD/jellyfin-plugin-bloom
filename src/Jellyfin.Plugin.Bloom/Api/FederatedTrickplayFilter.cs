using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Mime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Bloom.Models;
using Jellyfin.Plugin.Bloom.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.Bloom.Api;

/// <summary>Exposes friends' preview sheets through Jellyfin's existing item and trickplay APIs.</summary>
internal sealed class FederatedTrickplayFilter(ILibraryManager libraryManager, FriendTrickplay trickplay) : IAsyncActionFilter, IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var http = context.HttpContext;
        // Jellyfin's internal claim names, used by its own trickplay controller.
        Guid.TryParse(http.User.FindFirst("Jellyfin-UserId")?.Value, out var userId);
        if (context.Result is ObjectResult result)
        {
            var items = result.Value switch
            {
                BaseItemDto item => [item],
                QueryResult<BaseItemDto> { Items: { } found } => found,
                IEnumerable<BaseItemDto> list => list,
                _ => []
            };
            foreach (var item in items.Where(i => i?.Trickplay is not null))
            {
                await AddManifestAsync(item, userId, http.RequestAborted).ConfigureAwait(false);
            }
        }
        await next().ConfigureAwait(false);
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next().ConfigureAwait(false);
        // Handle the miss here, before MVC converts Jellyfin's 404 to a problem-details response.
        if (executed.Result is NotFoundResult
            && context.ActionDescriptor is ControllerActionDescriptor { ControllerName: "Trickplay" } action)
        {
            executed.Result = await GetPreviewAsync(context, action.ActionName).ConfigureAwait(false) ?? executed.Result;
        }
        else if (executed.Result is FileContentResult { FileContents.Length: > 0 } playlist
            && context.ActionDescriptor is ControllerActionDescriptor { ControllerName: "DynamicHls", ActionName: "GetMasterHlsVideoPlaylist" }
            && (!context.ActionArguments.TryGetValue("enableTrickplay", out var enabled) || enabled is not false)
            // Legacy packed parameters can override the media source ID; don't guess which file is playing.
            && (!context.ActionArguments.TryGetValue("params", out var packed) || string.IsNullOrWhiteSpace(packed as string))
            && context.ActionArguments.TryGetValue("mediaSourceId", out var source) && Guid.TryParse(source as string, out var sourceId))
        {
            await AddHlsRenditionsAsync(context, playlist, sourceId).ConfigureAwait(false);
        }
    }

    private async Task AddManifestAsync(BaseItemDto dto, Guid userId, CancellationToken cancellationToken)
    {
        if (dto.Id == Guid.Empty || libraryManager.GetItemById<Video>(dto.Id, userId) is not Video video)
        {
            return;
        }

        foreach (var source in video.GetMediaSources(false))
        {
            if (!dto.Trickplay.ContainsKey(source.Id) && Guid.TryParse(source.Id, out var sourceId) && sourceId != Guid.Empty
                && libraryManager.GetItemById<Video>(sourceId, userId) is Video version
                && await trickplay.ReadAsync(version.Path, cancellationToken).ConfigureAwait(false) is { } preview)
            {
                dto.Trickplay[source.Id] = preview.Manifest.Resolutions.ToDictionary(r => r.Width, r => new TrickplayInfoDto(r.ToJellyfin()));
            }
        }
    }

    private async Task<IActionResult?> GetPreviewAsync(ActionExecutingContext context, string action)
    {
        var http = context.HttpContext;
        var args = context.ActionArguments;
        if (!args.TryGetValue("itemId", out var item) || item is not Guid itemId
            || !args.TryGetValue("width", out var requestedWidth) || requestedWidth is not int width)
        {
            return null;
        }

        var sourceId = args.TryGetValue("mediaSourceId", out var source) && source is Guid versionId ? versionId : itemId;
        if (await GetAuthorizedPreviewAsync(context, sourceId).ConfigureAwait(false) is not { } preview
            || preview.Manifest.Resolutions.Find(r => r.Width == width) is not { } resolution)
        {
            return null;
        }

        if (action == "GetTrickplayHlsPlaylist")
        {
            return new ContentResult
            {
                Content = Playlist(resolution, sourceId, http.User.FindFirst("Jellyfin-Token")?.Value),
                ContentType = "application/vnd.apple.mpegurl"
            };
        }
        if (action == "GetTrickplayTileImage"
            && args.TryGetValue("index", out var requestedIndex) && requestedIndex is int index
            && index >= 0 && index < resolution.SheetCount)
        {
            var (status, bytes) = await trickplay.GetSheetAsync(preview.Peer, preview.Manifest.ItemId, resolution, index, http.RequestAborted).ConfigureAwait(false);
            return bytes is null ? new StatusCodeResult((int)status) : new FileContentResult(bytes, MediaTypeNames.Image.Jpeg);
        }

        return null;
    }

    private async Task AddHlsRenditionsAsync(ActionExecutingContext context, FileContentResult playlist, Guid sourceId)
    {
        if (await GetAuthorizedPreviewAsync(context, sourceId).ConfigureAwait(false) is not { } preview)
        {
            return;
        }

        var content = Encoding.UTF8.GetString(playlist.FileContents);
        if (content.Contains("#EXT-X-IMAGE-STREAM-INF:", StringComparison.Ordinal))
        {
            return;
        }

        var query = PreviewQuery(sourceId, context.HttpContext.User.FindFirst("Jellyfin-Token")?.Value);
        var builder = new StringBuilder(content);
        foreach (var resolution in preview.Manifest.Resolutions)
        {
            builder.Append(CultureInfo.InvariantCulture, $"#EXT-X-IMAGE-STREAM-INF:BANDWIDTH={resolution.Bandwidth},RESOLUTION={resolution.Width}x{resolution.Height},CODECS=\"jpeg\",URI=\"Trickplay/{resolution.Width}/tiles.m3u8{query}\"\n");
        }

        playlist.FileContents = Encoding.UTF8.GetBytes(builder.ToString());
    }

    private Task<(PeerRecord Peer, FriendTrickplay.Manifest Manifest)?> GetAuthorizedPreviewAsync(ActionExecutingContext context, Guid sourceId)
    {
        var http = context.HttpContext;
        Guid.TryParse(http.User.FindFirst("Jellyfin-UserId")?.Value, out var userId);
        var video = sourceId == Guid.Empty ? null : libraryManager.GetItemById<Video>(sourceId, userId);
        return trickplay.ReadAsync(video?.Path, http.RequestAborted);
    }

    private static string PreviewQuery(Guid sourceId, string? apiKey)
        => $"?MediaSourceId={sourceId:N}" + (string.IsNullOrEmpty(apiKey) ? string.Empty : "&ApiKey=" + Uri.EscapeDataString(apiKey));

    private static string Playlist(TrickplayResolution resolution, Guid sourceId, string? apiKey)
    {
        var thumbnailsPerSheet = resolution.ThumbnailsPerSheet;
        var longestSheetMs = (long)Math.Min(thumbnailsPerSheet, resolution.ThumbnailCount) * resolution.Interval;
        var thumbnailSeconds = resolution.Interval / 1000d;
        var query = PreviewQuery(sourceId, apiKey);
        var playlist = new StringBuilder()
            .Append("#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-PLAYLIST-TYPE:VOD\n#EXT-X-IMAGES-ONLY\n")
            .Append(CultureInfo.InvariantCulture, $"#EXT-X-TARGETDURATION:{(longestSheetMs + 999) / 1000}\n");
        for (var index = 0; index < resolution.SheetCount; index++)
        {
            var thumbnails = Math.Min(thumbnailsPerSheet, resolution.ThumbnailCount - index * thumbnailsPerSheet);
            playlist.Append(CultureInfo.InvariantCulture, $"#EXTINF:{thumbnails * thumbnailSeconds:0.###},\n");
            playlist.Append(CultureInfo.InvariantCulture, $"#EXT-X-TILES:RESOLUTION={resolution.Width}x{resolution.Height},LAYOUT={resolution.TileWidth}x{resolution.TileHeight},DURATION={thumbnailSeconds:0.###}\n");
            playlist.Append(CultureInfo.InvariantCulture, $"{index}.jpg{query}\n");
        }

        return playlist.Append("#EXT-X-ENDLIST\n").ToString();
    }
}
