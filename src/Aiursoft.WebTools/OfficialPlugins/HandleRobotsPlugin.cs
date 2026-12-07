using System.Text;
using Aiursoft.WebTools.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Aiursoft.WebTools.OfficialPlugins;

public class HandleRobotsOptions
{
    public const string SectionName = "Robots";

    public static readonly IReadOnlyList<string> DefaultDisallowPaths =
    [
        "/Account/",
        "/Manage/",
        "/Dashboard/",
        "/Users/",
        "/Roles/",
        "/Permissions/",
        "/GlobalSettings/",
        "/Jobs/",
        "/System/",
        "/Culture/"
    ];

    /// <summary>
    /// When true, emits "User-agent: *\nDisallow: /\n" to block indexing for private/internal applications.
    /// </summary>
    public bool DisallowAll { get; set; }

    /// <summary>
    /// Whether to disallow the standard Aiursoft template admin, authentication, and culture-switch routes by default.
    /// </summary>
    public bool DisallowDefaultAdminPaths { get; set; } = true;

    /// <summary>
    /// Additional URL path prefixes to disallow (e.g. "/Admin/", "/api/").
    /// </summary>
    public List<string> ExtraDisallowPaths { get; set; } = [];

    /// <summary>
    /// Optional absolute URL or root-relative path to the XML sitemap (e.g. "/sitemap.xml" or "https://example.com/sitemap.xml").
    /// </summary>
    public string? SitemapUrl { get; set; }
}

public class HandleRobotsPlugin : IWebAppPlugin
{
    public bool ShouldAddThisPlugin()
    {
        return true;
    }

    public Task PreServiceConfigure(WebApplicationBuilder builder)
    {
        builder.Services.Configure<HandleRobotsOptions>(
            builder.Configuration.GetSection(HandleRobotsOptions.SectionName));
        return Task.CompletedTask;
    }

    public Task PostServiceConfigure(WebApplicationBuilder builder)
    {
        return Task.CompletedTask;
    }

    public Task AppConfiguration(WebApplication builder)
    {
        builder.UseMiddleware<HandleRobotsMiddleware>();
        Console.WriteLine("Handle robots plugin has been added. A robots.txt file will be served at /robots.txt.");
        return Task.CompletedTask;
    }
}

public class HandleRobotsMiddleware(
    RequestDelegate next,
    IOptions<HandleRobotsOptions> options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.Equals("/robots.txt", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.ContentType = "text/plain; charset=utf-8";
            if (!context.Response.Headers.ContainsKey("Cache-Control"))
            {
                context.Response.Headers.CacheControl = "public, max-age=3600";
            }

            var content = BuildRobotsTxt(options.Value, context.Request);
            await context.Response.WriteAsync(content, Encoding.UTF8);
        }
        else
        {
            await next(context);
        }
    }

    public static string BuildRobotsTxt(HandleRobotsOptions options, HttpRequest request)
    {
        var sb = new StringBuilder();
        sb.Append("User-agent: *\n");

        if (options.DisallowAll)
        {
            sb.Append("Disallow: /\n");
            return sb.ToString();
        }

        sb.Append("Allow: /\n");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (options.DisallowDefaultAdminPaths)
        {
            foreach (var path in HandleRobotsOptions.DefaultDisallowPaths)
            {
                if (seen.Add(path))
                {
                    sb.Append("Disallow: ").Append(path).Append('\n');
                }
            }
        }

        foreach (var rawPath in options.ExtraDisallowPaths)
        {
            var sanitized = SanitizeSingleLine(rawPath);
            if (sanitized == null)
            {
                continue;
            }

            var normalized = sanitized.StartsWith('/') ? sanitized : "/" + sanitized;
            if (seen.Add(normalized))
            {
                sb.Append("Disallow: ").Append(normalized).Append('\n');
            }
        }

        var sitemap = ResolveSitemapUrl(options.SitemapUrl, request);
        if (sitemap != null)
        {
            sb.Append('\n');
            sb.Append("Sitemap: ").Append(sitemap).Append('\n');
        }

        return sb.ToString();
    }

    private static string? ResolveSitemapUrl(string? rawSitemapUrl, HttpRequest request)
    {
        var sanitized = SanitizeSingleLine(rawSitemapUrl);
        if (sanitized == null)
        {
            return null;
        }

        if (Uri.TryCreate(sanitized, UriKind.Absolute, out var absoluteUri) &&
            (absoluteUri.Scheme == Uri.UriSchemeHttp || absoluteUri.Scheme == Uri.UriSchemeHttps))
        {
            return sanitized;
        }

        var host = request.Host.Value;
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        var scheme = string.IsNullOrWhiteSpace(request.Scheme) ? "https" : request.Scheme;
        var relativePath = sanitized.StartsWith('/') ? sanitized : "/" + sanitized;
        return $"{scheme}://{host}{relativePath}";
    }

    private static string? SanitizeSingleLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Contains('\r') || trimmed.Contains('\n'))
        {
            return null;
        }

        return trimmed;
    }
}
