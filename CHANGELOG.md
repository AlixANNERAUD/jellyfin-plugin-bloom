# Changelog

## 0.4.6

- In French, the *Vu par* menu of a friend is no longer cut ("Tous les utilisateurs de ce s…"), and the *Dernière
  synchro* heading of the friends list fits on one line.

## 0.4.5

- Choose who sees a friend's movies and shows on your server: everyone (as before), or only the users you tick,
  under *Seen by* in *My friends*. The others don't see them anywhere, nor the friend's copies in the version
  picker, and neither do users created later: Bloom blocks the friend's tag in their parental control. (#38)
- *My friends* is now a list with one row per friend: what you share, what they share and the last sync. Click a
  row to unfold its settings. You rename a friend with the pencil next to their name, *Save* only appears once
  something changed, and *Pause* applies at once.
- The *This server* and *Libraries* tabs use the full width of the page like the others.
- The friend preview in *Add a friend* says "Alice shares with you:" again.

## 0.4.4

- In a *Mixed Movies and Shows* library, a movie or episode that several friends have, or that you have too, shows
  once with a version for each copy, as in movie and show libraries. It used to show up once per copy.
- When several friends have a movie or episode you don't, its badge names them all ("Alice · Carol", or "Alice +2"
  when they don't fit), the one whose copy plays by default first. It used to name only that friend.

## 0.4.3

- A friend's movies or shows can go into one of your *Mixed Movies and Shows* libraries: it is offered next to
  your movie or show libraries in *My friends*. Bloom never deletes a mixed library, even when you take its last
  friend's folder out of it, and still finds it if you rename it.

## 0.4.2

- Friend poster badges now show reliably even when the friend's catalog had no poster:
  - Posters that Jellyfin fetches or extracts itself (TMDB, Screen Grabber, metadata refresh, lazy remote images)
    now receive the friend badge automatically.
  - Movies and shows with no poster at all get a badged placeholder card instead of Jellyfin's unbadged
    clapperboard, and the placeholder is removed if badges are turned off or real artwork arrives later. Seasons
    and episodes keep showing their show's poster.
  - Wide poster images (such as 16:9 or panoramic stills shown in Jellyfin's 2:3 cards) place the badge inside
    the centered 2:3 crop so it isn't cut off on the left, and EXIF-rotated posters are normalized upright before
    drawing.

## 0.4.1

- In a movie or show library of Jellyfin's web client, *Filter* has a **Server** category: tick *This server* or
  one or more friends to see only their movies and shows. Bloom adds it with a small script loaded with the web
  client's page. In other apps, *Filter → Tags* offers *Bloom · This server* and each friend's tag, and Bloom's
  own tags no longer clutter the web client's *Tags* list.

## 0.4.0

- Invite a friend with a **link** instead of a long code: `https://your-server/Bloom/Join/…`, with a QR code and,
  on a phone, a *Share* button. The link opens a page on your server, styled like Jellyfin's login page, that tells
  your friend who invites them and what you share, asks for the address of their Jellyfin, then opens their Bloom
  page with the invite filled in.
  If Bloom isn't installed there yet, the page explains how to install it. They can also paste the link in *Add a
  friend*, which now shows what you share before they accept.
- `bloom1:` codes still work: a friend whose Bloom is older than 0.4 gets the same invite as a code, on the
  link's page or under the link on your side.
- If you publish only `/Bloom/Peer/` (see *Networking*), also publish `/Bloom/Join/`: that's the page of a link.
  Without it, a link still works when pasted in Bloom, but not when opened.
- **Trickplay previews**: when you scrub through a friend's movie or episode, you see the thumbnails their Jellyfin
  has generated, as on your own videos. Your server fetches each preview sheet from theirs when it's needed and
  keeps it in memory for a few minutes; nothing is copied to disk or re-encoded. Both servers need Bloom 0.4, and
  previews show up at the next sync.

## 0.3.3

- You can share a *Mixed movies and shows* library. Your friends see it as two libraries, its movies and its
  shows, which land in their movie and show libraries like any other. Only its movies and shows are shared, not
  the rest of what it holds. Friends on an older Bloom can import it too.

## 0.3.2

- Sonarr: friends' shows that Bloom adds no longer monitor their future seasons (Sonarr's default). Nothing was
  downloaded, since the show itself is unmonitored, but Sonarr showed new seasons as monitored. Shows added by
  0.3.0 and 0.3.1 are corrected at the next pass.

## 0.3.1

- The settings page has tabs: *My friends*, *Add a friend*, *This server*, *Libraries* and *Radarr and Sonarr*.
  It opens on the tab you used last (on *Add a friend* while you have no friend yet), and the *My friends* tab
  shows how many friends you have, in red when one of them has a problem.
