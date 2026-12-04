using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Bloom.Crypto;
using Jellyfin.Plugin.Bloom.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Bloom.Services;

/// <summary>
/// Error shown to the admin (or returned to a friend) as is.
/// </summary>
public sealed class FederationException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FederationException"/> class.
    /// </summary>
    /// <param name="key">Text key (see <see cref="Text"/>).</param>
    /// <param name="args">Values for the placeholders of the text.</param>
    public FederationException(string key, params object?[] args)
        : base(Text.Get(key, args))
    {
        Key = key;
    }

    /// <summary>
    /// Gets the text key, sent along with the error to a friend's server.
    /// </summary>
    public string Key { get; }
}

/// <summary>
/// An invite read from a link or a code, with what it shares when the inviter's server said so (links only).
/// </summary>
/// <param name="Invite">The invite.</param>
/// <param name="Libraries">Libraries shared by the invite, or null when unknown (bloom1 codes).</param>
public sealed record ResolvedInvite(InviteCode Invite, IReadOnlyList<InviteLibrary>? Libraries);

/// <summary>
/// An invite just created: the link to send, and the same invite as a code for friends whose Bloom is older than 0.4.
/// </summary>
/// <param name="Link">Invite link.</param>
/// <param name="Code">The same invite as a "bloom1:" code.</param>
/// <param name="ExpiresUtc">Expiry.</param>
public sealed record CreatedInvite(string Link, string Code, DateTime ExpiresUtc);

/// <summary>
/// Friendship establishment: invites and the key exchange.
/// <para>
/// 1. Alice creates an invite and sends it to Bob through a trusted channel: either a link (her URL, then her server
///    id and a one-time token; Bob's server reads her key at that URL and checks it against the id, which is a hash
///    of it), or a "bloom1:" code (her URL, public key and the token).<br/>
/// 2. Bob accepts it: his server sends its own URL and public key to Alice's server, signed with his key, with the token.<br/>
/// 3. Alice's server checks the token, stores Bob's key and answers with a response signed by her key,
///    which Bob's server checks against the key from the invite (no man in the middle possible).<br/>
/// From then on, every request between the two servers is signed and verified.
/// </para>
/// </summary>
public sealed class PairingService
{
    private const int MaxInviteLibraries = 50;
    private const int MaxShownName = 100;

    private static readonly TimeSpan InviteLifetime = TimeSpan.FromDays(7);

    private readonly FederationStore _store;
    private readonly ServerIdentity _identity;
    private readonly PeerClient _client;
    private readonly ILogger<PairingService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PairingService"/> class.
    /// </summary>
    /// <param name="store">Store.</param>
    /// <param name="identity">Our identity.</param>
    /// <param name="client">Peer client.</param>
    /// <param name="logger">Logger.</param>
    public PairingService(FederationStore store, ServerIdentity identity, PeerClient client, ILogger<PairingService> logger)
    {
        _store = store;
        _identity = identity;
        _client = client;
        _logger = logger;
    }

    /// <summary>
    /// Normalizes and validates a public URL.
    /// </summary>
    /// <param name="url">URL.</param>
    /// <returns>Normalized URL, or null if invalid.</returns>
    public static string? NormalizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    /// <summary>
    /// Decodes and validates an invite code.
    /// </summary>
    /// <param name="code">Code.</param>
    /// <returns>The invite.</returns>
    public static InviteCode DecodeInvite(string? code)
    {
        code = code?.Trim();
        if (string.IsNullOrEmpty(code) || !code.StartsWith(FedProtocol.InvitePrefix, StringComparison.Ordinal))
        {
            throw new FederationException("NotAnInvite");
        }

        var bytes = FedProtocol.TryDecodeBase64Url(code[FedProtocol.InvitePrefix.Length..]) ?? throw new FederationException("CorruptInvite");
        InviteCode? invite;
        try
        {
            invite = JsonSerializer.Deserialize<InviteCode>(bytes, Json.Options);
        }
        catch (JsonException)
        {
            invite = null;
        }

        if (invite is null || invite.V != FedProtocol.Version || string.IsNullOrEmpty(invite.Token))
        {
            throw new FederationException("IncompatibleInvite");
        }

        if (!ServerIdentity.IsValidPublicKey(invite.Key) || ServerIdentity.ComputeServerId(invite.Key) != invite.Id)
        {
            throw new FederationException("InvalidInviteKey");
        }

        invite.Url = NormalizeUrl(invite.Url) ?? throw new FederationException("InvalidInviteUrl");
        CheckExpiry(invite.Exp);
        return invite;
    }

