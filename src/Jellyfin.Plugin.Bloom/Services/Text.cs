using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using MediaBrowser.Controller.Configuration;

namespace Jellyfin.Plugin.Bloom.Services;

/// <summary>
/// The texts Bloom shows to people, in English and French.
/// Messages answering the settings page follow the page's language (it sends <see cref="LanguageHeader"/>);
/// everything else (scheduled task, tags, background sync errors) follows the server's display language, like
/// Jellyfin's own texts.
/// </summary>
public static class Text
{
    /// <summary>Header the settings page sends with its language.</summary>
    public const string LanguageHeader = "X-Bloom-Language";

    private static readonly AsyncLocal<string?> RequestLanguage = new();

    private static Func<string?> _serverLanguage = static () => null;

    /// <summary>Gets every text: key → (English, French). Placeholders are {0}, {1}…</summary>
    internal static IReadOnlyDictionary<string, (string En, string Fr)> All { get; } = new Dictionary<string, (string En, string Fr)>(StringComparer.Ordinal)
    {
        // Pairing.
        ["NotAnInvite"] = ("This is not a Bloom invite link or code.", "Ce n'est pas un lien ou un code d'invitation Bloom."),
        ["CorruptInvite"] = ("This invite code is corrupted.", "Code d'invitation corrompu."),
        ["IncompatibleInvite"] = ("This invite code is corrupted or comes from an incompatible version.", "Code d'invitation corrompu ou d'une version incompatible."),
        ["InvalidInviteKey"] = ("The key in this invite is invalid.", "La clé contenue dans l'invitation est invalide."),
        ["InvalidInviteUrl"] = ("The URL in this invite is invalid.", "L'URL contenue dans l'invitation est invalide."),
        ["InviteExpired"] = ("This invite has expired: ask for a new one.", "Cette invitation a expiré, demandez-en une nouvelle."),
        ["SetPublicUrlFirst"] = ("First enter your server's public URL (the one your friends can reach).", "Renseignez d'abord l'URL publique de votre serveur (celle que vos amis peuvent joindre)."),
        ["SetPublicUrlForFriend"] = ("First enter your server's public URL: your friend needs it to play your movies.", "Renseignez d'abord l'URL publique de votre serveur : votre ami en a besoin pour lire vos films."),
        ["OwnInvite"] = ("This is your own invite: send it to your friend.", "C'est votre propre invitation : envoyez-la à votre ami."),
        ["AlreadyFriends"] = ("This server is already one of your friends.", "Ce serveur fait déjà partie de vos amis."),
        ["IdentityMismatch"] = ("The server answered with another identity than the one in the invite.", "Le serveur a répondu avec une autre identité que celle de l'invitation."),
        ["IncompatibleProtocol"] = ("Incompatible protocol version.", "Version de protocole incompatible."),
        ["InvalidKey"] = ("Invalid key.", "Clé invalide."),
        ["SelfFriend"] = ("A server can't be friends with itself.", "Un serveur ne peut pas être ami avec lui-même."),
        ["InvalidUrl"] = ("Invalid URL.", "URL invalide."),
        ["UnknownInvite"] = ("Unknown invite, already used or expired.", "Invitation inconnue, déjà utilisée ou expirée."),
        ["InviterUnreachable"] = ("Your friend's server didn't answer: {0}", "Le serveur de votre ami n'a pas répondu : {0}"),

        // Requests between servers (the code travels with the error, so each side reads it in its own language).
        ["InvalidLibrary"] = ("Invalid library.", "Bibliothèque invalide."),
        ["LibraryNotShared"] = ("This library isn't shared with you.", "Cette bibliothèque n'est pas partagée avec vous."),
        ["UnsignedRequest"] = ("Unsigned request.", "Requête non signée."),
        ["ClockSkew"] = ("The two servers' clocks are out of sync.", "Horloges désynchronisées entre les deux serveurs."),
        ["RequestTooLarge"] = ("Request too large.", "Requête trop grosse."),
        ["UnknownServer"] = ("Unknown server: you are not (or no longer) one of this server's friends.", "Serveur inconnu : vous ne faites pas (ou plus) partie des amis de ce serveur."),
        ["InvalidSignature"] = ("Invalid signature.", "Signature invalide."),
        ["ReplayedRequest"] = ("Replayed request.", "Requête rejouée."),
        ["Busy"] = ("This server is receiving too many requests, try again later.", "Ce serveur reçoit trop de requêtes, réessayez plus tard."),
        ["Timeout"] = ("Timed out contacting {0}", "Délai dépassé en contactant {0}"),
        ["Unreachable"] = ("Server unreachable: {0}", "Serveur injoignable : {0}"),
        ["UnsignedResponse"] = ("The answer isn't signed with this server's key (wrong URL, a proxy altering answers, or impersonation).", "La réponse n'est pas signée par la clé de ce serveur (mauvaise URL, proxy qui altère les réponses, ou usurpation)."),
        ["EmptyResponse"] = ("Empty answer.", "Réponse vide."),
        ["ResponseTooLarge"] = ("Your friend's server sent an answer that is far too large.", "Le serveur de votre ami a envoyé une réponse beaucoup trop grosse."),
        ["UnreadableResponse"] = ("Unreadable answer.", "Réponse illisible."),
        ["HttpError"] = ("HTTP {0}", "HTTP {0}"),
        ["HttpErrorWithMessage"] = ("HTTP {0}: {1}", "HTTP {0} : {1}"),
        ["NotAwake"] = ("Your friend's server did not finish starting up in time (HTTP 503).", "Le serveur de votre ami n'a pas fini de démarrer à temps (HTTP 503)."),

        // Settings page.
        ["InvalidPublicUrl"] = ("Invalid public URL (for example https://jellyfin.example.com).", "URL publique invalide (ex. : https://jellyfin.exemple.fr)."),
        ["MediaRootNotAbsolute"] = ("The folder for friends' media must be an absolute path.", "Le dossier des médias fédérés doit être un chemin absolu."),
        ["FriendRefused"] = ("Your friend's server refused or didn't answer: {0}", "Le serveur de votre ami a refusé ou n'a pas répondu : {0}"),
        ["WrongLibraryType"] = ("\"{0}\" isn't a {1} library.", "« {0} » n'est pas une bibliothèque de {1}."),
        ["MoviesType"] = ("movie", "films"),
        ["ShowsType"] = ("show", "séries"),
        ["UnknownFriend"] = ("Unknown friend.", "Ami inconnu."),
        ["LibraryMissing"] = ("The library \"{0}\" doesn't exist.", "La bibliothèque « {0} » n'existe pas."),

        // Sync.
        ["SyncInterrupted"] = ("Sync interrupted (it took too long, or the friend was removed meanwhile).", "Synchronisation interrompue (trop longue, ou ami retiré entre-temps)."),
        ["InvalidCatalog"] = ("Invalid catalog received.", "Catalogue invalide reçu."),
        ["CatalogChanging"] = ("Your friend's catalog is changing right now (scan in progress?); it will be retried at the next sync.", "Le catalogue de votre ami change en ce moment (analyse en cours ?) ; nouvel essai à la prochaine synchronisation."),

        // Radarr and Sonarr ({0}: Radarr or Sonarr).
        ["ArrInvalidUrl"] = ("Invalid {0} address (for example http://192.168.1.10:7878).", "Adresse de {0} invalide (ex. : http://192.168.1.10:7878)."),
        ["ArrMissingKey"] = ("Enter {0}'s API key (in {0}: Settings → General).", "Indiquez la clé d'API de {0} (dans {0} : Settings → General)."),
        ["ArrUnreachable"] = ("{0} is unreachable: {1}", "{0} est injoignable : {1}"),
        ["ArrTimeout"] = ("{0} did not answer in time.", "{0} n'a pas répondu à temps."),
        ["ArrBadKey"] = ("{0} refused the API key.", "{0} refuse la clé d'API."),
        ["ArrRedirect"] = ("{0} redirects to {1}: enter that address instead.", "{0} redirige vers {1} : indiquez plutôt cette adresse."),
        ["ArrHttp"] = ("{0} answered HTTP {1}.", "{0} a répondu HTTP {1}."),
        ["ArrHttpWithMessage"] = ("{0} answered HTTP {1}: {2}", "{0} a répondu HTTP {1} : {2}"),
        ["ArrUnreadable"] = ("{0} sent an answer Bloom can't read.", "{0} a envoyé une réponse que Bloom ne sait pas lire."),
        ["ArrWrongApp"] = ("This address is not {0} (it answered as {1}).", "Cette adresse n'est pas celle de {0} (elle a répondu en tant que {1})."),
        ["ArrTooOld"] = ("Bloom needs {0} 4 or later.", "Bloom a besoin de {0} 4 ou plus récent."),
        ["ArrNoRootFolder"] = ("{0} has no root folder or quality profile: add one in {0} so Bloom can add your friends' items.", "{0} n'a pas de dossier racine ou de profil de qualité : ajoutez-en un dans {0} pour que Bloom puisse y ajouter les éléments de vos amis."),

        // The page an invite link opens, read by the invited friend ({0}: who invites).
        ["JoinPageTitle"] = ("{0} invites you to Bloom", "{0} vous invite sur Bloom"),
        ["JoinTitle"] = ("{0} invites you to share your libraries", "{0} vous invite à partager vos bibliothèques"),
        ["JoinLead"] = ("Bloom connects your Jellyfin servers: what {0} shares appears in your libraries and plays from their server. You choose what you share in return.", "Bloom relie vos serveurs Jellyfin : ce que {0} partage apparaît dans vos bibliothèques et se lit depuis son serveur. Vous choisissez ce que vous partagez en retour."),
        ["JoinShares"] = ("What {0} shares with you", "Ce que {0} partage avec vous"),
        ["JoinSharesNothing"] = ("Nothing yet: {0} can choose later.", "Rien pour l'instant : {0} pourra choisir plus tard."),
        ["JoinAddressLabel"] = ("Your Jellyfin server's address", "L'adresse de votre serveur Jellyfin"),
        ["JoinAddressPlaceholder"] = ("https://jellyfin.example.com", "https://jellyfin.exemple.fr"),
        ["JoinContinue"] = ("Continue", "Continuer"),
        ["JoinAdminHint"] = ("This opens your Jellyfin: sign in with an administrator account.", "Votre Jellyfin va s'ouvrir : connectez-vous avec un compte administrateur."),
        ["JoinChecking"] = ("Looking for Bloom on your server…", "Recherche de Bloom sur votre serveur…"),
        ["JoinRedirecting"] = ("Opening your Jellyfin…", "Ouverture de votre Jellyfin…"),
        ["JoinInvalidAddress"] = ("Enter your server's address, for example https://jellyfin.example.com.", "Indiquez l'adresse de votre serveur, par exemple https://jellyfin.exemple.fr."),
        ["JoinOwnServer"] = ("This is {0}'s server: enter the address of yours.", "C'est le serveur de {0} : indiquez l'adresse du vôtre."),
        ["JoinOldTitle"] = ("Your Bloom ({0}) doesn't know invite links yet", "Votre Bloom ({0}) ne connaît pas encore les liens d'invitation"),
        ["JoinOldText"] = ("Update it (Dashboard → Plugins), or paste this code in Bloom → Add a friend:", "Mettez-le à jour (Tableau de bord → Extensions), ou collez ce code dans Bloom → Ajouter un ami :"),
        ["JoinMissingTitle"] = ("Bloom isn't installed on this server yet", "Bloom n'est pas encore installé sur ce serveur"),
        ["JoinMissingStep1"] = ("In Jellyfin, open Dashboard → Plugins → Manage Repositories and add this repository:", "Dans Jellyfin, ouvrez Tableau de bord → Extensions → Gérer les dépôts et ajoutez ce dépôt :"),
        ["JoinMissingStep2"] = ("Install Bloom from the catalog, then restart Jellyfin.", "Installez Bloom depuis le catalogue, puis redémarrez Jellyfin."),
        ["JoinMissingStep3"] = ("Come back to this page and click Continue.", "Revenez sur cette page et cliquez sur Continuer."),
        ["JoinCopy"] = ("Copy", "Copier"),
        ["JoinCopied"] = ("Copied", "Copié"),
        ["JoinUnsureTitle"] = ("This page couldn't check {0}", "Cette page n'a pas pu vérifier {0}"),
        ["JoinUnsureText"] = ("That's expected if your server is on your home network or uses http. Make sure it's really your Jellyfin's address: the invite is handed to it.", "C'est normal si votre serveur est sur votre réseau local ou en http. Vérifiez que c'est bien l'adresse de votre Jellyfin : l'invitation lui est confiée."),
        ["JoinOpenAnyway"] = ("It's my Jellyfin, open it", "C'est mon Jellyfin, l'ouvrir"),
        ["JoinExpires"] = ("This invite works once, until {0}.", "Cette invitation ne sert qu'une fois, jusqu'au {0}."),
        ["JoinPasteHint"] = ("Already have Bloom? You can also paste the link of this page in Bloom → Add a friend.", "Vous avez déjà Bloom ? Vous pouvez aussi coller le lien de cette page dans Bloom → Ajouter un ami."),
        ["JoinGonePageTitle"] = ("Invite no longer valid", "Invitation plus valable"),
        ["JoinGoneTitle"] = ("This invite is no longer valid", "Cette invitation n'est plus valable"),
        ["JoinGoneText"] = ("It has already been used, or it has expired. Ask {0} for a new link.", "Elle a déjà servi, ou elle a expiré. Demandez un nouveau lien à {0}."),
        ["JoinRepositoryLabel"] = ("Bloom's repository address", "Adresse du dépôt de Bloom"),
        ["JoinFooter"] = ("Bloom shares Jellyfin libraries between friends.", "Bloom partage des bibliothèques Jellyfin entre amis."),

        // Jellyfin.
        ["PluginDescription"] = ("Share your libraries with your friends' Jellyfin servers: their movies and shows appear in your libraries and play from their server.", "Fédération entre serveurs Jellyfin amis : partagez vos bibliothèques, les films de vos amis apparaissent chez vous et sont lus depuis leur serveur."),
        ["TaskName"] = ("Sync friends' libraries", "Synchroniser les bibliothèques des amis"),
        ["TaskDescription"] = ("Fetches the catalogs your friends share with you (Bloom) and updates your libraries.", "Récupère les catalogues partagés par vos amis (Bloom) et met à jour vos bibliothèques."),
        ["IntroName"] = ("{0} intro", "Intro de {0}"),
        ["IntroTooLarge"] = ("The intro is too large (100 MB at most).", "L'intro est trop lourde (100 Mo au maximum)."),
        ["IntroNotVideo"] = ("This file is not a video.", "Ce fichier n'est pas une vidéo."),
        ["FriendTag"] = ("Shared by {0}", "Fédération : {0}"),
        ["LocalSourceTag"] = ("Bloom · This server", "Bloom · Ce serveur"),
    };

