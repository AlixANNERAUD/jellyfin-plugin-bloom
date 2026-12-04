using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Bloom.Models;
using Jellyfin.Plugin.Bloom.Services;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Bloom.Api;

/// <summary>
/// Exposes the Bloom library sources to Jellyfin's web client and serves the small script that adds a
/// dedicated Server category to the library filter menu.
/// </summary>
[ApiController]
public class LibraryFilterController : ControllerBase
{
    private static readonly BaseItemKind[] MediaTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.Episode];
    private static readonly Lazy<string> Script = new(ReadScript);
    private static readonly Lazy<string> Version = new(() => ComputeVersion(Script.Value));

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly CatalogService _catalog;
    private readonly FederationStore _store;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryFilterController"/> class.
    /// </summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="catalog">Catalog service.</param>
    /// <param name="store">Federation store.</param>
    public LibraryFilterController(
        ILibraryManager libraryManager,
        IUserManager userManager,
        CatalogService catalog,
        FederationStore store)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _catalog = catalog;
        _store = store;
    }

    /// <summary>
    /// Gets the content-hash version of the embedded client filter script (used for cache busting and ETag).
    /// </summary>
    public static string ScriptVersion => Version.Value;

    /// <summary>
    /// Serves the script injected into Jellyfin's web client to render the Server filter category.
    /// </summary>
    /// <param name="v">Optional cache-busting version query parameter.</param>
    /// <returns>JavaScript.</returns>
    [AllowAnonymous]
    [HttpGet("Bloom/Web/library-filter.js")]
    [Produces("application/javascript")]
    public ContentResult ScriptAsset([FromQuery] string? v)
    {
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers.CacheControl = string.Equals(v, ScriptVersion, StringComparison.Ordinal)
            ? "public, max-age=31536000, immutable"
            : "no-cache";
        return Content(Script.Value, "application/javascript; charset=utf-8");
    }

    /// <summary>
    /// Lists the available media sources (this server and friends) in the given library view.
    /// </summary>
    /// <param name="parentId">Optional library folder id.</param>
    /// <param name="includeItemTypes">Optional comma-separated Jellyfin item kinds.</param>
    /// <returns>Available sources and Bloom source tags to hide from the generic Tags accordion.</returns>
    [Authorize]
    [HttpGet("Bloom/Sources")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<LibrarySourcesResponse> Sources([FromQuery] Guid? parentId, [FromQuery] string? includeItemTypes)
    {
        var peers = _store.Snapshot().Peers;
        // Friends' tags are added below from what this user can see, so a user without access to a friend's
        // items doesn't learn the friend's name.
        var hiddenTags = new HashSet<string>(SourceTags.LocalTags, StringComparer.OrdinalIgnoreCase);

        var types = ParseTypes(includeItemTypes);
        if (types.Length == 0)
        {
            return Ok(new LibrarySourcesResponse([], hiddenTags.ToArray(), false));
        }

        var user = ResolveUser();
        var query = user is null
            ? new InternalItemsQuery()
            : new InternalItemsQuery(user);
        query.IncludeItemTypes = types;
        query.IncludeOwnedItems = true;
        query.IncludeAlternateVersions = true;
        query.GroupByPresentationUniqueKey = false;
        query.Recursive = true;
        query.EnableTotalRecordCount = false;
        query.DtoOptions = DtoOptions.StoredColumnsOnly;

        var items = parentId is Guid id && _libraryManager.GetItemById(id) is Folder folder
            ? _libraryManager.GetItemList(query, [folder])
            : _libraryManager.GetItemList(query);

        var hasLocal = false;
        var hasOtherTags = false;
        var peerItems = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            var peerId = _catalog.PeerIdOf(item.Path);
            if (peerId is null)
            {
                hasLocal = true;
            }
            else if (!peerItems.ContainsKey(peerId))
            {
                peerItems[peerId] = null;
            }

            foreach (var tag in item.Tags)
            {
                if (SourceTags.TryExtractFriendName(tag, out _))
                {
                    hiddenTags.Add(tag);
                    if (peerId is not null && peerItems.TryGetValue(peerId, out var seen) && seen is null)
                    {
                        peerItems[peerId] = tag;
                    }
                }
                else if (!SourceTags.IsLocalTag(tag))
                {
                    hasOtherTags = true;
                }
            }
        }

        var sources = new List<LibrarySourceOption>();
        if (peerItems.Count > 0 && (hasLocal || peerItems.Count > 1))
        {
            if (hasLocal)
            {
                sources.Add(new LibrarySourceOption(
                    "local",
                    true,
                    null,
                    SourceTags.CurrentLocalTag(),
                    SourceTags.LocalTags));
            }

            var peersById = peers.ToDictionary(p => p.Id, StringComparer.Ordinal);
            var friendSources = new List<LibrarySourceOption>();
            foreach (var (peerId, fallbackTag) in peerItems)
            {
                string name;
                string tag;
                IReadOnlyList<string> matchTags;
                if (peersById.TryGetValue(peerId, out var peer))
                {
                    name = peer.ShownName();
                    tag = SourceTags.CurrentFriendTag(name);
                    matchTags = SourceTags.FriendTags(name);
                }
                else if (fallbackTag is not null && SourceTags.TryExtractFriendName(fallbackTag, out var extracted))
                {
                    name = extracted;
                    tag = fallbackTag;
                    matchTags = [fallbackTag, .. SourceTags.FriendTags(extracted)];
                }
                else
                {
                    continue;
                }

                hiddenTags.UnionWith(matchTags);
                friendSources.Add(new LibrarySourceOption(
                    peerId,
                    false,
                    name,
                    tag,
                    matchTags.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()));
            }

            friendSources.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
            sources.AddRange(friendSources);
        }

        return Ok(new LibrarySourcesResponse(sources, hiddenTags.ToArray(), hasOtherTags));
    }

    private Jellyfin.Database.Implementations.Entities.User? ResolveUser()
    {
        var claim = User?.FindFirst("Jellyfin-UserId")?.Value;
        return Guid.TryParse(claim, out var userId) && userId != Guid.Empty
            ? _userManager.GetUserById(userId)
            : null;
    }

    private static BaseItemKind[] ParseTypes(string? includeItemTypes)
    {
        if (string.IsNullOrWhiteSpace(includeItemTypes))
        {
            return MediaTypes;
        }

        var parsed = new List<BaseItemKind>();
        foreach (var raw in includeItemTypes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<BaseItemKind>(raw, true, out var kind) && MediaTypes.Contains(kind) && !parsed.Contains(kind))
            {
                parsed.Add(kind);
            }
        }

        return parsed.ToArray();
    }

    private static string ReadScript()
    {
        var assembly = typeof(LibraryFilterController).Assembly;
        const string name = "Jellyfin.Plugin.Bloom.Resources.library-filter.js";
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded resource {name}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string ComputeVersion(string content)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexStringLower(hash[..6]);
    }
}

/// <summary>
/// Response payload for <c>GET Bloom/Sources</c>.
/// </summary>
/// <param name="Sources">Available sources to display in the Server filter category.</param>
/// <param name="HiddenTags">Bloom source tags that should be hidden from the generic Tags list.</param>
/// <param name="HasOtherTags">Whether the library contains any non-Bloom tags.</param>
public sealed record LibrarySourcesResponse(
    IReadOnlyList<LibrarySourceOption> Sources,
    IReadOnlyList<string> HiddenTags,
    bool HasOtherTags);

/// <summary>
/// One selectable source (this server or a friend) in the Server filter category.
/// </summary>
/// <param name="Id">Stable source identifier (<c>"local"</c> or peer id).</param>
/// <param name="IsLocal">Whether this represents the local server.</param>
/// <param name="Name">Friend display name, or null for the local server.</param>
/// <param name="Tag">Tag written into Jellyfin's tag filter query.</param>
/// <param name="MatchTags">All tag variants that represent this source.</param>
public sealed record LibrarySourceOption(
    string Id,
    bool IsLocal,
    string? Name,
    string Tag,
    IReadOnlyList<string> MatchTags);
