using System.Net;
using Aiursoft.CSTools.Tools;
using Aiursoft.WebTools.Abstractions;
using Aiursoft.WebTools.Abstractions.Models;
using Aiursoft.WebTools.Attributes;
using Aiursoft.WebTools.OfficialPlugins;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

[assembly:DoNotParallelize]

namespace Aiursoft.WebTools.Tests.Services;

[TestClass]
public class StartupTests
{
    private static readonly Lazy<IServiceProvider> _servicesLazy = new(() =>
        new ServiceCollection()
            .AddHttpClient()
            .BuildServiceProvider());

    private static IHttpClientFactory ClientFactory => _servicesLazy.Value.GetRequiredService<IHttpClientFactory>();

    [TestMethod]
    public async Task TestHelloWorld()
    {
        var port = Network.GetAvailablePort();
        var app = await Extends.AppAsync<TestStartup>([], port);

        await app.StartAsync();
        var client = ClientFactory.CreateClient();
        var response = await client.GetAsync($"http://localhost:{port}/");
        Assert.AreEqual("Hello World!", await response.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task TestMaxBodySizePluginSetsFormOptionsLimit()
    {
        var port = Network.GetAvailablePort();
        var app = await Extends.AppAsync<TestStartup>([], port);

        var formOptions = app.Services.GetRequiredService<IOptions<FormOptions>>().Value;
        Assert.AreEqual(2L * 1024 * 1024 * 1024, formOptions.MultipartBodyLengthLimit);

        await app.StopAsync();
    }

    [TestMethod]
    public async Task TestDefaultHandleRobotsPluginServesRobotsTxt()
    {
        var port = Network.GetAvailablePort();
        var app = await Extends.AppAsync<TestStartup>([], port);

        await app.StartAsync();
        try
        {
            var client = ClientFactory.CreateClient();
            var response = await client.GetAsync($"http://localhost:{port}/robots.txt");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual("text/plain", response.Content.Headers.ContentType?.MediaType);
            Assert.AreEqual("utf-8", response.Content.Headers.ContentType?.CharSet);
            var body = await response.Content.ReadAsStringAsync();
            Assert.StartsWith("User-agent: *\nAllow: /\n", body);
            foreach (var path in HandleRobotsOptions.DefaultDisallowPaths)
            {
                Assert.Contains($"Disallow: {path}\n", body);
            }
            Assert.DoesNotContain("Sitemap:", body);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [TestMethod]
    public async Task TestDisabledPluginsDisablesHandleRobotsPluginWhileKeepingDefaultPlugins()
    {
        var port = Network.GetAvailablePort();
        var app = await Extends.AppAsync<TestCustomRobotsStartup>(
            [],
            port,
            disabledPlugins: [typeof(HandleRobotsPlugin)]);

        await app.StartAsync();
        try
        {
            var client = ClientFactory.CreateClient();
            var response = await client.GetAsync($"http://localhost:{port}/robots.txt");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual(
                "User-agent: *\nSitemap: https://example.com/sitemap.xml",
                await response.Content.ReadAsStringAsync());

            var formOptions = app.Services.GetRequiredService<IOptions<FormOptions>>().Value;
            Assert.AreEqual(2L * 1024 * 1024 * 1024, formOptions.MultipartBodyLengthLimit);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [TestMethod]
    public async Task TestDisabledPluginsSkipsAllLifecycleHooks()
    {
        var port = Network.GetAvailablePort();
        var disabledSpy = new SpyPluginA();
        var activeSpy = new SpyPluginB();
        var app = await Extends.AppAsync<TestStartup>(
            [],
            port,
            plugins: [disabledSpy, activeSpy],
            disabledPlugins: [typeof(SpyPluginA)]);

        await app.StopAsync();

        Assert.IsFalse(disabledSpy.PreServiceConfigureCalled);
        Assert.IsFalse(disabledSpy.PostServiceConfigureCalled);
        Assert.IsFalse(disabledSpy.AppConfigurationCalled);

        Assert.IsTrue(activeSpy.PreServiceConfigureCalled);
        Assert.IsTrue(activeSpy.PostServiceConfigureCalled);
        Assert.IsTrue(activeSpy.AppConfigurationCalled);
    }

    [TestMethod]
    public async Task TestDisabledPluginsRejectsNonPluginType()
    {
        var port = Network.GetAvailablePort();
        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            Extends.AppAsync<TestStartup>([], port, disabledPlugins: [typeof(string)]));
    }

    [TestMethod]
    public async Task TestDisabledPluginsRejectsNullType()
    {
        var port = Network.GetAvailablePort();
        await Assert.ThrowsExactlyAsync<ArgumentNullException>(() =>
            Extends.AppAsync<TestStartup>([], port, disabledPlugins: [null!]));
    }
}

internal class TestStartup : IWebStartup
{
    public void ConfigureServices(IConfiguration configuration, IWebHostEnvironment environment,
        IServiceCollection services)
    {
    }

    public void Configure(WebApplication app)
    {
        // Hello world data:
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == "/")
            {
                await context.Response.WriteAsync("Hello World!");
            }
            else
            {
                await next();
            }
        });
    }
}

internal class TestCustomRobotsStartup : IWebStartup
{
    public void ConfigureServices(IConfiguration configuration, IWebHostEnvironment environment,
        IServiceCollection services)
    {
    }

    public void Configure(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == "/robots.txt")
            {
                context.Response.ContentType = "text/plain";
                await context.Response.WriteAsync("User-agent: *\nSitemap: https://example.com/sitemap.xml");
            }
            else
            {
                await next();
            }
        });
    }
}

