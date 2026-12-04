using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Bloom.Crypto;
using Jellyfin.Plugin.Bloom.Models;
using Jellyfin.Plugin.Bloom.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Bloom.Tests;

public sealed class InviteLinkTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bloom-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Fact]
    public async Task ALinkLeadsToTheInviteAndItsKey()
    {
        var alice = Server("Alice", "https://alice.example/jellyfin/");
        string? asked = null;
        var bob = Server("Bob", "https://bob.example", request =>
        {
            asked = request.RequestUri!.ToString();
            return Details(alice, request);
        });

        var created = alice.Pairing.CreateInvite([], "Bob");
        Assert.StartsWith("https://alice.example/jellyfin/Bloom/Join/", created.Link, StringComparison.Ordinal);
        Assert.Equal(43, created.Link.Split('/').Last().Length);

        var (invite, libraries) = await bob.Pairing.ResolveInviteAsync(" " + created.Link + "\n", CancellationToken.None);
        Assert.StartsWith("https://alice.example/jellyfin/Bloom/Peer/Invite/", asked, StringComparison.Ordinal);
        Assert.Equal(alice.Identity.ServerId, invite.Id);
        Assert.Equal(alice.Identity.PublicKey, invite.Key);
        Assert.Equal("https://alice.example/jellyfin", invite.Url);
        Assert.Equal("Alice", invite.Name);
        Assert.NotNull(libraries);

        // The token Bob's server will send is the one Alice's server waits for.
        Assert.Equal(FedProtocol.HashSecret(invite.Token), Assert.Single(alice.Store.Snapshot().Invites).TokenHash);
    }

    [Fact]
    public void TheCodeIsTheSameInviteForAnOlderBloom()
    {
        var alice = Server("Alice", "https://alice.example");
        var created = alice.Pairing.CreateInvite([], null);

        var legacy = PairingService.DecodeInvite(created.Code);
        Assert.StartsWith(FedProtocol.InvitePrefix, created.Code, StringComparison.Ordinal);
        Assert.True(PairingService.TryParseLink(created.Link, out _, out var code));
        Assert.True(PairingService.TryParseLinkCode(code, out var serverId, out var token));
        Assert.Equal(alice.Identity.ServerId, serverId);
        Assert.Equal(alice.Identity.ServerId, legacy.Id);
        Assert.Equal(token, legacy.Token);
        Assert.Equal("https://alice.example", legacy.Url);
    }

    [Fact]
    public async Task ALinkAnsweredWithAnotherKeyIsRejected()
    {
        var alice = Server("Alice", "https://alice.example");
        using var mallory = ServerIdentity.CreateEphemeral();
        var bob = Server("Bob", "https://bob.example", request => Details(alice, request, mallory.PublicKey));

        var created = alice.Pairing.CreateInvite([], null);
        var error = await Assert.ThrowsAsync<FederationException>(() => bob.Pairing.ResolveInviteAsync(created.Link, CancellationToken.None));
        Assert.Equal("InvalidInviteKey", error.Key);
    }

    [Fact]
    public async Task AUsedOrUnknownLinkIsRejected()
    {
        var alice = Server("Alice", "https://alice.example");
        var bob = Server("Bob", "https://bob.example", request => Details(alice, request));
        var created = alice.Pairing.CreateInvite([], null);
        alice.Store.Update(s => s.Invites.Clear());

        var error = await Assert.ThrowsAsync<FederationException>(() => bob.Pairing.ResolveInviteAsync(created.Link, CancellationToken.None));
        Assert.Equal("UnknownInvite", error.Key);
    }

    [Fact]
    public async Task OwnLinkIsRecognised()
    {
        var alice = Server("Alice", "https://alice.example");
        var created = alice.Pairing.CreateInvite([], null);
        var error = await Assert.ThrowsAsync<FederationException>(() => alice.Pairing.ResolveInviteAsync(created.Link, CancellationToken.None));
        Assert.Equal("OwnInvite", error.Key);
    }

    [Fact]
    public void OnlyValidInvitesOfThisServerAreFound()
    {
        var alice = Server("Alice", "https://alice.example");
        var other = Server("Other", "https://other.example");
        PairingService.TryParseLink(alice.Pairing.CreateInvite([], null).Link, out _, out var code);
        PairingService.TryParseLink(other.Pairing.CreateInvite([], null).Link, out _, out var otherCode);

        Assert.NotNull(alice.Pairing.FindInvite(code));
        Assert.Null(alice.Pairing.FindInvite(otherCode));
        Assert.Null(alice.Pairing.FindInvite(code[..^1] + (code[^1] == 'A' ? 'B' : 'A')));
        Assert.Null(alice.Pairing.FindInvite(null));

        alice.Store.Update(s => s.Invites.ForEach(i => i.ExpiresUtc = DateTime.UtcNow.AddMinutes(-1)));
        Assert.Null(alice.Pairing.FindInvite(code));
    }

    [Theory]
    [InlineData("https://alice.example/Bloom/Join/{code}", "https://alice.example")]
    [InlineData("https://alice.example/jellyfin/Bloom/Join/{code}/", "https://alice.example/jellyfin")]
    [InlineData("http://192.168.1.10:8096/bloom/join/{code}?utm=x#top", "http://192.168.1.10:8096")]
    public void LinksAreParsed(string link, string expectedBase)
    {
        var code = Base64Url(new byte[32]);
        Assert.True(PairingService.TryParseLink(link.Replace("{code}", code, StringComparison.Ordinal), out var baseUrl, out var parsed));
        Assert.Equal(expectedBase, baseUrl);
        Assert.Equal(code, parsed);
    }

    [Theory]
    [InlineData("https://alice.example/Bloom/Peer/Info")]
    [InlineData("https://alice.example/Bloom/Join/tooShort")]
    [InlineData("ftp://alice.example/Bloom/Join/AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("alice.example/Bloom/Join/AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("https://user:secret@alice.example/Bloom/Join/AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("bloom1:abc")]
    [InlineData("")]
    public void OtherTextsAreNotLinks(string text)
        => Assert.False(PairingService.TryParseLink(text, out _, out _));

    [Theory]
    [InlineData(5000, 200, 150, false)] // Under 64 KB: read, then shortened.
    [InlineData(5000, 500, 5000, true)] // Megabytes: refused before reading.
    public async Task WhatTheInviterSaysBesidesItsKeyIsKeptShort(int nameLength, int libraryCount, int libraryNameLength, bool refused)
    {
        var alice = Server("Alice", "https://alice.example");
        var bob = Server("Bob", "https://bob.example", request =>
        {
            var answer = Details(alice, request);
            var details = JsonSerializer.Deserialize<InviteDetails>(answer.Content.ReadAsStream(), Json.Options)!;
            details.Name = new string('A', nameLength);
            details.Libraries = Enumerable.Range(0, libraryCount)
                .Select(_ => new InviteLibrary { Name = new string('L', libraryNameLength), CollectionType = "<b>" })
                .ToList();
            answer.Content = new StringContent(JsonSerializer.Serialize(details, Json.Options), Encoding.UTF8, "application/json");
            return answer;
        });

        var link = alice.Pairing.CreateInvite([], null).Link;
        if (refused)
        {
            await Assert.ThrowsAsync<PeerRequestException>(() => bob.Pairing.ResolveInviteAsync(link, CancellationToken.None));
            return;
        }

        var (invite, libraries) = await bob.Pairing.ResolveInviteAsync(link, CancellationToken.None);
        Assert.Equal(101, invite.Name.Length);
        Assert.Equal(50, libraries!.Count);
        Assert.All(libraries, l => Assert.True(l.Name.Length <= 101 && l.CollectionType.Length == 0));
    }

    [Theory]
    [InlineData(long.MaxValue, "IncompatibleInvite")] // Beyond what a date holds: refused, not a crash.
    [InlineData(-1L, "InviteExpired")]
    public async Task AnExpiryNoDateCanHoldIsRefused(long exp, string error)
    {
        var alice = Server("Alice", "https://alice.example");
        var bob = Server("Bob", "https://bob.example", request =>
        {
            var answer = Details(alice, request);
            var details = JsonSerializer.Deserialize<InviteDetails>(answer.Content.ReadAsStream(), Json.Options)!;
            details.Exp = exp;
            answer.Content = new StringContent(JsonSerializer.Serialize(details, Json.Options), Encoding.UTF8, "application/json");
            return answer;
        });

        var link = alice.Pairing.CreateInvite([], null).Link;
        var thrown = await Assert.ThrowsAsync<FederationException>(() => bob.Pairing.ResolveInviteAsync(link, CancellationToken.None));
        Assert.Equal(error, thrown.Key);
    }

    [Fact]
    public async Task NeitherLinkNorCodeIsRejected()
    {
        var bob = Server("Bob", "https://bob.example");
        var error = await Assert.ThrowsAsync<FederationException>(() => bob.Pairing.ResolveInviteAsync("hello", CancellationToken.None));
        Assert.Equal("NotAnInvite", error.Key);
    }

    private static string Base64Url(byte[] bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);

    // What Alice's server answers at /Bloom/Peer/Invite/{code} (see PeerController.Invite), optionally with another key.
    private static HttpResponseMessage Details(TestServer alice, HttpRequestMessage request, string? key = null)
    {
        var code = request.RequestUri!.AbsolutePath.Split('/').Last();
        if (alice.Pairing.FindInvite(code) is not { } found)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var details = new InviteDetails
        {
            V = FedProtocol.Version,
            Name = alice.Store.GetDisplayName(),
            Key = key ?? alice.Identity.PublicKey,
            Exp = new DateTimeOffset(found.Invite.ExpiresUtc).ToUnixTimeSeconds()
        };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(details, Json.Options), Encoding.UTF8, "application/json")
        };
    }

    private TestServer Server(string name, string url, Func<HttpRequestMessage, HttpResponseMessage>? answer = null)
    {
        var dir = Path.Combine(_dir, name);
        Directory.CreateDirectory(dir);
        var store = new FederationStore(new FederationPaths(dir), null, NullLogger<FederationStore>.Instance);
        store.Update(s =>
        {
            s.Settings.PublicUrl = url;
            s.Settings.ServerName = name;
        });
        var identity = ServerIdentity.CreateEphemeral();
        var factory = new Factory(new Handler(answer ?? (_ => new HttpResponseMessage(HttpStatusCode.NotFound))));
        var client = new PeerClient(factory, identity, NullLogger<PeerClient>.Instance);
        return new TestServer(new PairingService(store, identity, client, NullLogger<PairingService>.Instance), store, identity);
    }

    private sealed record TestServer(PairingService Pairing, FederationStore Store, ServerIdentity Identity);

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer(request));
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
