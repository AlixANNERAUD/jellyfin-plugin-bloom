# How Bloom works

English · [Français](how-it-works.fr.md) · [Back to the README](../README.md)

- [Invites, sync and playback](#invites-sync-and-playback)
- [Protocol (v1)](#protocol-v1)
- [Development](#development)

## Invites, sync and playback

```
         Alice's server                                         Bob's server
 ┌──────────────────────────────┐   1. invite link        ┌──────────────────────────────┐
 │ ECDSA key  (fingerprint A1…) │ ──── (Signal, etc.) ──▶ │ ECDSA key  (fingerprint C3…) │
 │                              │ ◀── 2. signed request ─ │                              │
 │                              │ ── 3. signed answer ──▶ │                              │
 │  Movies  (/media/movies)     │                         │  Movies  (/media/movies)     │
 │                              │ ◀── 4. signed catalog ─ │   + Alice's movies (.strm)   │
 │  /Bloom/Peer/Stream ◀────────┼──── 5. playback ────────┼── Bob's player / ffmpeg      │
 └──────────────────────────────┘                         └──────────────────────────────┘
```

1. Alice creates an **invite**, valid for 7 days, and sends Bob its link through a channel she trusts:
   `https://alice.example/Bloom/Join/` followed by her server id (a hash of her public key) and a one-time token.
2. Bob's server reads the invite on Alice's server (`/Bloom/Peer/Invite/…`): her public key, which must hash to
   the id in the link, and what she shares. It shows Alice's **fingerprint** (to compare by voice if they want),
   then sends Alice Bob's own URL and public key, **signed** with his key, along with the token. A `bloom1:` code
   carries the same invite with the whole key in it, for a Bloom older than 0.4.
3. Alice's server checks the token, saves Bob's key and answers with a message **signed** with her key, which
   Bob's server checks against the key from the invite. Nobody can get in between.
4. Each server fetches the **catalog** of what the other shares with it (signed, timestamped requests and
   answers, with replay protection) and writes it to a folder: `Movie (2010) [tmdbid-…]/Movie (2010).strm`,
   plus `.nfo`, `poster.jpg` and subtitles. That folder is added to your library, and Jellyfin indexes it like
   any other movie.
5. The `.strm` file holds the stream URL on the friend's server with a **playback token** (HMAC, valid for that
   movie and your server only, for 30 to 60 days: each sync brings fresh ones). Depending on the device, the
   player reads straight from the friend, or your server relays and transcodes.

After each library scan, Bloom groups the copies of the same movie or episode (matched by TMDB, IMDb or TVDB
id, then compared by file size) using Jellyfin's own versions feature.

## Protocol (v1)

| Endpoint | Authentication | Purpose |
| --- | --- | --- |
| `GET /Bloom/Peer/Info` | none | public identity (id, name, fingerprint) |
| `GET /Bloom/Peer/Invite/{code}` | invite token (in the code) | inviter's key and name, what the invite shares |
| `POST /Bloom/Peer/Pair` | signature + invite token | key exchange |
| `GET /Bloom/Join/{code}` | invite token (in the code) | the page an invite link opens (HTML) |
| `POST /Bloom/Peer/Libraries` | signature | libraries shared with the caller |
| `GET /Bloom/Peer/Catalog?library=&start=&limit=` | signature | a page of the catalog (with playback tokens) |
| `GET /Bloom/Peer/Image/{id}/{type}` | signature | poster, backdrop, logo… |
| `GET /Bloom/Peer/Subtitle/{id}/{index}` | signature | external subtitles |
| `GET /Bloom/Peer/Trickplay/{id}/{width}/{index}.jpg` | signature | an existing Jellyfin trickplay sheet for the shared video |
| `GET /Bloom/Peer/Stream/{id}?p=&t=` | HMAC token | original file, with HTTP Range |
| `POST /Bloom/Peer/Notify` | signature | "my catalog changed", or "I just started" |
| `POST /Bloom/Peer/Wake` | none | does nothing: wakes a server that sleeps when idle, before playback |
| `POST /Bloom/Peer/Unpair` | signature | end of the friendship |

Signed requests carry `X-Bloom-Sender`, `X-Bloom-Timestamp`, `X-Bloom-Nonce` and `X-Bloom-Signature`. The ECDSA
P-256 signature covers the method, the path from `/Bloom/Peer/` on (so reverse proxy prefixes don't break it),
the query, the recipient, the sender, the timestamp, the nonce and the SHA-256 of the body. JSON answers are
signed by the recipient and bound to the request's nonce.

Bloom only follows a friend to a new address once that address answers `/Bloom/Peer/Info` with the friend's id
and key, and never follows redirects: a friend's server cannot send your server's requests elsewhere, such as
to your own network.

## Development

You need the .NET 10 SDK, and Docker for the end-to-end test.

```bash
dotnet test Bloom.slnx                               # unit tests
./dev/e2e.sh                                         # two real Jellyfin 12.4 servers become friends: ~65 checks
DEMO=1 ./dev/e2e.sh                                  # same, then leaves Alice (localhost:8101) and Bob (:8102) running, admin/admin
dotnet publish src/Jellyfin.Plugin.Bloom -c Release  # the plugin: Jellyfin.Plugin.Bloom.dll
```

The end-to-end test generates test media, sets up both servers, exchanges keys, syncs both ways and checks:
libraries with different names, no duplicates, versions, posters with their badge, subtitles, relayed and direct
playback, seeking, downloads, rejection of forged tokens and signatures, then unsharing and removing a friend.

```
src/Jellyfin.Plugin.Bloom/
  Crypto/         ECDSA identity, signatures, playback tokens, replay protection
  Services/       pairing, catalog (friend side), sync and .strm/.nfo writing (your side), libraries, versions
  Api/            PeerController (server to server, signed), AdminController (dashboard)
  Configuration/  the dashboard page
tests/            unit tests
dev/              two-server docker-compose and end-to-end test
```

Releases are built by GitHub Actions: pushing a `vX.Y.Z` tag publishes the zip and updates the catalog manifest.
The changes are listed in [CHANGELOG.md](../CHANGELOG.md).
