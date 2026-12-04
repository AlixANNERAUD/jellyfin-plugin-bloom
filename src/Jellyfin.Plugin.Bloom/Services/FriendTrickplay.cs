using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Mime;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Bloom.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Bloom.Services;

/// <summary>Reads synced preview metadata and relays JPEG sheets on demand.</summary>
internal sealed class FriendTrickplay(
    CatalogService catalog,
    FederationStore store,
    PeerClient client,
    ILogger<FriendTrickplay> logger) : IDisposable
{
    internal const string ManifestExtension = ".bloom-trickplay.json";
    private const int MaxSheetBytes = 8 * 1024 * 1024;
    private readonly MemoryCache _sheets = new(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 });
    private readonly SemaphoreSlim _downloads = new(4);

    internal sealed record Manifest(Guid ItemId, List<TrickplayResolution> Resolutions);

    public async Task<(PeerRecord Peer, Manifest Manifest)?> ReadAsync(string? path, CancellationToken cancellationToken)
    {
        if (path is null || !path.EndsWith(".strm", StringComparison.OrdinalIgnoreCase)
            || store.FindPeer(catalog.PeerIdOf(path)) is not { Enabled: true, RevokedByPeer: false } peer)
        {
            return null;
        }

        var metadata = Path.ChangeExtension(path, ManifestExtension);
        if (!File.Exists(metadata))
        {
            return null;
        }

        try
        {
            await using var file = File.Open(metadata, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var manifest = await JsonSerializer.DeserializeAsync<Manifest>(file, Json.Options, cancellationToken).ConfigureAwait(false);
            return manifest is { Resolutions.Count: > 0 } ? (peer, manifest) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // A sync may be replacing or removing this file.
            return null;
        }
    }

    public async Task<(HttpStatusCode Status, byte[]? Bytes)> GetSheetAsync(
        PeerRecord peer,
        Guid itemId,
        TrickplayResolution resolution,
        int index,
        CancellationToken cancellationToken)
    {
        var key = (peer.Id, itemId, resolution, index);
        if (_sheets.TryGetValue<byte[]>(key, out var cached))
        {
            return (HttpStatusCode.OK, cached);
        }

        await _downloads.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sheets.TryGetValue<byte[]>(key, out cached))
            {
                return (HttpStatusCode.OK, cached);
            }

            var path = string.Create(CultureInfo.InvariantCulture, $"/Bloom/Peer/Trickplay/{itemId:N}/{resolution.Width}/{index}.jpg");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Waking.Budget + TimeSpan.FromSeconds(15));
            using var response = await client.GetRawAsync(PeerEndpoint.From(peer), path, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound || Waking.IsWaking(response.StatusCode))
            {
                return (response.StatusCode, null);
            }

            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != MediaTypeNames.Image.Jpeg)
            {
                return (HttpStatusCode.BadGateway, null);
            }

            await response.Content.LoadIntoBufferAsync(MaxSheetBytes, timeout.Token).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            if (bytes.Length < 3 || bytes[0] != 0xff || bytes[1] != 0xd8 || bytes[2] != 0xff)
            {
                return (HttpStatusCode.BadGateway, null);
            }

            _sheets.Set(key, bytes, new MemoryCacheEntryOptions { Size = bytes.Length, AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10) });
            return (HttpStatusCode.OK, bytes);
        }
        catch (Exception ex) when ((ex is HttpRequestException or IOException or OperationCanceledException) && !cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Bloom: could not fetch trickplay for {ItemId} from {Peer}", itemId, peer.Name);
            return (HttpStatusCode.BadGateway, null);
        }
        finally
        {
            _downloads.Release();
        }
    }

    public void Dispose()
    {
        _sheets.Dispose();
        _downloads.Dispose();
    }
}
