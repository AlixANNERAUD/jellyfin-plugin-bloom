using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jellyfin.Plugin.Bloom.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Bloom.Services;

/// <summary>
/// Remembers the friends' movies and episodes that only friends have and that are shown as one item with several
/// versions. Such an item shows the poster of only one copy: the badges of all its copies name every friend who has
/// it ("Alice · Carol"), the one played by default first.
/// </summary>
/// <remarks>
/// A copy is known by its path under the media root, without extension: "&lt;friend id&gt;/&lt;library&gt;/&lt;folder&gt;/&lt;file&gt;".
/// </remarks>
public sealed class SharedCopies
{
    private readonly FederationPaths _paths;
    private readonly ILogger<SharedCopies> _logger;
    private readonly object _lock = new();
    private Dictionary<string, List<string>>? _copies;

    /// <summary>
    /// Initializes a new instance of the <see cref="SharedCopies"/> class.
    /// </summary>
    /// <param name="paths">Federation paths.</param>
    /// <param name="logger">Logger.</param>
    public SharedCopies(FederationPaths paths, ILogger<SharedCopies> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    /// <summary>
    /// Gets the badge label of a friend's copy shown with other friends' copies.
    /// </summary>
    /// <param name="key">The copy (see <see cref="SharedCopies"/>).</param>
    /// <param name="nameOf">The name shown for a friend, null for a friend that is gone.</param>
    /// <returns>"Alice · Carol", or null when the copy stands for one friend only.</returns>
    public string? Label(string? key, Func<string, string?> nameOf)
    {
        if (key is null)
        {
            return null;
        }

        List<string>? friends;
        lock (_lock)
        {
            if (!Load().TryGetValue(key, out friends))
            {
                return null;
            }

            friends = [.. friends];
        }

        var names = friends.Select(nameOf).OfType<string>().Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        return names.Count > 1 ? PosterBadge.GroupLabel(names) : null;
    }

    /// <summary>
    /// Replaces what is known with what the latest grouping found.
    /// </summary>
    /// <param name="copies">Every friend's copy shown with other friends' copies, and their friends in order.</param>
    /// <returns>The friends whose copies changed: their posters must be drawn again.</returns>
    public HashSet<string> Replace(IReadOnlyDictionary<string, List<string>> copies)
    {
        var changed = new HashSet<string>(StringComparer.Ordinal);
        lock (_lock)
        {
            var previous = Load();
            foreach (var key in previous.Keys.Union(copies.Keys, StringComparer.Ordinal))
            {
                var before = previous.GetValueOrDefault(key);
                var after = copies.GetValueOrDefault(key);
                if (before is null || after is null || !before.SequenceEqual(after, StringComparer.Ordinal))
                {
                    changed.Add(OwnerOf(key));
                }
            }

            if (changed.Count == 0)
            {
                return changed;
            }

            _copies = copies.ToDictionary(c => c.Key, c => c.Value.ToList(), StringComparer.Ordinal);
            try
            {
                Directory.CreateDirectory(_paths.DataDir);
                var tmp = _paths.SharedCopiesFile + ".tmp";
                File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(_copies, Json.Options));
                File.Move(tmp, _paths.SharedCopiesFile, overwrite: true);
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Bloom: could not write {File}", _paths.SharedCopiesFile);
            }
        }

        return changed;
    }

    // The friend a copy comes from: its key starts with their id.
    private static string OwnerOf(string key)
    {
        var end = key.IndexOf('/', StringComparison.Ordinal);
        return end > 0 ? key[..end] : key;
    }

    private Dictionary<string, List<string>> Load()
    {
        if (_copies is not null)
        {
            return _copies;
        }

        try
        {
            if (File.Exists(_paths.SharedCopiesFile))
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllBytes(_paths.SharedCopiesFile), Json.Options);
                if (parsed is not null)
                {
                    return _copies = parsed
                        .Where(p => p.Value is { Count: > 1 })
                        .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _logger.LogWarning(ex, "Bloom: {File} is unreadable, starting over", _paths.SharedCopiesFile);
        }

        return _copies = new Dictionary<string, List<string>>(StringComparer.Ordinal);
    }
}
