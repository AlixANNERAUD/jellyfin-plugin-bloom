using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using Jellyfin.Plugin.Bloom.Crypto;
using Jellyfin.Plugin.Bloom.Models;
using Jellyfin.Plugin.Bloom.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace Jellyfin.Plugin.Bloom.Api;

/// <summary>
/// The page an invite link opens. Public: the token in the link is the secret. It tells the invited friend who
/// invites them and what they share, asks for the address of their Jellyfin, checks from their browser that Bloom
/// is there and knows links, then opens Bloom's settings page on their server with the invite filled in.
/// It looks like Jellyfin's own login page, with Jellyfin's font and logo when its web client is served.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("Bloom/Join")]
public partial class JoinController : ControllerBase
{
    // The icons Jellyfin's web client gives libraries (Material icons movie, tv and folder).
    private const string MoviesIcon = "<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M18 4l2 4h-3l-2-4h-2l2 4h-3l-2-4H8l2 4H7L5 4H4c-1.1 0-1.99.9-1.99 2L2 18c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V4h-4z\"/></svg>";
    private const string ShowsIcon = "<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M21 3H3c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h5v2h8v-2h5c1.1 0 1.99-.9 1.99-2L23 5c0-1.1-.9-2-2-2zm0 14H3V5h18v12z\"/></svg>";
    private const string MixedIcon = "<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M10 4H4c-1.1 0-1.99.9-1.99 2L2 18c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V8c0-1.1-.9-2-2-2h-8l-2-2z\"/></svg>";

    // The parts of Unicode each file of Jellyfin's Noto Sans covers, as its web client declares them.
    private const string LatinRange = "U+0-FF,U+131,U+152-153,U+2BB-2BC,U+2C6,U+2DA,U+2DC,U+2000-206F,U+2074,U+20AC,U+2122,U+2191,U+2193,U+2212,U+2215,U+FEFF,U+FFFD";
    private const string LatinExtRange = "U+100-24F,U+259,U+1E00-1EFF,U+2020,U+20A0-20AB,U+20AD-20CF,U+2113,U+2C60-2C7F,U+A720-A7FF";

