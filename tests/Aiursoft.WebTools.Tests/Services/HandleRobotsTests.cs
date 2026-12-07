using System.Net;
using Aiursoft.CSTools.Tools;
using Aiursoft.WebTools.Abstractions.Models;
using Aiursoft.WebTools.OfficialPlugins;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aiursoft.WebTools.Tests.Services;

[TestClass]
public class HandleRobotsTests
{
    private static readonly Lazy<IServiceProvider> _servicesLazy = new(() =>
        new ServiceCollection()
            .AddHttpClient()
            .BuildServiceProvider());

    private static IHttpClientFactory ClientFactory => _servicesLazy.Value.GetRequiredService<IHttpClientFactory>();

    [TestMethod]
    public async Task DisallowAllFromConfigurationBlocksEntireSiteAndOmitsSitemap()
    {
        var port = Network.GetAvailablePort();
        var app = await Extends.AppAsync<TestStartup>(
            ["--Robots:DisallowAll=true", "--Robots:SitemapUrl=/sitemap.xml"],
            port);

        await app.StartAsync();
        try
        {
            var client = ClientFactory.CreateClient();
            var response = await client.GetAsync($"http://localhost:{port}/robots.txt");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual("User-agent: *\nDisallow: /\n", await response.Content.ReadAsStringAsync());
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [TestMethod]
    public async Task ConfigureOptionsSupportsExtraDisallowsAndRelativeSitemap()
    {
        var port = Network.GetAvailablePort();
        var app = await Extends.AppAsync<TestConfiguredRobotsStartup>([], port);

        await app.StartAsync();
        try
        {
            var client = ClientFactory.CreateClient();
            var response = await client.GetAsync($"http://localhost:{port}/robots.txt");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();

            Assert.Contains("Allow: /\n", body);
            Assert.Contains("Disallow: /Account/\n", body);
            Assert.Contains("Disallow: /Culture/\n", body);
            Assert.Contains("Disallow: /Admin/\n", body);
            Assert.Contains("Disallow: /api/\n", body);
            Assert.Contains($"\nSitemap: http://localhost:{port}/sitemap.xml\n", body);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [TestMethod]
    public void BuildRobotsTxtDeduplicatesNormalizesAndRejectsNewlineInjection()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("news.aiursoft.com");

        var options = new HandleRobotsOptions
        {
            DisallowDefaultAdminPaths = false,
            ExtraDisallowPaths =
            [
                "Admin/",
                "/admin/",
                "  ",
                "/bad\nAllow: /secret",
                "/Private/"
            ],
            SitemapUrl = "https://news.aiursoft.com/sitemap.xml"
        };

        var result = HandleRobotsMiddleware.BuildRobotsTxt(options, context.Request);

        Assert.AreEqual(
            "User-agent: *\n" +
            "Allow: /\n" +
            "Disallow: /Admin/\n" +
            "Disallow: /Private/\n" +
            "\n" +
            "Sitemap: https://news.aiursoft.com/sitemap.xml\n",
            result);
    }

    [TestMethod]
    public void BuildRobotsTxtRejectsInjectedSitemapUrl()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("example.com");

        var options = new HandleRobotsOptions
        {
            DisallowDefaultAdminPaths = false,
            SitemapUrl = "/sitemap.xml\r\nDisallow: /"
        };

        var result = HandleRobotsMiddleware.BuildRobotsTxt(options, context.Request);

        Assert.AreEqual("User-agent: *\nAllow: /\n", result);
    }
}

internal class TestConfiguredRobotsStartup : IWebStartup
{
    public void ConfigureServices(IConfiguration configuration, IWebHostEnvironment environment,
        IServiceCollection services)
    {
        services.Configure<HandleRobotsOptions>(options =>
        {
            options.ExtraDisallowPaths.Add("/Admin/");
            options.ExtraDisallowPaths.Add("api/");
            options.ExtraDisallowPaths.Add("/Account/"); // duplicate of default, should not repeat
            options.SitemapUrl = "/sitemap.xml";
        });
    }

    public void Configure(WebApplication app)
    {
    }
}
