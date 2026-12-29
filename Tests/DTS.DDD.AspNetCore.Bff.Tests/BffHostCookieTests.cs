using System.Net;
using DTS.DDD.AspNetCore.Bff.Tests.Infrastructure;
using Microsoft.Extensions.Options;

namespace DTS.DDD.AspNetCore.Bff.Tests;

/// <summary>
/// A host with a session cookie of its own in <see cref="BffOptions.HostCookies"/>. The browser of these tests sends
/// every cookie to every host, as a browser does with a cookie of the domain above both hosts.
/// </summary>
public sealed class BffHostCookieTests
{
    private const string Ada = "ada";
    private const string Rhea = "rhea";
    private const string AdminHost = "admin.has.example.test";
    private const string TenantHost = "harbor.has.example.test";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static Task<BffApplication> StartAsync(bool withStore)
        => BffApplication.StartAsync(withStore, Cancellation, bff => bff.HostCookies[AdminHost] = new BffHostCookie("admin-session"));

    private static async Task<string> WhoAsync(Browser browser, string host)
    {
        browser.Host = host;
        var response = await browser.SendAsync(HttpMethod.Get, "/who", csrf: true);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync(Cancellation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_people_are_signed_in_on_two_hosts_in_one_browser(bool withStore)
    {
        await using var app = await StartAsync(withStore);
        using var browser = app.NewBrowser();

        browser.Host = TenantHost;
        await browser.SignInAsync(Ada);
        (await WhoAsync(browser, AdminHost)).Should().Be("anonymous");
        browser.Host = AdminHost + ":8443";
        await browser.SignInAsync(Rhea);

        browser.SetCookies.Should().ContainSingle(set => set.Name == "admin-session").Which.Domain.HasValue.Should().BeFalse();
        browser.SetCookies.Should().ContainSingle(set => set.Name == "bff-session").Which.Domain.ToString().Should().Be(BffApplication.CookieDomain);
        (await WhoAsync(browser, TenantHost)).Should().Be(Ada);
        (await WhoAsync(browser, AdminHost.ToUpperInvariant())).Should().Be(Rhea);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_sign_out_on_one_host_keeps_the_session_of_the_other_host(bool withStore)
    {
        await using var app = await StartAsync(withStore);
        using var browser = app.NewBrowser();
        browser.Host = TenantHost;
        await browser.SignInAsync(Ada);
        browser.Host = AdminHost;
        await browser.SignInAsync(Rhea);

        var signOut = await browser.SendAsync(HttpMethod.Post, "/bff/sign-out", csrf: true, origin: $"http://{AdminHost}");

        signOut.IsSuccessStatusCode.Should().BeTrue();
        browser.Cookies.Keys.Should().Equal("bff-session");
        (await WhoAsync(browser, AdminHost)).Should().Be("anonymous");
        (await WhoAsync(browser, TenantHost)).Should().Be(Ada);
    }

    [Theory]
    [InlineData("admin.has.example.test", "bff-session")]
    [InlineData("admin.has.example.test", " ")]
    [InlineData("https://admin.has.example.test", "admin-session")]
    [InlineData("admin.has.example.test:8443", "admin-session")]
    public async Task Start_up_refuses_a_host_cookie_with_the_name_of_the_other_cookie_or_a_key_that_is_no_host(string host, string name)
    {
        var start = () => BffApplication.StartAsync(withStore: true, Cancellation, bff => bff.HostCookies[host] = new BffHostCookie(name));

        (await start.Should().ThrowAsync<OptionsValidationException>()).WithMessage("*BffOptions.HostCookies*");
    }
}