    // Escapes what HTML needs (<, >, &, quotes), and keeps accents as they are.
    private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);

    private static readonly Lazy<string> Template = new(() => ReadResource("join.html"));

    // The page's script and main style, allowed by their hash; computed from the template they are served from.
    private static readonly Lazy<string> ScriptHash = new(() => CspHash(ScriptRegex().Match(Template.Value).Groups[1].Value));
    private static readonly Lazy<string> StyleHash = new(() => CspHash(StyleRegex().Match(Template.Value).Groups[1].Value));

    // Jellyfin's web client files this page uses, found once: their names change with each Jellyfin version.
    private static WebAssets? _webAssets;

    private readonly PairingService _pairing;
    private readonly CatalogService _catalog;
    private readonly FederationStore _store;
    private readonly IApplicationPaths _paths;
    private readonly IConfiguration _configuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="JoinController"/> class.
    /// </summary>
    /// <param name="pairing">Pairing.</param>
    /// <param name="catalog">Catalogs.</param>
    /// <param name="store">Store.</param>
    /// <param name="paths">Jellyfin's paths (for its web client's files).</param>
    /// <param name="configuration">Jellyfin's startup configuration (whether it serves its web client).</param>
    public JoinController(PairingService pairing, CatalogService catalog, FederationStore store, IApplicationPaths paths, IConfiguration configuration)
    {
        _pairing = pairing;
        _catalog = catalog;
        _store = store;
        _paths = paths;
        _configuration = configuration;
    }

    /// <summary>
    /// The page of an invite link, in the visitor's language (English unless their browser prefers French).
    /// </summary>
    /// <param name="code">Code, from the link.</param>
    /// <returns>HTML: the invite, or 404 with a page saying it is no longer valid.</returns>
    [HttpGet("{code}")]
    public ContentResult Page([FromRoute] string code)
    {
        var language = PreferredLanguage(Request);
        string T(string key, params object?[] args) => Text.GetIn(language, key, args);
        string Encoded(string key, params object?[] args) => Html.Encode(T(key, args));

        // The link (with its token) stays out of Referer headers, caches and search engines. Only the page's own
        // script and style run (CSP by hash: anything injected is refused), and nobody can frame it.
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["X-Frame-Options"] = "DENY";

        var name = _store.GetDisplayName();
        var french = language?.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ?? Text.IsFrench;
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Lang"] = french ? "fr" : "en",
            ["ServerName"] = Html.Encode(name)
        };

        // Jellyfin's font and logo, from its web client on this same server. The font rules change with the file
        // names, so their style is allowed by its own hash.
        var web = Request.PathBase.Value + "/web/";
        var assets = SafePathRegex().IsMatch(web) ? FindWebAssets() : WebAssets.None;
        values["FontFaces"] = string.Concat(assets.Fonts.Select(f =>
            $"@font-face{{font-family:\"Noto Sans\";font-style:normal;font-weight:{f.Weight};font-display:swap;"
            + $"src:local(\"{(f.Weight == 700 ? "Noto Sans Bold" : "Noto Sans")}\"),url(\"{web}{f.File}\") format(\"woff2\");unicode-range:{f.Range}}}"));
        values["Logo"] = assets.Logo is { } logo ? $"<img src=\"{Html.Encode(web + logo)}\" alt=\"\">" : string.Empty;
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; "
            + $"script-src '{ScriptHash.Value}'; style-src '{StyleHash.Value}' '{CspHash(values["FontFaces"])}'; "
            + "font-src 'self'; img-src 'self'; connect-src http: https:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

        // Our public URL makes the link handed on to the friend's server: never the Host header of this request.
        var url = PairingService.NormalizeUrl(_store.GetPublicUrl());
        if (url is null || _pairing.FindInvite(code) is not { } found)
        {
            values["PageTitle"] = Encoded("JoinGonePageTitle");
            values["GoneTitle"] = Encoded("JoinGoneTitle");
            values["GoneText"] = Encoded("JoinGoneText", name);
            values["Footer"] = Encoded("JoinFooter");
            return Result(StatusCodes.Status404NotFound, Fill(Keep(Template.Value, "gone"), values));
        }

        var expires = DateTime.SpecifyKind(found.Invite.ExpiresUtc, DateTimeKind.Utc);
        var culture = CultureInfo.GetCultureInfo(french ? "fr-FR" : "en-US");
        var date = $"<time datetime=\"{expires.ToString("o", CultureInfo.InvariantCulture)}\">"
            + Html.Encode(expires.ToString(french ? "d MMMM" : "MMMM d", culture)) + "</time>";

        values["PageTitle"] = Encoded("JoinPageTitle", name);
        values["Title"] = Encoded("JoinTitle", name);
        values["Lead"] = Encoded("JoinLead", name);
        values["SharesTitle"] = Encoded("JoinShares", name);
        values["Libraries"] = Libraries(_catalog.DescribeLibraries(found.Invite.SharedLibraryIds), Encoded("JoinSharesNothing", name));
        values["AddressLabel"] = Encoded("JoinAddressLabel");
        values["AddressPlaceholder"] = Encoded("JoinAddressPlaceholder");
        values["Continue"] = Encoded("JoinContinue");
        values["AdminHint"] = Encoded("JoinAdminHint");
        values["OldText"] = Encoded("JoinOldText");
        values["Legacy"] = Html.Encode(_pairing.LegacyCode(url, found.Token, expires));
        values["Copy"] = Encoded("JoinCopy");
        values["RepositoryLabel"] = Encoded("JoinRepositoryLabel");
        values["UnsureText"] = Encoded("JoinUnsureText");
        values["OpenAnyway"] = Encoded("JoinOpenAnyway");
        values["MissingTitle"] = Encoded("JoinMissingTitle");
        values["MissingStep1"] = Encoded("JoinMissingStep1");
        values["MissingStep2"] = Encoded("JoinMissingStep2");
        values["MissingStep3"] = Encoded("JoinMissingStep3");
        values["Expires"] = Encoded("JoinExpires", "@@DATE@@").Replace("@@DATE@@", date, StringComparison.Ordinal);
        values["PasteHint"] = Encoded("JoinPasteHint");

        // For the script. The default encoder escapes <, > and &: the JSON can't end the <script> element.
        values["Data"] = JsonSerializer.Serialize(new
        {
            lang = values["Lang"],
            link = url + FedProtocol.JoinPath + code,
            self = url,
            t = new
            {
                checking = T("JoinChecking"),
                redirecting = T("JoinRedirecting"),
                invalidAddress = T("JoinInvalidAddress"),
                ownServer = T("JoinOwnServer", name),
                oldTitle = T("JoinOldTitle", "{0}"),
                unsureTitle = T("JoinUnsureTitle", "{0}"),
                copy = T("JoinCopy"),
                copied = T("JoinCopied")
            }
        });

        return Result(StatusCodes.Status200OK, Fill(Keep(Template.Value, "valid"), values));
    }

    /// <summary>
    /// The language the visitor's browser prefers most, or null to follow the server's.
    /// </summary>
    /// <param name="request">Request.</param>
    /// <returns>Language tag, or null.</returns>
    internal static string? PreferredLanguage(HttpRequest request)
    {
        try
        {
            return request.GetTypedHeaders().AcceptLanguage
                .Where(l => l.Value.HasValue && l.Value.Value != "*")
                .OrderByDescending(l => l.Quality ?? 1)
                .Select(l => l.Value.Value)
                .FirstOrDefault();
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string Libraries(List<InviteLibrary> libraries, string nothing)
    {
        if (libraries.Count == 0)
        {
            return $"<p class=\"nothing\">{nothing}</p>";
        }

        var items = libraries.Select(l =>
        {
            var icon = l.CollectionType switch
            {
                "movies" => MoviesIcon,
                "tvshows" => ShowsIcon,
                _ => MixedIcon
            };
            return $"<div class=\"listItem\"><span class=\"listItemIcon\">{icon}</span>"
                + $"<div class=\"listItemBody\"><p class=\"listItemBodyText\">{Html.Encode(l.Name)}</p></div></div>";
        });
        return string.Concat(items);
    }

    private WebAssets FindWebAssets()
    {
        if (_webAssets is { } known)
        {
            return known;
        }

        var found = WebAssets.None;
        try
        {
            var dir = _configuration.HostWebClient() ? _paths.WebPath : null;
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                string? Find(string pattern) => Directory.EnumerateFiles(dir, pattern)
                    .Select(Path.GetFileName)
                    .FirstOrDefault(n => n is not null && SafeFileRegex().IsMatch(n));

                var fonts = new List<WebFont>();
                foreach (var (subset, range) in new[] { ("latin", LatinRange), ("latin-ext", LatinExtRange) })
                {
                    foreach (var weight in new[] { 400, 700 })
                    {
                        if (Find($"noto-sans-{subset}-{weight}-normal.*.woff2") is { } file)
                        {
                            fonts.Add(new WebFont(file, weight, range));
                        }
                    }
                }

                found = new WebAssets(Find("icon-transparent.*.png"), fonts);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without them the page keeps the visitor's own sans-serif font and shows no logo.
        }

        return _webAssets = found;
    }

    // Keeps one of the <!--valid--> and <!--gone--> parts of the template.
    private static string Keep(string template, string part)
        => PartRegex().Replace(template, m => m.Groups[1].Value == part ? m.Groups[2].Value : string.Empty);

    private static string Fill(string template, Dictionary<string, string> values)
        => PlaceholderRegex().Replace(template, m => values.TryGetValue(m.Groups[1].Value, out var value) ? value : string.Empty);

    private static string ReadResource(string name)
    {
        using var stream = typeof(JoinController).Assembly.GetManifestResourceStream($"{typeof(Plugin).Namespace}.Resources.{name}")
            ?? throw new InvalidOperationException("Missing resource " + name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string CspHash(string content)
        => "sha256-" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private static ContentResult Result(int status, string html) => new()
    {
        StatusCode = status,
        ContentType = "text/html; charset=utf-8",
        Content = html
    };

    [GeneratedRegex(@"<!--(valid|gone)-->(.*?)<!--/\1-->", RegexOptions.Singleline)]
    private static partial Regex PartRegex();

    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    private static partial Regex PlaceholderRegex();

    // Only the executable script: the data block has a type attribute and is never run.
    [GeneratedRegex(@"<script>(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex ScriptRegex();

    [GeneratedRegex(@"<style>(.*?)</style>", RegexOptions.Singleline)]
    private static partial Regex StyleRegex();

    // What may go in a URL of this page's style or markup without escaping.
    [GeneratedRegex(@"^[A-Za-z0-9/._~-]*$")]
    private static partial Regex SafePathRegex();

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")]
    private static partial Regex SafeFileRegex();

    private sealed record WebFont(string File, int Weight, string Range);

    private sealed record WebAssets(string? Logo, IReadOnlyList<WebFont> Fonts)
    {
        public static readonly WebAssets None = new(null, []);
    }
}
