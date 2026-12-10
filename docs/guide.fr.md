# Guide de Bloom

[English](guide.md) · Français · [Retour au README](../README.fr.md)

- [Ce que fait Bloom](#ce-que-fait-bloom)
- [Installation à la main](#installation-à-la-main)
- [La page de réglages](#la-page-de-réglages)
- [Radarr et Sonarr](#radarr-et-sonarr)
- [Réseau](#réseau)
- [Bon à savoir](#bon-à-savoir)

Pour les invitations, la synchronisation, la lecture et le protocole entre serveurs, voir
[Comment ça marche](how-it-works.fr.md).

## Ce que fait Bloom

Chacun garde son serveur, ses fichiers et ses comptes. On s'ajoute en amis en échangeant une invitation, et on
choisit ce qu'on partage. Ensuite :

- **Leurs films et séries sont dans vos bibliothèques.** Avec affiches, résumés, acteurs et sous-titres, mélangés
  aux vôtres ou dans une bibliothèque à part, au choix. Les bibliothèques sont associées par type : leurs « Movies »
  arrivent dans vos « Films », ou dans une de vos bibliothèques mixtes si vous la choisissez. Si un ami partage une
  bibliothèque mixte, ses films et ses séries sont proposés comme deux imports distincts. Vos utilisateurs n'ont
  rien à régler.
- **La lecture vient du serveur de votre ami.** Rien n'est copié : Bloom n'écrit que de petits fichiers `.strm`,
  `.nfo` et des images. Les lecteurs lisent directement chez votre ami, ou via votre serveur quand il faut transcoder.
- **Ça marche dans toutes les applis Jellyfin** : web, Android TV, iOS, Swiftfin, Findroid, Infuse… Un film d'ami
  est un élément Jellyfin ordinaire. *Télécharger* renvoie aussi la vraie vidéo.
- **Aperçus de navigation (trickplay)** : si le Jellyfin de votre ami a déjà généré ces aperçus et que les deux
  serveurs prennent en charge leur partage, Bloom récupère les planches à la demande, sans réencoder la vidéo.
- **On sait d'où vient quoi.** Un badge au nom de votre ami est dessiné sur ses affiches et ses images d'épisodes,
  donc il se voit dans toutes les applis. Choisissez son style : verre teinté de la couleur de l'ami, ruban en coin,
  onglet, couleur de l'affiche, marque discrète… Vous pouvez aussi renommer un ami chez vous. Chaque élément porte
  aussi un tag (`Fédération : Alice`) pour filtrer.
- **Intros.** Mettez une courte vidéo comme intro de votre serveur : le Jellyfin de vos amis la passe avant chacun
  de vos films, comme le logo d'une plateforme, dans les applis qui gèrent le mode cinéma (web, ordinateur,
  Android). Pas quand on reprend un film en cours. Pour la passer aussi avant vos propres films et
  épisodes, cochez *Passer l'intro de mon serveur avant mes films et épisodes* dans *Bloom → Bibliothèques*. C'est
  désactivé par défaut. Jellyfin demande l'intro d'un film, pas de la version choisie : votre intro passe aussi
  quand vous choisissez la version d'un ami pour l'un de vos films.
- **Pas de doublons.** Si vous avez déjà exactement le même fichier, il n'est pas importé. Si vous avez le film ou
  l'épisode dans une autre qualité, la copie de votre ami devient une **version** dans le sélecteur de version de
  Jellyfin (« Alice 4K »), et la vôtre reste celle lue par défaut. Quand plusieurs amis ont un film ou un épisode
  que vous n'avez pas, il n'apparaît qu'une fois, avec une version par ami (la meilleure est lue par défaut), et
  son badge les nomme tous (« Alice · Carol »). Dans une série, seuls les épisodes qui vous manquent sont ajoutés.
- **Tout reste à jour.** Quand un ami ajoute quelque chose, son serveur prévient le vôtre, qui se met à jour dans
  les minutes qui suivent. Une synchronisation complète passe aussi toutes les 6 heures.
- **Radarr, Sonarr et Jellyseerr savent ce qu'ont vos amis** (facultatif) : ils ne le téléchargent pas une deuxième
  fois. Voir [Radarr et Sonarr](#radarr-et-sonarr).
- **Vous choisissez qui les voit.** Les films et séries d'un ami sont pour tous les utilisateurs de votre serveur,
  ou seulement pour ceux que vous cochez. Les autres ne les voient nulle part, ni ses copies dans le choix de la
  version, et les utilisateurs que vous créez ensuite non plus.
- **C'est privé et révocable.** Chaque serveur a sa propre clé, les invitations se vérifient par une empreinte, et
  chaque requête entre serveurs est signée. Vous choisissez ce que voit chaque ami. Retirer un ami supprime ses
  éléments de chez vous et les vôtres de chez lui, et ses liens de lecture ne marchent plus.

## Installation à la main

Le [README](../README.fr.md#installation) explique comment installer Bloom depuis le catalogue de plugins. Pour
l'installer à la main, téléchargez `bloom_x.y.z.0.zip` depuis la
[dernière version](https://github.com/qberal/jellyfin-plugin-bloom/releases/latest), décompressez-le dans un nouveau
dossier `Bloom` du dossier des plugins de Jellyfin, puis redémarrez Jellyfin :

| Installation de Jellyfin | Dossier des plugins |
| --- | --- |
| Docker (image officielle) | `/config/plugins/` |
| Paquet Linux | `/var/lib/jellyfin/plugins/` |
| Windows | `%LOCALAPPDATA%\jellyfin\plugins\` |

## La page de réglages

La page de réglages de Bloom (*Tableau de bord → Bloom*) a cinq onglets : **Mes amis**, **Ajouter un ami**,
**Ce serveur**, **Bibliothèques** et **Radarr et Sonarr**.

1. **Ce serveur.** Indiquez l'**URL publique** de votre serveur (par exemple `https://jellyfin.exemple.fr`, voir
   [Réseau](#réseau)) et le nom que verront vos amis.
2. **Ajouter un ami.** Cochez ce que vous lui partagez, créez l'invitation et envoyez-lui le **lien** par un canal
   de confiance (Signal, WhatsApp…), ou faites-lui scanner son QR code. Une invitation ne sert qu'une fois et expire
   au bout de 7 jours.
3. **Votre ami vous rejoint.** Le lien ouvre une page de votre serveur qui lui dit qui l'invite et ce que vous
   partagez. Il indique l'adresse de son Jellyfin et arrive sur sa page Bloom, l'invitation déjà remplie (il peut
   aussi y coller le lien). Il vérifie l'invitation, coche ce qu'il vous partage en retour, puis accepte. Les deux
   serveurs se synchronisent aussitôt. Si son Bloom est antérieur à la 0.4, la page lui donne la même invitation
   sous forme de code `bloom1:` à coller (vous l'avez aussi sous le lien).
4. **Mes amis.** Chaque ami est une ligne : ce que vous lui partagez, ce qu'il vous partage, et la dernière
   synchronisation. Cliquez dessus pour déplier ses réglages :
   - **Nom** : le crayon renomme l'ami sur votre serveur.
   - **Je partage** : ce que vous lui partagez. Modifiable à tout moment.
   - **Alice partage** : où va chacune de ses bibliothèques. **Ajouter à « Films »** (par défaut : mélangée aux
     vôtres), **Bibliothèque séparée** (une bibliothèque au nom de la sienne est créée, par exemple
     « Movies (Alice) ») ou **Ne pas importer**.
   - **Vu par** : tous les utilisateurs de votre serveur (par défaut), ou seulement ceux que vous cochez.

   En dessous : **Synchroniser**, **Mettre en pause** (dans les deux sens) et **Retirer**, avec la date à laquelle
   vous êtes devenus amis et son empreinte.

**Bibliothèques** règle comment ses éléments arrivent chez vous (ce que vous avez déjà, versions, badges, intros).
La synchronisation se règle dans *Tableau de bord → Tâches planifiées → Bloom*.

## Radarr et Sonarr

**Jellyseerr** (Seerr) n'a besoin de rien : il lit Jellyfin, donc il affiche déjà les films et épisodes de vos amis
comme disponibles. **Radarr et Sonarr** ne connaissent que leur disque. Bloom peut les prévenir : indiquez leur
adresse et leur clé d'API dans *Bloom → Radarr et Sonarr* (Radarr 4 et Sonarr 4 ou plus récents).

- **Ce qu'un ami a déjà n'est pas téléchargé une deuxième fois.** Un film que Radarr cherche, ou un épisode que
  Sonarr cherche, passe en non surveillé avec le tag `bloom` quand un ami l'a. Par défaut, seulement si sa copie
  suffit à votre profil de qualité : si votre profil veut de la 4K et que votre ami a du 1080p, Radarr continue de
  chercher. Vous pouvez aussi choisir de ne jamais télécharger ce qu'un ami a, ou de le télécharger quand même.
- **Ajouter les films et séries de mes amis** (désactivé par défaut) : ils arrivent dans Radarr et Sonarr non
  surveillés, avec le tag `bloom`, dans le dossier racine et le profil de qualité que vous utilisez le plus. Qui y
  ajoute un film voit alors qu'il y est déjà, et les listes d'import ne le rajoutent pas. Pratique sans Jellyseerr.
- **Bloom défait tout ça** quand plus aucun ami n'a l'élément depuis 12 heures : de nouveau surveillé et recherché,
  ou retiré si c'est Bloom qui l'avait ajouté. Les 12 heures évitent des téléchargements quand les éléments d'un ami
  disparaissent un moment (dossier déplacé, ami en pause).
- **Vous gardez la main.** Surveillez un élément vous-même et Bloom n'y touche plus. Supprimez un élément que Bloom
  a ajouté, il ne revient pas.
- Vider l'adresse de Radarr ou de Sonarr le débranche, après avoir défait tout ce que Bloom y avait changé.

La copie d'un ami compte par sa résolution (4K, 1080p, 720p, SD), comparée au seuil (*cutoff*) de votre profil, ou à
la plus petite qualité qu'il accepte quand il ne met pas à niveau. Quand plusieurs amis ont le même film ou la même
série, ça compte une fois : la meilleure copie, et tous les épisodes que l'un d'eux a.

## Réseau

Les serveurs de vos amis, et leurs lecteurs, doivent pouvoir joindre votre serveur, et vous le leur.

- **Utilisez HTTPS.** Placez Jellyfin derrière un reverse proxy comme [Caddy](https://caddyserver.com), Nginx ou
  Traefik. Un navigateur sur une page HTTPS refuse de lire un flux HTTP.

  ```caddy
  jellyfin.exemple.fr {
      reverse_proxy localhost:8096
  }
  ```

- **Pas besoin d'exposer tout Jellyfin.** Les serveurs de vos amis n'appellent que `/Bloom/Peer/…`, et vos amis
  ouvrent `/Bloom/Join/…` (la page d'un lien d'invitation) : vous pouvez publier ces chemins seuls, sur leur propre
  domaine, et utiliser ce domaine comme URL publique :

  ```caddy
  bloom.exemple.fr {
      @bloom path /Bloom/Peer/* /Bloom/Join/*
      reverse_proxy @bloom localhost:8096
      respond 404
  }
  ```

  Vérifiez depuis l'extérieur avec `https://bloom.exemple.fr/Bloom/Peer/Info` : la page doit afficher le nom et
  l'empreinte de votre serveur.
- **Derrière un CGNAT** (pas d'IPv4 publique), le plus simple est un petit VPS qui renvoie le trafic vers votre
  serveur par un VPN comme WireGuard ou Tailscale. Tailscale Funnel marche mais limite le débit. Évitez Cloudflare
  Tunnel : ses conditions restreignent la diffusion de vidéo.
- **Sur un réseau Tailscale seulement**, les serveurs se synchronisent bien, mais les lecteurs de vos amis hors du
  tailnet ne peuvent pas joindre votre serveur directement. Le client web de Jellyfin passe alors par leur propre
  serveur ; d'autres applis peuvent ne pas réussir à lire.
- **Gardez *Autoriser les connexions distantes à ce serveur*** activé dans *Tableau de bord → Réseau*.
- **Gardez l'heure juste** (NTP) : les requêtes signées avec plus de 10 minutes d'écart sont refusées.
- **Si votre serveur se met en veille** (un proxy comme nginx-hibernator ou Sablier arrête Jellyfin quand il ne
  sert pas et le relance à la requête suivante), cochez *Mon serveur se met en veille quand personne ne l'utilise*
  dans *Bloom → Ce serveur*. Les serveurs de vos amis ne le réveillent alors plus d'eux-mêmes : ils se
  synchronisent avec lui à chacun de ses démarrages, et ne le réveillent que pour lire un de vos films, en
  attendant qu'il réponde au lieu d'échouer.

**Bande passante.** Quand vous regardez un film d'un ami, c'est son débit montant qui compte : environ 5 à
15 Mbit/s pour un fichier 1080p courant, 25 à 80 Mbit/s pour de la 4K. Si votre appareil ne lit pas le format,
c'est **votre** serveur qui transcode.

## Bon à savoir

- Bloom parle français et anglais. Sa page de réglages suit la langue dans laquelle vous utilisez Jellyfin ; ce
  qu'il écrit sur le serveur (tâche planifiée, tags, erreurs de synchronisation) suit la langue du serveur.
- Films et séries uniquement pour l'instant (pas de musique ni de livres). Les rips en dossier (structure DVD ou
  Blu-ray) ne sont pas partagés.
- Ce qui est partagé n'est **jamais repartagé** : si Bob est ami avec Alice et Claire, Claire ne voit pas les
  films d'Alice.
- Si un ami est hors ligne, ses éléments restent visibles mais ne se lisent pas. Rien n'est supprimé tant que la
  synchronisation échoue.
- Chaque serveur garde son propre historique de lecture. Si un ami renomme ou ré-identifie un film, Jellyfin peut le
  traiter comme un nouveau film, et l'historique de ce film est perdu.
- Si un ami renomme son serveur, le badge et le tag suivent à la synchronisation suivante, mais le sélecteur de
  version garde le nom qu'il avait au premier import de ses éléments : renommer les fichiers ferait voir chaque
  élément comme nouveau à Jellyfin. Un nom que vous lui choisissez (le crayon dans *Mes amis*) renomme bien ses
  fichiers, une fois.
- **Infuse** n'affiche le badge qu'en mode *Direct* : en mode *Bibliothèque*, il utilise ses propres affiches.
- **Les compteurs.** Le tableau de bord de Jellyfin additionne vos éléments et chaque copie de vos amis : un film que
  vous avez tous les deux dans deux qualités compte deux fois, une série que vous avez tous les deux aussi. L'onglet
  *Mes amis* de Bloom montre ce qui est à vous, ce qui vient de chaque ami, et ce que vous n'avez pas. Pour ne voir
  que vos propres films ou séries dans une bibliothèque, ouvrez *Filtres → Serveur* et cochez **Ce serveur** ou les
  amis souhaités (dans les autres applications, *Filtres → Tags* propose **Bloom · Ce serveur** et le tag de chaque
  ami).
- **Jellyseerr** (Seerr) affiche les films et épisodes de vos amis comme disponibles : personne ne les redemande.
  Bloom donne à Jellyfin la résolution, le codec et le HDR de leurs copies dès la synchro, sans attendre une
  première lecture. Si un ami arrive dans une bibliothèque séparée, cochez-la dans les réglages Jellyfin de
  Jellyseerr.
- **Un ami que seuls certains utilisateurs voient.** Bloom ajoute le tag de l'ami (*Fédération : Alice*) aux tags
  que bloque le contrôle parental des autres utilisateurs (*Tableau de bord → Utilisateurs*), et Jellyfin leur cache
  ses éléments partout. Changez-le dans Bloom : Bloom remet ses tags à la synchronisation suivante. Jellyseerr,
  Radarr et Sonarr comptent quand même les éléments de cet ami comme disponibles.
- Bloom écrit les éléments de vos amis dans `<données Jellyfin>/bloom/media` (modifiable). Ne les éditez pas à la
  main. Changer ce dossier retire les éléments de vos amis puis les importe de nouveau dans le nouveau dossier : leur
  historique de lecture repart de zéro.
- Les clés et secrets sont dans `<données Jellyfin>/bloom/`, lisibles par Jellyfin seulement. Gardez ce dossier dans
  vos sauvegardes : perdre `identity.key` revient à changer d'identité, et vos amis devraient vous ré-inviter.
