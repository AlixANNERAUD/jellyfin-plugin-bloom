using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Extensions;
using Jellyfin.Plugin.Bloom.Services;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.Bloom.Api;

/// <summary>
/// Filters Jellyfin library queries by Bloom source (this server and/or specific friends)
/// and exposes the virtual local-source tag alongside friends' tags in filter endpoints.
/// </summary>
public sealed class LibrarySourceFilter(
    ILibraryManager libraryManager,
    CatalogService catalog,
    FederationStore store) : IAsyncActionFilter
{
    private static readonly BaseItemKind[] MediaTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.Episode];

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor action)
        {
            await next().ConfigureAwait(false);
            return;
        }

        var args = context.ActionArguments;
        if (action is { ControllerName: "Items", ActionName: "GetItems" or "GetItemsByUserIdLegacy" }
            && args.TryGetValue("tags", out var value)
            && value is string[] tags
            && tags.Any(SourceTags.IsSourceTag))
        {
            ApplySourceFilter(args, tags);
        }

        var executed = await next().ConfigureAwait(false);
        if (action is { ControllerName: "Filter", ActionName: "GetQueryFilters" or "GetQueryFiltersLegacy" }
            && args.TryGetValue("includeItemTypes", out var filterTypes)
            && filterTypes is BaseItemKind[] kinds
            && kinds.Any(MediaTypes.Contains)
            && executed.Result is ObjectResult { Value: var filters })
        {
            ExposeLocalSourceTag(args, kinds, filters);
        }
    }

    private void ApplySourceFilter(IDictionary<string, object?> args, string[] tags)
    {
        var wantLocal = tags.Any(SourceTags.IsLocalTag);
        var peers = store.Snapshot().Peers;
        var wantedPeerIds = new HashSet<string>(StringComparer.Ordinal);
        var unmatchedFriendCleanTags = new HashSet<string>(StringComparer.Ordinal);
        var normalTags = new List<string>();

        foreach (var tag in tags)
        {
            if (SourceTags.IsLocalTag(tag))
            {
                continue;
            }

            if (SourceTags.TryExtractFriendName(tag, out var friendName))
            {
                if (SourceTags.FindPeerId(friendName, peers) is { } peerId)
                {
                    wantedPeerIds.Add(peerId);
                }

                // Also keep clean tag matching as fallback for items whose peer was renamed or absent from the store.
                unmatchedFriendCleanTags.Add(tag.GetCleanValue());
                continue;
            }

            normalTags.Add(tag);
        }

        var types = args.TryGetValue("includeItemTypes", out var requested) && requested is BaseItemKind[] { Length: > 0 } selected
            ? MediaTypes.Intersect(selected).ToArray()
            : MediaTypes;

        var excluded = args.TryGetValue("excludeItemIds", out var existing) && existing is Guid[] ids
            ? ids.ToHashSet()
            : [];

        if (types.Length > 0)
        {
            foreach (var item in QueryCandidates(args.TryGetValue("parentId", out var parent) ? parent : null, types))
            {
                var peerId = catalog.PeerIdOf(item.Path);
                var keep = peerId is null
                    ? wantLocal
                    : wantedPeerIds.Contains(peerId)
                      || item.Tags.Any(t => unmatchedFriendCleanTags.Contains(t.GetCleanValue()));

                if (!keep)
                {
                    excluded.Add(item.Id);
                }
            }
        }

        // Let Jellyfin apply the exclusions along with any remaining normal tags, access checks, search and pagination.
        args["tags"] = normalTags.ToArray();
        args["excludeItemIds"] = excluded.ToArray();
    }

    private void ExposeLocalSourceTag(IDictionary<string, object?> args, BaseItemKind[] kinds, object? filters)
    {
        var local = SourceTags.CurrentLocalTag();
        switch (filters)
        {
            case QueryFilters current when !current.Tags.Any(SourceTags.IsLocalTag) && ShouldExposeLocal(args, kinds, current.Tags):
                current.Tags = [local, .. current.Tags];
                break;
            case QueryFiltersLegacy legacy when !legacy.Tags.Any(SourceTags.IsLocalTag) && ShouldExposeLocal(args, kinds, legacy.Tags):
                legacy.Tags = [local, .. legacy.Tags];
                break;
        }
    }

    private bool ShouldExposeLocal(IDictionary<string, object?> args, BaseItemKind[] kinds, IReadOnlyList<string> existingTags)
    {
        if (existingTags.Any(t => SourceTags.TryExtractFriendName(t, out _)))
        {
            return true;
        }

        var types = MediaTypes.Intersect(kinds).ToArray();
        if (types.Length == 0)
        {
            return false;
        }

        var hasLocal = false;
        var hasFederated = false;
        foreach (var item in QueryCandidates(args.TryGetValue("parentId", out var parent) ? parent : null, types))
        {
            if (catalog.IsFederatedPath(item.Path))
            {
                hasFederated = true;
            }
            else
            {
                hasLocal = true;
            }

            if (hasLocal && hasFederated)
            {
                return true;
            }
        }

        return false;
    }

    private IReadOnlyList<BaseItem> QueryCandidates(object? parentArg, BaseItemKind[] types)
    {
        var query = new InternalItemsQuery
        {
            IncludeItemTypes = types,
            IncludeOwnedItems = true,
            IncludeAlternateVersions = true,
            GroupByPresentationUniqueKey = false,
            Recursive = true,
            EnableTotalRecordCount = false,
            DtoOptions = DtoOptions.StoredColumnsOnly
        };

        return parentArg is Guid parentId && libraryManager.GetItemById(parentId) is Folder folder
            ? libraryManager.GetItemList(query, [folder])
            : libraryManager.GetItemList(query);
    }
}
