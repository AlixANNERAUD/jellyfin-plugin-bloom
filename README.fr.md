<p align="center">
  <img src="assets/logo.svg" width="140" alt="Logo de Bloom : trois méduses">
</p>

<h1 align="center">Bloom</h1>

<p align="center">
  <b>Partagez vos bibliothèques Jellyfin avec les serveurs Jellyfin de vos amis.</b><br>
  Leurs films et séries apparaissent dans vos bibliothèques, à côté des vôtres, et sont lus directement depuis leur serveur.
</p>

<p align="center">
  <a href="https://github.com/qberal/jellyfin-plugin-bloom/releases/latest"><img src="https://img.shields.io/github/v/release/qberal/jellyfin-plugin-bloom?color=00A4DC" alt="Dernière version"></a>
  <img src="https://img.shields.io/badge/Jellyfin-12.4-AA5CC3?logo=jellyfin&logoColor=white" alt="Jellyfin 12.4">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/qberal/jellyfin-plugin-bloom" alt="Licence : GPL-3.0"></a>
</p>

<p align="center">
  <a href="README.md">English</a> · Français
</p>

<p align="center">
  <img src="docs/images/library.jpg" alt="La bibliothèque de films de Bob : ses films, et ceux de ses amies Alice et Carol avec un badge à leur nom">
</p>

<p align="center"><sub>Les films de Bob, avec ceux de ses amies Alice et Carol. Elles ont toutes les deux <i>Spring</i> : il
n'apparaît qu'une fois, avec une version pour chacune et leurs deux noms sur le badge. Bob a <i>Tears of Steel</i> en
1080p et Alice en 4K : il n'apparaît qu'une fois, avec 2 versions.</sub></p>

> En anglais, un groupe de méduses s'appelle un *bloom*.

## Ce que ça fait

- **On ajoute un ami avec un lien.** Envoyez-le par Signal ou WhatsApp, ou faites scanner son QR code. Votre ami
  l'ouvre, indique l'adresse de son Jellyfin et choisit ce qu'il vous partage en retour.
- **Leurs films et séries arrivent dans vos bibliothèques**, avec affiches, résumés, sous-titres et un badge à leur
  nom. Dans toutes les applis Jellyfin : web, TV, téléphone, Infuse…
- **Ils se lisent depuis le serveur de votre ami.** Rien n'est copié.
- **Pas de doublons.** Un film que plusieurs d'entre vous ont n'apparaît qu'une fois, avec une version par copie.
- **Vous choisissez** ce que reçoit chaque ami, et qui sur votre serveur voit ce qu'il partage.
- **Radarr, Sonarr et Jellyseerr savent ce qu'ont vos amis** : rien n'est téléchargé deux fois.
- **Pas de compte, pas de serveur central.** Chaque serveur a sa propre clé et signe chaque requête. Retirez un ami
  et ses éléments quittent votre serveur, les vôtres quittent le sien.

<table>
  <tr>
    <td width="50%"><img src="docs/images/movie.jpg" alt="Big Buck Bunny, un film du serveur d'Alice, dans la bibliothèque de Bob"></td>
    <td width="50%"><img src="docs/images/versions.jpg" alt="Spring, qu'Alice et Carol ont toutes les deux, avec le choix de version sur « Alice 4K » et le badge « Alice · Carol »"></td>
  </tr>
  <tr>
    <td><sub>Un film d'ami ressemble à n'importe quel film, et se lit depuis son serveur.</sub></td>
    <td><sub>La copie 4K d'Alice de <i>Spring</i> est lue par défaut. Celle de Carol est à un choix près.</sub></td>
  </tr>
</table>

## Installation

Bloom demande **Jellyfin 12.4** ou plus récent, sur votre serveur et sur celui de chaque ami.

1. Dans **Tableau de bord → Extensions → Gérer les dépôts**, ajoutez un dépôt nommé `Bloom` avec cette URL :

   ```
   https://github.com/qberal/jellyfin-plugin-bloom/releases/latest/download/manifest.json
   ```

2. Installez **Bloom** depuis le catalogue (catégorie *Général*), puis redémarrez Jellyfin.

Pour l'installer à la main, voir le [guide](docs/guide.fr.md#installation-à-la-main).

## Ajouter un ami

1. Dans *Tableau de bord → Bloom → Ce serveur*, indiquez l'**URL publique** de votre serveur. Les serveurs de vos
   amis doivent pouvoir la joindre : voir [Réseau](docs/guide.fr.md#réseau).
2. Dans **Ajouter un ami**, cochez ce que vous partagez et créez une invitation. Envoyez-lui son lien : il ne sert
   qu'une fois, pendant 7 jours.
3. Votre ami l'ouvre, indique l'adresse de son Jellyfin, coche ce qu'il vous partage en retour et accepte. Les deux
   serveurs se synchronisent aussitôt.

Vos amis sont ensuite dans **Mes amis**, une ligne chacun. Dépliez une ligne pour changer ce que vous partagez, où
arrivent ses bibliothèques et qui les voit, ou pour renommer, mettre en pause ou retirer cet ami.

<table>
  <tr>
    <td width="33%"><img src="docs/images/invite-fr.png" alt="La page qu'ouvre un lien d'invitation : Bob vous invite à partager vos bibliothèques, ce qu'il partage, et un champ pour l'adresse de votre Jellyfin"></td>
    <td width="67%"><img src="docs/images/friends-fr.png" alt="Mes amis dans la page Bloom : la ligne d'Alice dépliée, avec ce que Bob partage, ce qu'Alice partage et où ça arrive, et qui le voit, puis la ligne de Carol"></td>
  </tr>
  <tr>
    <td><sub>Ce que voit votre ami quand il ouvre le lien.</sub></td>
    <td><sub><i>Mes amis</i>, avec les réglages d'Alice dépliés.</sub></td>
  </tr>
</table>

## Pour aller plus loin

- [Guide](docs/guide.fr.md) : tout ce que fait Bloom, la page de réglages, Radarr et Sonarr, le réseau, bon à savoir.
- [Comment ça marche](docs/how-it-works.fr.md) : invitations, synchronisation, lecture, protocole entre serveurs,
  développement.
- [Changements](CHANGELOG.md) (en anglais)

## Crédits

Les captures utilisent les films libres de la [Blender Foundation](https://studio.blender.org/films/) (CC BY), avec
les métadonnées et affiches de [TMDB](https://www.themoviedb.org). Bloom n'est pas affilié au projet Jellyfin. Les
badges utilisent la police [Inter](https://rsms.me/inter/) de Rasmus Andersson, sous SIL Open Font License (voir
`src/Jellyfin.Plugin.Bloom/Resources/Inter-OFL.txt`).

Bloom est un logiciel libre, sous licence [GNU GPL v3](LICENSE).