internal abstract class SpyPluginBase : IWebAppPlugin
{
    public bool PreServiceConfigureCalled { get; private set; }
    public bool PostServiceConfigureCalled { get; private set; }
    public bool AppConfigurationCalled { get; private set; }

    public bool ShouldAddThisPlugin() => true;

    public Task PreServiceConfigure(WebApplicationBuilder builder)
    {
        PreServiceConfigureCalled = true;
        return Task.CompletedTask;
    }

    public Task PostServiceConfigure(WebApplicationBuilder builder)
    {
        PostServiceConfigureCalled = true;
        return Task.CompletedTask;
    }

    public Task AppConfiguration(WebApplication builder)
    {
        AppConfigurationCalled = true;
        return Task.CompletedTask;
    }
}

internal class SpyPluginA : SpyPluginBase;

internal class SpyPluginB : SpyPluginBase;

[TestClass]
public class RateLimitTest
{
    [TestInitialize]
    public void TestInitialize()
    {
        LimitPerMin.KeepFunctioningInUnitTest = true;
    }

    private static readonly Lazy<IServiceProvider> _servicesLazy = new(() =>
        new ServiceCollection()
            .AddHttpClient()
            .BuildServiceProvider());

    private static IHttpClientFactory ClientFactory => _servicesLazy.Value.GetRequiredService<IHttpClientFactory>();

    [TestMethod]
    public async Task TestRateLimit()
    {
        var port = Network.GetAvailablePort();
        var app = await Extends.AppAsync<TestStartupForRateLimit>([], port);

        await app.StartAsync();
        var client = ClientFactory.CreateClient();
        for (var i = 0; i < 20; i++) // Make 20 requests, all should be OK.
        {
            var response = await client.GetAsync($"http://localhost:{port}/");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        }

        // The 21st request should be blocked.
        var lastResponse = await client.GetAsync($"http://localhost:{port}/");
        Assert.AreEqual(HttpStatusCode.TooManyRequests, lastResponse.StatusCode);

        var cache = app.Services.GetRequiredService<IMemoryCache>() as MemoryCache;
        cache!.Clear();
        var responseAfterRelease = await client.GetAsync($"http://localhost:{port}/");
        Assert.AreEqual(HttpStatusCode.OK, responseAfterRelease.StatusCode);
    }

    [TestMethod]
    public async Task TestRateLimitOnlyOne()
    {
        var port = Network.GetAvailablePort();
        var app = await Extends.AppAsync<TestStartupForRateLimit>([], port);

        await app.StartAsync();
        var client = ClientFactory.CreateClient();
        var firstResponse = await client.GetAsync($"http://localhost:{port}/only-one");
        Assert.AreEqual(HttpStatusCode.OK, firstResponse.StatusCode);

        var secondResponse = await client.GetAsync($"http://localhost:{port}/only-one");
        Assert.AreEqual(HttpStatusCode.TooManyRequests, secondResponse.StatusCode);

        LimitPerMin.GlobalEnabled = false;
        var thirdResponse = await client.GetAsync($"http://localhost:{port}/only-one");
        Assert.AreEqual(HttpStatusCode.OK, thirdResponse.StatusCode);
    }
}

public class TestStartupForRateLimit : IWebStartup
{
    public void ConfigureServices(IConfiguration configuration, IWebHostEnvironment environment,
        IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddControllers().AddApplicationPart(typeof(TestStartupForRateLimit).Assembly);
    }

    public void Configure(WebApplication app)
    {
        app.MapDefaultControllerRoute();
    }
}

public class TestController : ControllerBase
{
    [HttpGet]
    [LimitPerMin(20)]
    [Route("/")]
    public string Index()
    {
        return "Hello World!";
    }

    [HttpGet]
    [LimitPerMin(1)]
    [Route("/only-one")]
    public string IndexOnlyOne()
    {
        return "Hello World!";
    }
}