    // The expiry the inviter wrote, compared as a number: a date can't hold every value it may send.
    private static void CheckExpiry(long exp)
    {
        if (exp > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            throw new FederationException("IncompatibleInvite");
        }

        if (exp < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        {
            throw new FederationException("InviteExpired");
        }
    }

    /// <summary>
    /// Splits the code of an invite link into the inviter's server id and the invite token.
    /// </summary>
    /// <param name="code">Code (the end of the link).</param>
    /// <param name="serverId">Inviter's server id.</param>
    /// <param name="token">Invite token.</param>
    /// <returns>Whether the code is well formed.</returns>
    public static bool TryParseLinkCode(string? code, out string serverId, out string token)
    {
        serverId = token = string.Empty;
        var bytes = code is { Length: 43 } ? FedProtocol.TryDecodeBase64Url(code) : null;
        if (bytes is not { Length: 32 })
        {
            return false;
        }

        serverId = Convert.ToHexStringLower(bytes, 0, 16);
        token = Base64Url.EncodeToString(bytes.AsSpan(16));
        return true;
    }

    /// <summary>
    /// Splits an invite link into the inviter's address and the code.
    /// </summary>
    /// <param name="link">Link, such as https://jellyfin.example.com/Bloom/Join/….</param>
    /// <param name="baseUrl">Inviter's address (the link's URL before "/Bloom/Join/").</param>
    /// <param name="code">Code.</param>
    /// <returns>Whether it is an invite link.</returns>
    public static bool TryParseLink(string? link, out string baseUrl, out string code)
    {
        baseUrl = code = string.Empty;
        if (string.IsNullOrWhiteSpace(link)
            || !Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        var path = uri.AbsolutePath;
        var index = path.LastIndexOf(FedProtocol.JoinPath, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return false;
        }

        code = path[(index + FedProtocol.JoinPath.Length)..].TrimEnd('/');
        baseUrl = NormalizeUrl(uri.GetLeftPart(UriPartial.Authority) + path[..index]) ?? string.Empty;
        return baseUrl.Length > 0 && TryParseLinkCode(code, out _, out _);
    }

    /// <summary>
    /// Creates an invite.
    /// </summary>
    /// <param name="sharedLibraryIds">Libraries the new friend will see.</param>
    /// <param name="label">Free label.</param>
    /// <returns>The link, the same invite as a code, and its expiry.</returns>
    public CreatedInvite CreateInvite(List<Guid> sharedLibraryIds, string? label)
    {
        var settings = _store.Snapshot().Settings;
        var url = NormalizeUrl(settings.PublicUrl) ?? throw new FederationException("SetPublicUrlFirst");
        var tokenBytes = RandomNumberGenerator.GetBytes(16);
        var token = Base64Url.EncodeToString(tokenBytes);
        var expires = DateTime.UtcNow.Add(InviteLifetime);

        _store.Update(s =>
        {
            s.Invites.RemoveAll(i => i.ExpiresUtc < DateTime.UtcNow);
            s.Invites.Add(new PendingInvite
            {
                TokenHash = FedProtocol.HashSecret(token),
                ExpiresUtc = expires,
                SharedLibraryIds = sharedLibraryIds.Distinct().ToList(),
                Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim()
            });
        });

        var linkCode = Base64Url.EncodeToString([.. Convert.FromHexString(_identity.ServerId), .. tokenBytes]);
        return new CreatedInvite(url + FedProtocol.JoinPath + linkCode, LegacyCode(url, token, expires), expires);
    }

    /// <summary>
    /// Finds the pending invite of a link's code, if it is one of ours and still valid.
    /// </summary>
    /// <param name="code">Code (the end of the link).</param>
    /// <returns>The invite and its token, or null.</returns>
    public (PendingInvite Invite, string Token)? FindInvite(string? code)
    {
        if (!TryParseLinkCode(code, out var serverId, out var token) || serverId != _identity.ServerId)
        {
            return null;
        }

        var invite = _store.FindInvite(FedProtocol.HashSecret(token));
        return invite is null ? null : (invite, token);
    }

    /// <summary>
    /// Writes one of our invites as a "bloom1:" code, which friends with a Bloom older than 0.4 can paste.
    /// </summary>
    /// <param name="url">Our public URL.</param>
    /// <param name="token">Invite token.</param>
    /// <param name="expiresUtc">Expiry.</param>
    /// <returns>The code.</returns>
    public string LegacyCode(string url, string token, DateTime expiresUtc)
    {
        var invite = new InviteCode
        {
            V = FedProtocol.Version,
            Id = _identity.ServerId,
            Name = _store.GetDisplayName(),
            Url = url,
            Key = _identity.PublicKey,
            Token = token,
            Exp = new DateTimeOffset(DateTime.SpecifyKind(expiresUtc, DateTimeKind.Utc)).ToUnixTimeSeconds()
        };

        return FedProtocol.InvitePrefix + Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(invite, Json.Options));
    }

    /// <summary>
    /// Reads an invite link or a "bloom1:" code. For a link, asks the inviter's server for its key and checks it
    /// against the server id in the link.
    /// </summary>
    /// <param name="input">Link or code.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The invite.</returns>
    public async Task<ResolvedInvite> ResolveInviteAsync(string? input, CancellationToken cancellationToken)
    {
        var text = input?.Trim() ?? string.Empty;
        if (text.StartsWith(FedProtocol.InvitePrefix, StringComparison.Ordinal))
        {
            return new ResolvedInvite(DecodeInvite(text), null);
        }

        if (!TryParseLink(text, out var baseUrl, out var code))
        {
            throw new FederationException("NotAnInvite");
        }

        TryParseLinkCode(code, out var serverId, out var token);
        if (serverId == _identity.ServerId)
        {
            throw new FederationException("OwnInvite");
        }

        var details = await _client.GetInviteAsync(baseUrl, code, cancellationToken).ConfigureAwait(false);
        if (details.V != FedProtocol.Version)
        {
            throw new FederationException("IncompatibleInvite");
        }

        if (!ServerIdentity.IsValidPublicKey(details.Key) || ServerIdentity.ComputeServerId(details.Key) != serverId)
        {
            throw new FederationException("InvalidInviteKey");
        }

        CheckExpiry(details.Exp);

        // Only the key is checked (against the id): what else the answer says is shown, so it is kept short.
        var invite = new InviteCode
        {
            V = details.V,
            Id = serverId,
            Name = string.IsNullOrWhiteSpace(details.Name) ? new Uri(baseUrl).Host : Shorten(details.Name.Trim()),
            Url = baseUrl,
            Key = details.Key,
            Token = token,
            Exp = details.Exp
        };
        var libraries = (details.Libraries ?? [])
            .Where(l => l is not null)
            .Take(MaxInviteLibraries)
            .Select(l => new InviteLibrary
            {
                Name = Shorten(l.Name?.Trim() ?? string.Empty),
                CollectionType = l.CollectionType is "movies" or "tvshows" or "mixed" ? l.CollectionType : string.Empty
            })
            .ToList();
        return new ResolvedInvite(invite, libraries);
    }

    private static string Shorten(string text) => text.Length <= MaxShownName ? text : text[..MaxShownName] + "…";

    /// <summary>
    /// Accepts a friend's invite: performs the key exchange with their server.
    /// </summary>
    /// <param name="code">Invite link or code.</param>
    /// <param name="sharedLibraryIds">Our libraries shared back with them.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The new friend.</returns>
    public async Task<PeerRecord> AcceptInviteAsync(string code, List<Guid> sharedLibraryIds, CancellationToken cancellationToken)
    {
        var invite = (await ResolveInviteAsync(code, cancellationToken).ConfigureAwait(false)).Invite;
        if (invite.Id == _identity.ServerId)
        {
            throw new FederationException("OwnInvite");
        }

        if (_store.FindPeer(invite.Id) is not null)
        {
            throw new FederationException("AlreadyFriends");
        }

        var settings = _store.Snapshot().Settings;
        var myUrl = NormalizeUrl(settings.PublicUrl) ?? throw new FederationException("SetPublicUrlForFriend");

        var request = new PairRequest
        {
            V = FedProtocol.Version,
            Token = invite.Token,
            Id = _identity.ServerId,
            Name = _store.GetDisplayName(),
            Url = myUrl,
            Key = _identity.PublicKey
        };

        // The answer must be signed with the key from the invite: proves we reached the real inviter.
        var endpoint = new PeerEndpoint(invite.Id, invite.Url, invite.Key);
        var response = await _client.SendJsonAsync<PairResponse>(endpoint, HttpMethod.Post, "/Bloom/Peer/Pair", request, cancellationToken).ConfigureAwait(false);
        if (response.Id != invite.Id)
        {
            throw new FederationException("IdentityMismatch");
        }

        var peer = new PeerRecord
        {
            Id = invite.Id,
            Name = string.IsNullOrWhiteSpace(response.Name) ? invite.Name : response.Name.Trim(),
            Url = NormalizeUrl(response.Url) ?? invite.Url,
            PublicKey = invite.Key,
            DateAdded = DateTime.UtcNow,
            LastSeen = DateTime.UtcNow,
            StreamSecret = StreamTokens.NewSecret(),
            SharedLibraryIds = sharedLibraryIds.Distinct().ToList()
        };

        _store.Update(s =>
        {
            s.Peers.RemoveAll(p => p.Id == peer.Id);
            s.Peers.Add(peer);
        });

        _logger.LogInformation("Bloom: now federated with {Name} ({Url})", peer.Name, peer.Url);
        return peer;
    }

    /// <summary>
    /// Handles a pairing request from a friend who received our invite.
    /// The caller has already verified that <paramref name="request"/> is signed by <see cref="PairRequest.Key"/>.
    /// </summary>
    /// <param name="request">Request.</param>
    /// <returns>Our answer.</returns>
    public PairResponse HandlePairRequest(PairRequest request)
    {
        if (request.V != FedProtocol.Version)
        {
            throw new FederationException("IncompatibleProtocol");
        }

        if (!ServerIdentity.IsValidPublicKey(request.Key) || ServerIdentity.ComputeServerId(request.Key) != request.Id)
        {
            throw new FederationException("InvalidKey");
        }

        if (request.Id == _identity.ServerId)
        {
            throw new FederationException("SelfFriend");
        }

        var url = NormalizeUrl(request.Url) ?? throw new FederationException("InvalidUrl");
        if (string.IsNullOrEmpty(request.Token))
        {
            throw new FederationException("UnknownInvite");
        }

        var hash = FedProtocol.HashSecret(request.Token);
        var name = string.IsNullOrWhiteSpace(request.Name) ? url : request.Name.Trim();

        var accepted = _store.TryUpdate(s =>
        {
            var invite = s.Invites.Find(i => i.TokenHash == hash && i.ExpiresUtc > DateTime.UtcNow);
            if (invite is null)
            {
                return false;
            }

            s.Invites.Remove(invite);
            var existing = s.Peers.Find(p => p.Id == request.Id);
            if (existing is not null)
            {
                existing.Url = url;
                existing.Name = name;
                existing.RevokedByPeer = false;

                // Pairing again starts over: stream links handed out before stop working.
                existing.StreamSecret = StreamTokens.NewSecret();
                existing.SharedLibraryIds = existing.SharedLibraryIds.Union(invite.SharedLibraryIds).ToList();
                return true;
            }

            s.Peers.Add(new PeerRecord
            {
                Id = request.Id,
                Name = name,
                Url = url,
                PublicKey = request.Key,
                DateAdded = DateTime.UtcNow,
                LastSeen = DateTime.UtcNow,
                StreamSecret = StreamTokens.NewSecret(),
                SharedLibraryIds = invite.SharedLibraryIds
            });
            return true;
        });

        if (!accepted)
        {
            throw new FederationException("UnknownInvite");
        }

        _logger.LogInformation("Bloom: {Name} ({Url}) accepted our invite", name, url);
        return new PairResponse
        {
            Id = _identity.ServerId,
            Name = _store.GetDisplayName(),
            Url = NormalizeUrl(_store.Snapshot().Settings.PublicUrl) ?? string.Empty
        };
    }
}
