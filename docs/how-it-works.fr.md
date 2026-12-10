# Comment marche Bloom

[English](how-it-works.md) · Français · [Retour au README](../README.fr.md)

- [Invitations, synchronisation et lecture](#invitations-synchronisation-et-lecture)
- [Protocole (v1)](#protocole-v1)
- [Développement](#développement)

## Invitations, synchronisation et lecture

```
        Serveur d'Alice                                         Serveur de Bob
 ┌──────────────────────────────┐  1. lien d'invitation   ┌──────────────────────────────┐
 │ clé ECDSA  (empreinte A1…)   │ ──── (Signal, etc.) ──▶ │ clé ECDSA  (empreinte C3…)   │
 │                              │ ◀── 2. demande signée ─ │                              │
 │                              │ ── 3. réponse signée ─▶ │                              │
 │  Films  (/media/films)       │                         │  Films  (/media/films)       │
 │                              │ ◀── 4. catalogue signé ─│   + films d'Alice (.strm)    │
 │  /Bloom/Peer/Stream ◀────────┼──── 5. lecture ─────────┼── lecteur de Bob / ffmpeg    │
 └──────────────────────────────┘                         └──────────────────────────────┘
```

1. Alice crée une **invitation**, valable 7 jours, et envoie son lien à Bob par un canal de confiance :
   `https://alice.exemple/Bloom/Join/` suivi de l'identifiant de son serveur (une empreinte de sa clé publique) et
   d'un jeton à usage unique.
2. Le serveur de Bob lit l'invitation sur celui d'Alice (`/Bloom/Peer/Invite/…`) : sa clé publique, dont
   l'empreinte doit correspondre à l'identifiant du lien, et ce qu'elle partage. Il affiche l'**empreinte** d'Alice
   (à comparer de vive voix si on le souhaite), puis envoie à Alice la propre URL de Bob et sa clé publique,
   **signées** avec sa clé, avec le jeton. Un code `bloom1:` contient la même invitation avec la clé entière, pour
   un Bloom antérieur à la 0.4.
3. Le serveur d'Alice vérifie le jeton, enregistre la clé de Bob et répond par un message **signé** avec sa clé, que
   le serveur de Bob vérifie avec la clé de l'invitation. Personne ne peut s'intercaler.
4. Chaque serveur récupère le **catalogue** de ce que l'autre lui partage (requêtes et réponses signées, horodatées,
   protégées contre le rejeu) et l'écrit dans un dossier : `Film (2010) [tmdbid-…]/Film (2010).strm`, plus `.nfo`,
   `poster.jpg` et sous-titres. Ce dossier est ajouté à votre bibliothèque, et Jellyfin l'indexe comme n'importe quel
   film.
5. Le `.strm` contient l'URL du flux chez l'ami avec un **jeton de lecture** (HMAC, valable pour ce film et pour
   votre serveur seulement, pendant 30 à 60 jours : chaque synchronisation en apporte de nouveaux). Selon
   l'appareil, le lecteur lit directement chez l'ami, ou votre serveur relaie et transcode.

Après chaque analyse de bibliothèque, Bloom regroupe les copies d'un même film ou épisode (reconnues par
identifiant TMDB, IMDb ou TVDB, puis comparées par taille de fichier) avec la fonction « versions » de Jellyfin.

## Protocole (v1)

| Point d'accès | Authentification | Rôle |
| --- | --- | --- |
| `GET /Bloom/Peer/Info` | aucune | identité publique (identifiant, nom, empreinte) |
| `GET /Bloom/Peer/Invite/{code}` | jeton d'invitation (dans le code) | clé et nom de qui invite, ce que partage l'invitation |
| `POST /Bloom/Peer/Pair` | signature + jeton d'invitation | échange des clés |
| `GET /Bloom/Join/{code}` | jeton d'invitation (dans le code) | la page qu'ouvre un lien d'invitation (HTML) |
| `POST /Bloom/Peer/Libraries` | signature | bibliothèques partagées avec l'appelant |
| `GET /Bloom/Peer/Catalog?library=&start=&limit=` | signature | une page du catalogue (avec les jetons de lecture) |
| `GET /Bloom/Peer/Image/{id}/{type}` | signature | affiche, fond, logo… |
| `GET /Bloom/Peer/Subtitle/{id}/{index}` | signature | sous-titres externes |
| `GET /Bloom/Peer/Trickplay/{id}/{width}/{index}.jpg` | signature | une planche d'aperçus déjà générée par Jellyfin pour la vidéo partagée |
| `GET /Bloom/Peer/Stream/{id}?p=&t=` | jeton HMAC | fichier original, avec HTTP Range |
| `POST /Bloom/Peer/Notify` | signature | « mon catalogue a changé », ou « je viens de démarrer » |
| `POST /Bloom/Peer/Wake` | aucune | ne fait rien : réveille un serveur en veille, avant une lecture |
| `POST /Bloom/Peer/Unpair` | signature | fin de l'amitié |

Les requêtes signées portent `X-Bloom-Sender`, `X-Bloom-Timestamp`, `X-Bloom-Nonce` et `X-Bloom-Signature`. La
signature ECDSA P-256 couvre la méthode, le chemin à partir de `/Bloom/Peer/` (pour qu'un préfixe de reverse proxy ne
la casse pas), la requête, le destinataire, l'expéditeur, l'horodatage, le nonce et le SHA-256 du corps. Les réponses
JSON sont signées par le destinataire et liées au nonce de la requête.

Bloom ne suit un ami vers une nouvelle adresse qu'une fois que cette adresse répond à `/Bloom/Peer/Info` avec
l'identifiant et la clé de l'ami, et ne suit jamais de redirection : le serveur d'un ami ne peut pas envoyer les
requêtes de votre serveur ailleurs, par exemple vers votre propre réseau.

## Développement

Il faut le SDK .NET 10, et Docker pour le test de bout en bout.

```bash
dotnet test Bloom.slnx                               # tests unitaires
./dev/e2e.sh                                         # deux vrais Jellyfin 12.4 deviennent amis : ~65 vérifications
DEMO=1 ./dev/e2e.sh                                  # idem, puis laisse tourner Alice (localhost:8101) et Bob (:8102), admin/admin
dotnet publish src/Jellyfin.Plugin.Bloom -c Release  # le plugin : Jellyfin.Plugin.Bloom.dll
```

Le test de bout en bout génère des médias de test, prépare les deux serveurs, échange les clés, synchronise dans les
deux sens et vérifie : bibliothèques aux noms différents, pas de doublons, versions, affiches avec leur badge,
sous-titres, lecture relayée et directe, avance rapide, téléchargements, refus des jetons et signatures falsifiés,
puis l'arrêt d'un partage et le retrait d'un ami.

```
src/Jellyfin.Plugin.Bloom/
  Crypto/         identité ECDSA, signatures, jetons de lecture, protection contre le rejeu
  Services/       appairage, catalogue (côté ami), synchro et écriture des .strm/.nfo (votre côté), bibliothèques, versions
  Api/            PeerController (entre serveurs, signé), AdminController (tableau de bord)
  Configuration/  la page du tableau de bord
tests/            tests unitaires
dev/              docker-compose à deux serveurs et test de bout en bout
```

Les versions sont construites par GitHub Actions : pousser un tag `vX.Y.Z` publie le zip et met à jour le manifeste
du catalogue. Les changements sont listés dans [CHANGELOG.md](../CHANGELOG.md).