- Radarr and Sonarr: when several friends (or several of a friend's libraries) have the same movie or show, it
  counts once, with the best copy and every episode any of them has, even when their servers know it by
  different ids (TMDB, IMDb, TVDB).
- The *My friends* tab shows what is in your libraries: what is yours, what comes from each friend, and what only
  they have. Jellyfin's dashboard adds it all up, and counts a friend's other version of one of your movies as one
  more movie. Each friend's card also gives the tag to filter their items with in Jellyfin.

## 0.3.0

- Jellyfin knows the resolution and HDR of a friend's movie or episode as soon as it is imported, not only
  after someone played it (and its codec, once the friend runs this version too). Apps show them, the 4K/HD
  filters work, and Jellyseerr (Seerr) sees friends' movies as available, so nobody requests them again.
- Radarr and Sonarr (optional, *Bloom → Radarr and Sonarr*): what a friend already has isn't downloaded a second
  time, unless your quality profile wants better than their copy (or never, or always: you choose). Friends'
  movies and shows can also be added, unmonitored, so Radarr and Sonarr show them as already there. Bloom undoes
  all of it once your friends no longer have them, and never touches what you monitored yourself.

## 0.2.3

- Choose how friends' badges look (*Bloom → This server → Badge on friends' posters*): tinted glass in the
  friend's colour (new default), clear glass, colour label, corner ribbon, Netflix-style bottom tab, the poster's
  own colour, a blurred Apple TV-style bottom, a discreet Bloom mark, or the classic pill. Each friend keeps the
  same colour. Badges now use the Inter typeface, shipped with Bloom. Changing the style redraws their posters.
- Intros: set a short video as your server's intro. Your friends get it at sync, and their Jellyfin plays it
  before each of your movies (apps with cinema mode, when starting from the beginning). Each server can turn
  its friends' intros off.
- Choose the name a friend is shown under on your server (*Name shown here*), for the badge, the tag and the
  version picker.
- A friend renaming their server no longer renames every file imported from them (#12).
- What you own is indexed once per sync run instead of once per friend (#13).

## 0.2.2

Fixes from a review of the code.

- Security: requests between servers are checked more strictly before anything is stored (sender id, absurd
  timestamps, invites without a token), and the memory used against replayed requests is capped.
- Security: Bloom no longer follows redirects, and only follows a friend to a new address once that address
  answers with the friend's identity. A friend's server can no longer send your server's requests elsewhere.
- Security: playback links now expire after 30 to 60 days (friends get fresh ones at each sync), and pairing
  again with a friend revokes the old ones.
- A friend's server can no longer exhaust your server's memory with a huge poster or answer.
- Renaming the library a friend's items are merged into no longer removes them: Bloom follows the new name.
  A library that was deleted no longer stops the friend's other libraries from syncing.
- Changing the folder for friends' media now moves their items instead of importing them twice.
- Tags on friends' items are always in the server's language, even when a sync is started from the settings
  page in another language.
- Emoji in titles and summaries are kept.
- The settings page no longer throws away unsaved changes to a friend while a sync runs.
- Unusual error answers from a friend's server no longer break removing that friend.
- The release workflow can no longer drop earlier versions from the plugin repository.

## 0.2.1

- Servers that sleep when idle are supported: a proxy such as nginx-hibernator or Sablier stops Jellyfin and
  starts it again on the next request. Tick *My server sleeps when nobody uses it* in *Bloom → This server*:
  friends no longer wake your server on their own, sync with it whenever it starts, and only wake it to play one
  of your movies.
- Playing a friend's movie while their server is starting now waits for it instead of failing, and so do
  downloads (used by Infuse to play).
- Syncs no longer fail when a friend's server is starting: Bloom tries again for up to 2 minutes when it answers
  502, 503 or 504. Jellyfin itself answers 503 while it starts.
- When Jellyfin starts, Bloom tells its friends and syncs with them.

## 0.2.0

- Bloom is now in English as well as French. The settings page follows the language you use Jellyfin in;
  the scheduled task, tags and sync errors follow the server's language.
- Errors sent by a friend's server are shown in your own language.
- Dates on the settings page follow Jellyfin's language too.

## 0.1.0

First release.

- Friends' servers are added by exchanging invites (ECDSA keys, fingerprint check, signed requests).
- Their movies and shows appear in your own libraries, or in a separate one, matched by library type,
  with posters, summaries, cast and subtitles. They play straight from the friend's server.
- The friend's name is drawn as a small badge on their posters and episode images.
- What you already have is not imported again. When you have it in another quality, theirs becomes a
  version you can pick ("Alice 4K"), and yours stays the default.
- Missing episodes are added to your own series.
- Friends are told when your library changes and update within minutes; a full sync runs every 6 hours.
- "Download" in Jellyfin apps returns the friend's video.
