using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Jellyfin.Extensions;
using Jellyfin.Plugin.Bloom.Models;

namespace Jellyfin.Plugin.Bloom.Services;

/// <summary>
/// Recognizes and formats the Jellyfin tags Bloom uses to identify local and friend-shared media sources.
/// </summary>
internal static class SourceTags
{
    private const string EnFriendPrefix = "Shared by ";
    private const string FrFriendPrefix = "Fédération : ";
    private const string CleanEnFriendPrefix = "shared by ";
    private const string CleanFrFriendPrefix = "federation ";

    /// <summary>
    /// Gets both English and French variants of the virtual tag representing the local server.
    /// </summary>
    public static IReadOnlyList<string> LocalTags { get; } =
    [
        Text.All["LocalSourceTag"].En,
        Text.All["LocalSourceTag"].Fr
    ];

    /// <summary>
    /// Gets the local-source tag in the server's configured display language.
    /// </summary>
    public static string CurrentLocalTag() => Text.GetInServerLanguage("LocalSourceTag");

    /// <summary>
    /// Gets the friend-source tag in the server's configured display language.
    /// </summary>
    public static string CurrentFriendTag(string peerName) => Text.GetInServerLanguage("FriendTag", peerName);

    /// <summary>
    /// Gets both English and French variants of a friend's tag.
    /// </summary>
    public static IReadOnlyList<string> FriendTags(string peerName) =>
    [
        EnFriendPrefix + peerName,
        FrFriendPrefix + peerName
    ];

    /// <summary>
    /// Whether <paramref name="tag"/> identifies the local server.
    /// </summary>
    public static bool IsLocalTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return false;
        }

        var names = Text.All["LocalSourceTag"];
        return string.Equals(tag, names.En, StringComparison.OrdinalIgnoreCase)
            || string.Equals(tag, names.Fr, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Extracts the friend's display name if <paramref name="tag"/> is a Bloom friend tag (or its clean form).
    /// </summary>
    public static bool TryExtractFriendName(string? tag, [NotNullWhen(true)] out string? name)
    {
        name = null;
        if (string.IsNullOrWhiteSpace(tag))
        {
            return false;
        }

        if (tag.StartsWith(EnFriendPrefix, StringComparison.OrdinalIgnoreCase))
        {
            name = tag[EnFriendPrefix.Length..].Trim();
            return name.Length > 0;
        }

        if (tag.StartsWith(FrFriendPrefix, StringComparison.OrdinalIgnoreCase))
        {
            name = tag[FrFriendPrefix.Length..].Trim();
            return name.Length > 0;
        }

        var clean = tag.GetCleanValue();
        if (clean.StartsWith(CleanEnFriendPrefix, StringComparison.Ordinal))
        {
            name = clean[CleanEnFriendPrefix.Length..].Trim();
            return name.Length > 0;
        }

        if (clean.StartsWith(CleanFrFriendPrefix, StringComparison.Ordinal))
        {
            name = clean[CleanFrFriendPrefix.Length..].Trim();
            return name.Length > 0;
        }

        return false;
    }

    /// <summary>
    /// Whether <paramref name="tag"/> is a Bloom source tag (local or friend).
    /// </summary>
    public static bool IsSourceTag(string? tag) => IsLocalTag(tag) || TryExtractFriendName(tag, out _);

    /// <summary>
    /// Finds the peer id matching an extracted friend name, if that peer exists in <paramref name="peers"/>.
    /// </summary>
    public static string? FindPeerId(string friendName, IEnumerable<PeerRecord> peers)
    {
        var cleanName = friendName.GetCleanValue();
        foreach (var peer in peers)
        {
            var shown = peer.ShownName();
            if (string.Equals(shown, friendName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(shown.GetCleanValue(), cleanName, StringComparison.Ordinal))
            {
                return peer.Id;
            }
        }

        return null;
    }
}