    /// <summary>
    /// Gets a value indicating whether texts are currently written in French.
    /// </summary>
    public static bool IsFrench => (RequestLanguage.Value ?? _serverLanguage() ?? string.Empty).StartsWith("fr", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Follows the server's display language (Dashboard → General) when no request asks for another one.
    /// </summary>
    /// <param name="configuration">Server configuration.</param>
    public static void UseServerLanguage(IServerConfigurationManager configuration)
        => _serverLanguage = () => configuration.Configuration.UICulture;

    /// <summary>
    /// Writes the texts of the current request (and the work it awaits) in the given language.
    /// </summary>
    /// <param name="language">Language tag ("fr", "en-US"…), or null for the server's.</param>
    public static void UseRequestLanguage(string? language)
        => RequestLanguage.Value = string.IsNullOrWhiteSpace(language) ? null : language;

    /// <summary>
    /// Whether a text exists.
    /// </summary>
    /// <param name="key">Key.</param>
    /// <returns>True if known.</returns>
    public static bool Has(string? key) => key is not null && All.ContainsKey(key);

    /// <summary>
    /// Whether a text exists and needs no values: the only ones a friend's error code may select.
    /// </summary>
    /// <param name="key">Text key.</param>
    /// <returns>Whether it can be shown without arguments.</returns>
    public static bool HasPlain(string? key)
        => key is not null && All.TryGetValue(key, out var text) && !text.En.Contains('{', StringComparison.Ordinal) && !text.Fr.Contains('{', StringComparison.Ordinal);

    /// <summary>
    /// Gets a text in the server's language, whatever the request's: what Bloom writes on the server (tags) is in it.
    /// </summary>
    /// <param name="key">Key.</param>
    /// <param name="args">Values for the placeholders.</param>
    /// <returns>The text.</returns>
    public static string GetInServerLanguage(string key, params object?[] args)
    {
        var previous = RequestLanguage.Value;
        RequestLanguage.Value = null;
        try
        {
            return Get(key, args);
        }
        finally
        {
            RequestLanguage.Value = previous;
        }
    }

    /// <summary>
    /// Gets a text in a given language, whatever the request's (pages Bloom serves itself, outside the dashboard).
    /// </summary>
    /// <param name="language">Language tag ("fr", "en-US"…), or null for the server's.</param>
    /// <param name="key">Key.</param>
    /// <param name="args">Values for the placeholders.</param>
    /// <returns>The text.</returns>
    public static string GetIn(string? language, string key, params object?[] args)
    {
        var previous = RequestLanguage.Value;
        RequestLanguage.Value = language;
        try
        {
            return Get(key, args);
        }
        finally
        {
            RequestLanguage.Value = previous;
        }
    }

    /// <summary>
    /// Gets a text in the current language.
    /// </summary>
    /// <param name="key">Key.</param>
    /// <param name="args">Values for the placeholders.</param>
    /// <returns>The text.</returns>
    public static string Get(string key, params object?[] args)
    {
        var (en, fr) = All[key];
        return string.Format(CultureInfo.InvariantCulture, IsFrench ? fr : en, args);
    }
}
