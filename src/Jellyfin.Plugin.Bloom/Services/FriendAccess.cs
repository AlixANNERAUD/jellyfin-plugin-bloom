using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Extensions;
using Jellyfin.Plugin.Bloom.Models;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Bloom.Services;

/// <summary>
/// Keeps a friend's items away from the users of this server who should not see them, with Jellyfin's own parental
/// control: the friend's tag is among the tags blocked for those users. Jellyfin then leaves the friend's movies and
/// shows out of everything they browse, search or play, and the friend's copies out of their version picker.
/// </summary>
public sealed class FriendAccess
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly FederationStore _store;
    private readonly IUserManager _userManager;
    private readonly ILogger<FriendAccess> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="FriendAccess"/> class.
    /// </summary>
    /// <param name="store">Federation store.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="logger">Logger.</param>
    public FriendAccess(FederationStore store, IUserManager userManager, ILogger<FriendAccess> logger)
    {
        _store = store;
        _userManager = userManager;
        _logger = logger;
    }

    /// <summary>
    /// Brings every user's blocked tags in line with who sees each friend's items.
    /// </summary>
    /// <param name="peerId">A friend whose items are about to be written under <paramref name="shownName"/>, or null.</param>
    /// <param name="shownName">That name: its tag is blocked before any item carries it.</param>
    /// <param name="newUser">A user being created: changed in place, so that whoever created it saves it with its blocked tags.</param>
    /// <returns>A task.</returns>
    public async Task ApplyAsync(string? peerId = null, string? shownName = null, User? newUser = null)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _store.TryUpdate(s => Prepare(s, peerId, shownName));
            var state = _store.Snapshot();
            var restricted = state.Peers.Where(p => p.VisibleTo is not null).ToList();
            var released = state.ReleasedTags.ToList();
            if (restricted.Count == 0 && released.Count == 0)
            {
                return;
            }

            var users = _userManager.GetUsers().Select(u => newUser is not null && u.Id == newUser.Id ? newUser : u).ToList();
            var failed = false;
            foreach (var user in users)
            {
                var current = user.GetPreference(PreferenceKind.BlockedTags);
                var wanted = BlockedTagsFor(user.Id, current, restricted, released);
                if (wanted.SequenceEqual(current, StringComparer.Ordinal))
                {
                    continue;
                }

                user.SetPreference(PreferenceKind.BlockedTags, wanted);
                try
                {
                    await _userManager.UpdateUserAsync(user).ConfigureAwait(false);
                    _logger.LogInformation("Bloom: blocked tags of {User}: {Tags}", user.Username, string.Join(", ", wanted));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Bloom: could not update the blocked tags of {User}", user.Username);
                    failed = true;
                }
            }

            // Released tags are forgotten once no user has them any more (a failed user keeps them for the next time).
            if (!failed && released.Count > 0)
            {
                _store.Update(s => s.ReleasedTags.RemoveAll(released.Contains));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Records the tags to block for each friend only some users see, and releases those of the friends everyone sees.
    /// </summary>
    /// <param name="state">The state, changed in place.</param>
    /// <param name="peerId">A friend about to be shown under <paramref name="shownName"/>, or null.</param>
    /// <param name="shownName">That name.</param>
    /// <returns>Whether something changed.</returns>
    internal static bool Prepare(FederationState state, string? peerId, string? shownName)
    {
        var changed = false;
        foreach (var peer in state.Peers)
        {
            if (peer.VisibleTo is null)
            {
                changed |= Release(state, peer);
                continue;
            }

            changed |= Block(peer, peer.ShownName());
            if (shownName is not null && string.Equals(peer.Id, peerId, StringComparison.Ordinal))
            {
                changed |= Block(peer, shownName);
            }
        }

        return changed;
    }

    /// <summary>
    /// Takes a friend's blocked tags out of its record, to be removed from every user (the friend is gone, or everyone
    /// sees it again).
    /// </summary>
    /// <param name="state">The state, changed in place.</param>
    /// <param name="peer">The friend, in that state.</param>
    /// <returns>Whether something changed.</returns>
    internal static bool Release(FederationState state, PeerRecord peer)
    {
        if (peer.BlockedTags.Count == 0)
        {
            return false;
        }

        state.ReleasedTags.AddRange(peer.BlockedTags.Where(t => !state.ReleasedTags.Contains(t, StringComparer.Ordinal)));
        peer.BlockedTags.Clear();
        return true;
    }

    /// <summary>
    /// The tags a user's parental control should block: the user's own (set in Jellyfin), plus the tags of each friend
    /// the user doesn't see. Tags Bloom blocked for a friend the user sees, or released, are taken out.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="current">The tags blocked now.</param>
    /// <param name="restricted">The friends only some users see.</param>
    /// <param name="released">Tags no friend needs blocked any more.</param>
    /// <returns>The tags to block, in a stable order.</returns>
    internal static string[] BlockedTagsFor(Guid userId, IReadOnlyList<string> current, IReadOnlyList<PeerRecord> restricted, IReadOnlyList<string> released)
    {
        var managed = released.Concat(restricted.SelectMany(p => p.BlockedTags)).Select(Clean).ToHashSet(StringComparer.Ordinal);
        var result = current.Where(t => !managed.Contains(Clean(t))).ToList();
        var seen = result.Select(Clean).ToHashSet(StringComparer.Ordinal);
        foreach (var peer in restricted.Where(p => !p.VisibleTo!.Contains(userId)))
        {
            result.AddRange(peer.BlockedTags.Where(t => seen.Add(Clean(t))));
        }

        return [.. result];
    }

    // Jellyfin compares tags by their clean value (case, accents and punctuation aside).
    private static string Clean(string tag) => string.IsNullOrWhiteSpace(tag) ? string.Empty : tag.GetCleanValue();

    private static bool Block(PeerRecord peer, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var changed = false;
        foreach (var tag in SourceTags.FriendTags(name.Trim()))
        {
            if (!peer.BlockedTags.Any(t => Clean(t) == Clean(tag)))
            {
                peer.BlockedTags.Add(tag);
                changed = true;
            }
        }

        return changed;
    }
}
