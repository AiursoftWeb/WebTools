using System.Net;
using Aiursoft.CSTools.Tools;
using Aiursoft.WebTools.Abstractions;
using Aiursoft.WebTools.Attributes;
using Aiursoft.WebTools.OfficialPlugins;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Aiursoft.WebTools.Tests.Services;

[TestClass]
public class ClientIpRateLimitTests
{
    [TestMethod]
    public void NormalizeIpForRateLimitGroupsIpv6BySlash64AndPreservesIpv4()
    {
        Assert.AreEqual("unknown", ClientIpRateLimitExtensions.NormalizeIpForRateLimit(null));
        Assert.AreEqual("192.0.2.10", ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.Parse("192.0.2.10")));
        Assert.AreEqual("192.0.2.10", ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.Parse("::ffff:192.0.2.10")));
        Assert.AreEqual("::1", ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.IPv6Loopback));

        var first = ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.Parse("2001:db8:1234:5678::1"));
        var rotatedSuffix = ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.Parse("2001:db8:1234:5678:abcd:ef01:2345:6789"));
        var otherNetwork = ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.Parse("2001:db8:1234:5679::1"));

        Assert.AreEqual("2001:db8:1234:5678::/64", first);
        Assert.AreEqual(first, rotatedSuffix);
        Assert.AreNotEqual(first, otherNetwork);
        Assert.AreEqual("2001:db8:1234:5679::/64", otherNetwork);

        Assert.AreEqual(
            "2001:db8:1234:5600::/56",
            ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.Parse("2001:db8:1234:5678::1"), 56));
        Assert.AreEqual(
            "2001:db8:1234:5670::/60",
            ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.Parse("2001:db8:1234:5678::1"), 60));
        Assert.AreEqual(
            "2001:db8:1234:5678::1",
            ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.Parse("2001:db8:1234:5678::1"), 128));

        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("2001:db8:abcd:ef01:1111:2222:3333:4444");
        Assert.AreEqual("2001:db8:abcd:ef01::/64", context.GetClientRateLimitKey());
    }

    [TestMethod]
    public void NormalizeIpForRateLimitRejectsInvalidPrefixLength()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.Parse("2001:db8::1"), 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            ClientIpRateLimitExtensions.NormalizeIpForRateLimit(IPAddress.Parse("2001:db8::1"), 129));
    }

    [TestMethod]
    public async Task MacroRateLimitAndLimitPerMinGroupIpv6ClientsBySlash64()
    {
        var previousEnabled = LimitPerMin.GlobalEnabled;
        var previousTesting = LimitPerMin.KeepFunctioningInUnitTest;
        try
        {
            LimitPerMin.GlobalEnabled = true;
            LimitPerMin.KeepFunctioningInUnitTest = true;

            var args = new[]
            {
                "--ForwardedHeaders_Enabled", "false",
                "--MacroRateLimit:Enabled", "true",
                "--MacroRateLimit:PermitLimit", "1",
                "--MacroRateLimit:WindowSeconds", "60",
                "--MacroRateLimit:PerIpConcurrencyLimit", "2",
                "--MacroRateLimit:ConcurrencyLimit", "4"
            };
            await using var app = await Extends.AppAsync<MacroRateLimitStartup>(args, Network.GetAvailablePort(),
                plugins: new List<IWebAppPlugin>
                {
                    new AlwaysAddMemoryCachePlugin(),
                    new SupportForwardHeadersPlugin()
                });
            await app.StartAsync();

            using var client = new HttpClient
            {
                BaseAddress = new Uri(app.Urls.Single().Replace("0.0.0.0", "localhost"))
            };

            // MacroRateLimiting: two IPv6 addresses in the same /64 share one budget.
            using var firstMacro = await SendWithForwardedIpAsync(client, "/macro/a", "2001:db8:aaaa:bbbb::1");
            using var rotatedMacro = await SendWithForwardedIpAsync(client, "/macro/b", "2001:db8:aaaa:bbbb:9999:8888:7777:6666");
            using var otherPrefixMacro = await SendWithForwardedIpAsync(client, "/macro/c", "2001:db8:aaaa:bbbc::1");
            Assert.AreEqual(HttpStatusCode.OK, firstMacro.StatusCode);
            Assert.AreEqual(HttpStatusCode.TooManyRequests, rotatedMacro.StatusCode);
            Assert.AreEqual(HttpStatusCode.OK, otherPrefixMacro.StatusCode);

            // LimitPerMin: two IPv6 addresses in the same /64 also share one per-action bucket.
            using var firstAttr = await SendWithForwardedIpAsync(client, "/macro-old/x", "2001:db8:cccc:dddd::1");
            using var rotatedAttr = await SendWithForwardedIpAsync(client, "/macro-old/x", "2001:db8:cccc:dddd:1234:5678:9abc:def0");
            using var otherPrefixAttr = await SendWithForwardedIpAsync(client, "/macro-old/x", "2001:db8:cccc:ddde::1");
            Assert.AreEqual(HttpStatusCode.OK, firstAttr.StatusCode);
            Assert.AreEqual(HttpStatusCode.TooManyRequests, rotatedAttr.StatusCode);
            Assert.AreEqual(HttpStatusCode.OK, otherPrefixAttr.StatusCode);
        }
        finally
        {
            LimitPerMin.GlobalEnabled = previousEnabled;
            LimitPerMin.KeepFunctioningInUnitTest = previousTesting;
        }
    }

    private static async Task<HttpResponseMessage> SendWithForwardedIpAsync(HttpClient client, string path, string ip)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Forwarded-For", ip);
        return await client.SendAsync(request);
    }
}
