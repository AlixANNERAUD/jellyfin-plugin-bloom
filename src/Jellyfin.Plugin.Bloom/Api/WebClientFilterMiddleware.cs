using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.Bloom.Api;

/// <summary>
/// Registers <see cref="WebClientFilterMiddleware"/> around Jellyfin's web client static file pipeline.
/// </summary>
public sealed class WebInjectionStartupFilter : IStartupFilter
{
    /// <inheritdoc />
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.UseMiddleware<WebClientFilterMiddleware>();
            next(app);
        };
    }
}

/// <summary>
/// Injects Bloom's lightweight library filter script into Jellyfin Web's <c>index.html</c>,
/// without touching any files on disk.
/// </summary>
public sealed class WebClientFilterMiddleware
{
    private const int MaxHtmlBytes = 1024 * 1024;
    private readonly RequestDelegate _next;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebClientFilterMiddleware"/> class.
    /// </summary>
    /// <param name="next">Next middleware in the pipeline.</param>
    public WebClientFilterMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    /// <summary>
    /// Processes the HTTP request, injecting the Bloom script when serving Jellyfin Web's <c>index.html</c>.
    /// </summary>
    /// <param name="context">HTTP context.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsWebIndexRequest(context.Request))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var version = LibraryFilterController.ScriptVersion;
        var etagSuffix = "-bloom-" + version;

        // Avoid compressed responses from UseResponseCompression so we can inspect the HTML directly.
        context.Request.Headers.Remove("Accept-Encoding");

        // Ensure cached pre-Bloom index.html responses are refreshed, while keeping 304 working for matching ETags.
        if (context.Request.Headers.TryGetValue("If-None-Match", out var ifNoneMatch))
        {
            var raw = ifNoneMatch.ToString();
            if (raw.Contains(etagSuffix, StringComparison.Ordinal))
            {
                context.Request.Headers["If-None-Match"] = raw.Replace(etagSuffix, string.Empty, StringComparison.Ordinal);
            }
            else
            {
                context.Request.Headers.Remove("If-None-Match");
                context.Request.Headers.Remove("If-Modified-Since");
            }
        }
        else if (context.Request.Headers.ContainsKey("If-Modified-Since"))
        {
            context.Request.Headers.Remove("If-Modified-Since");
        }

        var originalBody = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        if (context.Response.StatusCode == StatusCodes.Status304NotModified)
        {
            AppendETagSuffix(context.Response, etagSuffix);
            return;
        }

        if (context.Response.StatusCode == StatusCodes.Status200OK
            && context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true
            && buffer.Length is > 0 and <= MaxHtmlBytes)
        {
            var html = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            var closeBody = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (closeBody >= 0 && !html.Contains("Bloom/Web/library-filter.js", StringComparison.Ordinal))
            {
                var path = context.Request.Path.Value ?? string.Empty;
                var prefix = path.EndsWith("/web", StringComparison.OrdinalIgnoreCase) ? "Bloom/Web/" : "../Bloom/Web/";
                var tag = $"<script defer src=\"{prefix}library-filter.js?v={version}\"></script>";
                var modified = string.Concat(html.AsSpan(0, closeBody), tag, html.AsSpan(closeBody));
                var bytes = Encoding.UTF8.GetBytes(modified);
                context.Response.ContentLength = bytes.Length;
                AppendETagSuffix(context.Response, etagSuffix);
                await originalBody.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
                return;
            }
        }

        if (buffer.Length > 0)
        {
            buffer.Position = 0;
            await buffer.CopyToAsync(originalBody, context.RequestAborted).ConfigureAwait(false);
        }
    }

    private static bool IsWebIndexRequest(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            return false;
        }

        var path = request.Path.Value;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/web", StringComparison.OrdinalIgnoreCase);
    }

    private static void AppendETagSuffix(HttpResponse response, string suffix)
    {
        if (!response.Headers.TryGetValue("ETag", out var current))
        {
            return;
        }

        var etag = current.ToString();
        if (string.IsNullOrEmpty(etag) || etag.Contains(suffix, StringComparison.Ordinal))
        {
            return;
        }

        response.Headers.ETag = etag.EndsWith('"')
            ? string.Concat(etag.AsSpan(0, etag.Length - 1), suffix, "\"")
            : etag + suffix;
    }
}
