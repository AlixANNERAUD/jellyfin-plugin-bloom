<p align="center">
  <img src="assets/logo.svg" width="140" alt="Bloom logo: three jellyfish">
</p>

<h1 align="center">Bloom</h1>

<p align="center">
  <b>Share your Jellyfin libraries with your friends' Jellyfin servers.</b><br>
  Their movies and shows appear in your libraries, next to yours, and play straight from their server.
</p>

<p align="center">
  <a href="https://github.com/qberal/jellyfin-plugin-bloom/releases/latest"><img src="https://img.shields.io/github/v/release/qberal/jellyfin-plugin-bloom?color=00A4DC" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/Jellyfin-12.4-AA5CC3?logo=jellyfin&logoColor=white" alt="Jellyfin 12.4">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/qberal/jellyfin-plugin-bloom" alt="License: GPL-3.0"></a>
</p>

<p align="center">
  English · <a href="README.fr.md">Français</a>
</p>

<p align="center">
  <img src="docs/images/library.jpg" alt="Bob's movie library: his own movies, and movies from his friends Alice and Carol with a badge naming them">
</p>

<p align="center"><sub>Bob's movies, with those of his friends Alice and Carol. They both have <i>Spring</i>: it shows once, with a
version for each and both names on its badge. Bob has <i>Tears of Steel</i> in 1080p and Alice has it in 4K: it
shows once, with 2 versions.</sub></p>

> In English, a group of jellyfish is called a *bloom*.

## What it does

- **Add a friend with a link.** Send it on Signal or WhatsApp, or let them scan its QR code. Your friend opens it,
  enters the address of their Jellyfin and picks what they share back.
- **Their movies and shows land in your libraries**, with posters, summaries, subtitles and a badge with their
  name. In every Jellyfin app: web, TV, phone, Infuse…
- **They play from your friend's server.** Nothing is copied.
- **No duplicates.** A movie that several of you have shows once, with a version for each copy.
- **You choose** what each friend gets, and who on your server sees what they share.
- **Radarr, Sonarr and Jellyseerr know what your friends have**, so it isn't downloaded twice.
- **No account, no central server.** Each server has its own key and signs every request. Remove a friend and
  their items leave your server, yours leave theirs.

<table>
  <tr>
    <td width="50%"><img src="docs/images/movie.jpg" alt="Big Buck Bunny, a movie from Alice's server, in Bob's library"></td>
    <td width="50%"><img src="docs/images/versions.jpg" alt="Spring, which Alice and Carol both have, with the version picker on 'Alice 4K' and the badge 'Alice · Carol'"></td>
  </tr>
  <tr>
    <td><sub>A friend's movie looks like any other, and plays from their server.</sub></td>
    <td><sub>Alice's 4K copy of <i>Spring</i> plays by default. Carol's is one choice away.</sub></td>
  </tr>
</table>

## Install

Bloom needs **Jellyfin 12.4** or later, on your server and on each friend's.

1. In **Dashboard → Plugins → Manage Repositories**, add a repository named `Bloom` with this URL:

   ```
   https://github.com/qberal/jellyfin-plugin-bloom/releases/latest/download/manifest.json
   ```

2. Install **Bloom** from the catalog (category *General*), then restart Jellyfin.

To install it by hand, see the [guide](docs/guide.md#install-by-hand).

## Add a friend

1. In *Dashboard → Bloom → This server*, enter your server's **public URL**. Your friends' servers must be able to
   reach it: see [Networking](docs/guide.md#networking).
2. In **Add a friend**, tick what you share and create an invite. Send them its link: it works once, for 7 days.
3. Your friend opens it, enters the address of their Jellyfin, ticks what they share back and accepts. Both
   servers sync right away.

Your friends are then in **My friends**, one row each. Unfold a row to change what you share, where their
libraries go and who sees them, or to rename, pause or remove that friend.

<table>
  <tr>
    <td width="33%"><img src="docs/images/invite.png" alt="The page an invite link opens: Bob invites you to share your libraries, what he shares, and a field for the address of your Jellyfin"></td>
    <td width="67%"><img src="docs/images/friends.png" alt="My friends on Bloom's settings page: Alice's row unfolded, with what Bob shares, what Alice shares and where it goes, and who sees it, then Carol's row"></td>
  </tr>
  <tr>
    <td><sub>What your friend sees when they open the link.</sub></td>
    <td><sub><i>My friends</i>, with Alice's settings unfolded.</sub></td>
  </tr>
</table>

## Learn more

- [Guide](docs/guide.md): everything Bloom does, the settings page, Radarr and Sonarr, networking, good to know.
- [How it works](docs/how-it-works.md): invites, sync, playback, the protocol between servers, development.
- [Changelog](CHANGELOG.md)

## Credits

The screenshots use the open movies of the [Blender Foundation](https://studio.blender.org/films/) (CC BY), with
metadata and posters from [TMDB](https://www.themoviedb.org). Bloom isn't affiliated with the Jellyfin project.
Badges use the [Inter](https://rsms.me/inter/) typeface by Rasmus Andersson, under the SIL Open Font License (see
`src/Jellyfin.Plugin.Bloom/Resources/Inter-OFL.txt`).

Bloom is free software, under the [GNU GPL v3](LICENSE).
