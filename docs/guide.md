# Bloom guide

English · [Français](guide.fr.md) · [Back to the README](../README.md)

- [What Bloom does](#what-bloom-does)
- [Install by hand](#install-by-hand)
- [The settings page](#the-settings-page)
- [Radarr and Sonarr](#radarr-and-sonarr)
- [Networking](#networking)
- [Good to know](#good-to-know)

For invites, sync, playback and the protocol between servers, see [How it works](how-it-works.md).

## What Bloom does

Every friend keeps their own server, files and accounts. You add each other by exchanging an invite and choose
what you share. Then:

- **Their movies and shows are in your libraries.** They come with posters, summaries, cast and subtitles, and
  are mixed with yours or kept in a separate library, as you prefer. Libraries are matched by type, so their
  "Films" land in your "Movies", or in one of your Mixed Movies and Shows libraries if you pick it. A shared Mixed
  Movies and Shows library is offered as separate movie and show imports. Your users have nothing to set up.
- **Playback comes from your friend's server.** Nothing is copied: Bloom only writes small `.strm`, `.nfo` and
  image files. Players stream directly from your friend, or through your server when it has to transcode.
- **It works in every Jellyfin app**: web, Android TV, iOS, Swiftfin, Findroid, Infuse… A friend's movie is an
  ordinary Jellyfin item. *Download* also returns the actual video.
- **Trickplay previews** appear when scrubbing if your friend's Jellyfin has already generated them and both
  servers support sharing them. Bloom fetches the preview sheets as needed, without re-encoding the video.
- **You can tell what comes from whom.** A badge with your friend's name is drawn on their posters and episode
  images, so it shows on every app. Pick its style: tinted glass in the friend's colour, a corner ribbon, a tab,
  the poster's own colour, a discreet mark… You can also rename a friend on your side. Each item is also tagged
  "Shared by Alice", for filtering.
- **Intros.** Set a short video as your server's intro: your friends' Jellyfin plays it before each of your
  movies, like a streaming service's logo, in the apps that support cinema mode (web, desktop, Android). Not when
  resuming. To play it before your own movies and episodes too, tick *Play my server's intro before my own
  movies and episodes* in *Bloom → Libraries*. It is off by default. Jellyfin asks for the intro of a movie, not
  of the version picked: your intro also plays when you pick a friend's version of one of your movies.
- **No duplicates.** If you already have exactly the same file, it is not imported. If you have the movie or
  episode in another quality, your friend's copy becomes a **version** in Jellyfin's version picker ("Alice
  4K"), and yours stays the default. When several friends have a movie or episode you don't, it shows once, with
  a version for each of them (the best one plays by default), and its badge names them all ("Alice · Carol"). In
  a show, only the episodes you're missing are added.
- **It stays up to date.** When a friend adds something, their server tells yours, which updates within minutes.
  A full sync also runs every 6 hours.
- **Radarr, Sonarr and Jellyseerr know what your friends have** (optional): they don't download it a second time.
  See [Radarr and Sonarr](#radarr-and-sonarr).
- **You choose who sees them.** A friend's movies and shows are for everyone on your server, or only for the users
  you tick. The others don't see them anywhere, nor their copies in the version picker, and neither do the users
  you create later.
- **It's private and revocable.** Each server has its own key, invites are checked with a fingerprint, and every
  request between servers is signed. You choose what each friend sees. Removing a friend removes their items
  from your server and yours from theirs, and their playback links stop working.

## Install by hand

The [README](../README.md#install) explains how to install Bloom from the plugin catalog. To install it by hand
instead, download `bloom_x.y.z.0.zip` from the
[latest release](https://github.com/qberal/jellyfin-plugin-bloom/releases/latest) and unzip it into a new `Bloom`
folder inside Jellyfin's plugin folder, then restart Jellyfin:

| Jellyfin install | Plugin folder |
| --- | --- |
| Docker (official image) | `/config/plugins/` |
| Linux package | `/var/lib/jellyfin/plugins/` |
| Windows | `%LOCALAPPDATA%\jellyfin\plugins\` |

## The settings page

Bloom's settings page (*Dashboard → Bloom*) has five tabs: **My friends**, **Add a friend**, **This server**,
**Libraries** and **Radarr and Sonarr**.

1. **This server.** Enter your server's **public URL** (for example `https://jellyfin.example.com`, see
   [Networking](#networking)) and the name your friends will see.
2. **Add a friend.** Tick what you share with them, create an invite and send them the **link** through a
   channel you trust (Signal, WhatsApp…), or let them scan its QR code. An invite works once and expires after 7
   days.
3. **Your friend joins.** The link opens a page on your server that says who invites them and what you share. They
   enter the address of their Jellyfin and land on their Bloom page, invite filled in (they can also paste the
   link there). They check the invite, tick what they share with you in return, then accept. Both servers sync
   right away. If their Bloom is older than 0.4, the page gives them the same invite as a `bloom1:` code to paste
   instead (it is also under the link on your side).
4. **My friends.** Each friend is a row: what you share with them, what they share with you, and the last sync.
   Click it to unfold its settings:
   - **Name**: the pencil renames the friend on your server.
   - **I share**: what you share with them. Change it at any time.
   - **Alice shares**: where each of their libraries goes. **Add to "Movies"** (the default: mixed with yours),
     **Separate library** (a library named after theirs is created, like "Films (Alice)"), or **Don't import**.
   - **Seen by**: everyone on your server (the default), or only the users you tick.

   Below are **Sync now**, **Pause** (both ways) and **Remove**, with the date you became friends and their
   fingerprint.

**Libraries** sets how their items arrive in yours (what you already have, versions, badges, intros). Sync
settings are under *Dashboard → Scheduled tasks → Bloom*.

## Radarr and Sonarr

**Jellyseerr** (Seerr) needs nothing: it reads Jellyfin, so it already shows your friends' movies and episodes as
available. **Radarr and Sonarr** only know what is on their disk. Bloom can tell them: enter their address and API
key in *Bloom → Radarr and Sonarr* (Radarr 4 and Sonarr 4 or later).

- **What a friend already has isn't downloaded a second time.** A movie Radarr is looking for, or an episode
  Sonarr is looking for, is unmonitored and tagged `bloom` when a friend has it. By default, only when their copy
  is good enough for your quality profile: if your profile wants 4K and your friend has 1080p, Radarr keeps
  looking. You can also choose to never download what a friend has, or to download it anyway.
- **Add my friends' movies and shows** (off by default): they go to Radarr and Sonarr unmonitored, tagged `bloom`,
  in the root folder and quality profile you use most. Whoever adds a movie there then sees that it's already
  there, and import lists don't add it again. Handy without Jellyseerr.
- **Bloom undoes it** once no friend has the item any more for 12 hours: monitored again and searched for, or
  removed if Bloom added it. The 12 hours avoid downloads when a friend's items disappear for a moment (folder
  moved, friend paused).
- **You keep the last word.** Monitor an item yourself and Bloom leaves it alone. Delete an item Bloom added, and
  it isn't added back.
- Emptying the address of Radarr or Sonarr disconnects it, after undoing everything Bloom changed there.

A friend's copy counts by its resolution (4K, 1080p, 720p, SD), compared with your profile's cutoff, or with the
lowest quality it accepts when it doesn't upgrade. When several friends have the same movie or show, it counts
once: the best copy, and every episode any of them has.

## Networking

Your friends' servers, and their players, must be able to reach your server, and you must reach theirs.

- **Use HTTPS.** Put Jellyfin behind a reverse proxy such as [Caddy](https://caddyserver.com), Nginx or
  Traefik. Browsers on an HTTPS page refuse to play an HTTP stream.

  ```caddy
  jellyfin.example.com {
      reverse_proxy localhost:8096
  }
  ```

- **You don't have to expose all of Jellyfin.** Friends' servers only ever call `/Bloom/Peer/…`, and your
  friends open `/Bloom/Join/…` (the page of an invite link), so you can publish those paths alone, on their own
  domain, and use that domain as your public URL:

  ```caddy
  bloom.example.com {
      @bloom path /Bloom/Peer/* /Bloom/Join/*
      reverse_proxy @bloom localhost:8096
      respond 404
  }
  ```

  Check it from outside with `https://bloom.example.com/Bloom/Peer/Info`: it should show your server's name and
  fingerprint.
- **Behind CGNAT** (no public IPv4), the simplest option is a small VPS that forwards traffic to your server over
  a VPN such as WireGuard or Tailscale. Tailscale Funnel works but is limited in bandwidth. Avoid Cloudflare
  Tunnel: its terms restrict video streaming.
- **On a Tailscale network only**, servers sync fine, but your friends' players outside the tailnet can't reach
  your server directly. Jellyfin's web client then falls back to streaming through their own server; other apps
  may fail to play.
- **Keep *Allow remote connections to this server*** enabled in *Dashboard → Networking*.
- **Keep the clock right** (NTP): signed requests more than 10 minutes off are refused.
- **If your server sleeps when idle** (a proxy such as nginx-hibernator or Sablier stops Jellyfin and starts it
  again on the next request), tick *My server sleeps when nobody uses it* in *Bloom → This server*. Your friends'
  servers then never wake it on their own: they sync with it each time it starts, and only wake it to play one of
  your movies, waiting for it to answer instead of failing.

**Bandwidth.** When you watch a friend's movie, their upload speed is what counts: roughly 5–15 Mbit/s for a
typical 1080p file, 25–80 Mbit/s for 4K. If your device can't play the format, **your** server transcodes.

## Good to know

- Bloom speaks English and French. Its settings page follows the language you use Jellyfin in; what it writes on
  the server (scheduled task, tags, sync errors) follows the server's language.
- Movies and shows only, for now (no music or books). Folder rips (DVD/Blu-ray structure) aren't shared.
- Shared items are **never re-shared**: if Bob is friends with Alice and Claire, Claire doesn't see Alice's movies.
- If a friend is offline, their items stay visible but don't play. Nothing is removed while syncing fails.
- Each server keeps its own watch history. If a friend renames or re-identifies a movie, Jellyfin may see it as
  new, and the history of that movie is lost.
- If a friend renames their server, the badge and the tag follow at the next sync, but the version picker keeps
  the name they had when their items were first imported: renaming the files would make Jellyfin see every item
  as new. A name you choose for them (the pencil in *My friends*) does rename their files, once.
- **Infuse** shows the badge in *Direct* mode only: in *Library* mode it uses its own posters.
- **Counts.** Jellyfin's dashboard adds up your items and every copy from your friends: a movie you both have in
  two qualities counts twice, and so does a show you both have. Bloom's *My friends* tab shows what is yours, what
  comes from each friend, and what only they have. In a movie or show library, open *Filter → Server* and choose
  **This server** or one or more friends (in other apps, *Filter → Tags* offers **Bloom · This server** and each
  friend's tag).
- **Jellyseerr** (Seerr) shows your friends' movies and episodes as available, so nobody requests them again.
  Bloom tells Jellyfin the resolution, codec and HDR of their copies at sync, without waiting for a first
  playback. If a friend goes to a separate library, enable it in Jellyseerr's Jellyfin settings.
- **A friend only some users see.** Bloom adds the friend's tag (*Shared by Alice*) to the tags that the other
  users' parental control blocks (*Dashboard → Users*), and Jellyfin hides the friend's items from them everywhere.
  Change it in Bloom: Bloom puts its tags back at the next sync. Jellyseerr, Radarr and Sonarr still count that
  friend's items as available.
- Bloom writes friends' items to `<Jellyfin data>/bloom/media` (configurable). Don't edit them by hand. Changing
  that folder removes friends' items and imports them again in the new one: their watch history starts over.
- Keys and secrets are in `<Jellyfin data>/bloom/`, readable by Jellyfin only. Keep that folder in your
  backups: losing `identity.key` means a new identity, and your friends would have to invite you again.
