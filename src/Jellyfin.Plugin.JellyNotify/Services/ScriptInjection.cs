using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyNotify.Services;

/// <summary>Adds the client script to the web page while it is served. No file on disk is changed.</summary>
public sealed class ScriptInjectionStartupFilter : IStartupFilter
{
    private readonly ILogger<ScriptInjectionStartupFilter> _logger;

    public ScriptInjectionStartupFilter(ILogger<ScriptInjectionStartupFilter> logger)
    {
        _logger = logger;
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(InvokeAsync);
        next(app);
    };

    internal static string Inject(string html, string version)
    {
        var tag = $"<script defer src=\"../JellyNotify/client.js?v={version}\"></script>";
        var index = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return index < 0 || html.Contains("JellyNotify/client.js", StringComparison.Ordinal) ? html : html.Insert(index, tag);
    }

    internal static bool IsIndex(PathString path)
    {
        var value = path.Value ?? string.Empty;
        return value.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase);
    }

    private async Task InvokeAsync(HttpContext context, Func<Task> next)
    {
        if (!HttpMethods.IsGet(context.Request.Method) || !IsIndex(context.Request.Path)
            || Plugin.Instance?.Configuration.InjectScript != true)
        {
            await next().ConfigureAwait(false);
            return;
        }

        // Ask for the plain, complete file so it can be edited.
        foreach (var header in new[] { "Accept-Encoding", "If-Modified-Since", "If-None-Match", "If-Range", "Range" })
        {
            context.Request.Headers.Remove(header);
        }

        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next().ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = original;
        }

        var response = context.Response;
        var editable = response.StatusCode == StatusCodes.Status200OK
            && response.ContentType?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true
            && string.IsNullOrEmpty(response.Headers.ContentEncoding);
        var bytes = buffer.ToArray();
        if (editable)
        {
            var version = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "1";
            bytes = Encoding.UTF8.GetBytes(Inject(Encoding.UTF8.GetString(bytes), version));
            response.ContentLength = bytes.Length;
            response.Headers.Remove("ETag");
            response.Headers.Remove("Last-Modified");
            response.Headers.CacheControl = "no-cache";
        }
        else
        {
            _logger.LogDebug("JellyNotify left the web page unchanged (status {Status})", response.StatusCode);
        }

        if (bytes.Length > 0)
        {
            await response.Body.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
        }
    }
}
