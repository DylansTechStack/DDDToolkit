using System.Net;
using DTS.DDD.AspNetCore.Bff.Tests.Infrastructure;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace DTS.DDD.AspNetCore.Bff.Tests;

/// <summary>Tests of <c>GET /sign-in?access=</c>. A signed-in person gives access to an upstream provider and keeps the session.</summary>
public sealed class BffConnectionAccessTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_host_takes_the_token_once_and_the_session_stays(bool withStore)
    {
        await using var app = await StartAsync(withStore);
        using var browser = app.NewBrowser();
        await browser.SignInAsync("ada");
        var session = browser.Cookies["bff-session"];

        var landing = await GiveAccessAsync(app, browser, "ada");

        landing.OriginalString.Should().Be("/profile");
        app.Provider.Authorizations.Should().ContainSingle(authorization => authorization.Scopes == "openid User.Read").Which.Connection.Should().Be("azure");
        browser.Cookies["bff-session"].Should().Be(session);
        app.Provider.Revoked.Should().ContainSingle().Which.Should().Be((app.Provider.Issued.Last(), BffSignOutScope.ThisSession));

        var cookie = browser.SetCookies.Last(set => set.Name == "bff-session-connection");
        cookie.Path.ToString().Should().Be("/bff");
        cookie.HttpOnly.Should().BeTrue();
        cookie.Secure.Should().BeTrue();
        cookie.SameSite.Should().Be(SameSiteMode.Strict);
        cookie.MaxAge.Should().Be(TimeSpan.FromMinutes(5));
        browser.Transcript.ToString().Should().NotContain("fake-upstream-token");

        (await TakeAsync(browser)).Should().Be("fake-upstream-token");
        (await TakeAsync(browser)).Should().Be("none");
        (await (await browser.SendAsync(HttpMethod.Get, "/me", csrf: true)).Content.ReadAsStringAsync(Cancellation)).Should().Be("ada");
    }

    [Fact]
    public async Task The_account_of_another_person_gives_no_token_and_the_session_stays()
    {
        await using var app = await StartAsync(withStore: true);
        using var browser = app.NewBrowser();
        await browser.SignInAsync("ada");

        var landing = await GiveAccessAsync(app, browser, "leo");

        landing.OriginalString.Should().Be("/profile?sign_in_error=other_account");
        browser.Cookies.Should().NotContainKey("bff-session-connection");
        app.Store!.Sessions.Should().ContainSingle();
        app.Provider.Revoked.Should().ContainSingle();
    }

    [Fact]
    public async Task The_token_of_ada_is_no_token_for_leo()
    {
        await using var app = await StartAsync(withStore: true);
        using var browser = app.NewBrowser();
        await browser.SignInAsync("ada");
        await GiveAccessAsync(app, browser, "ada");
        await browser.SignInAsync("leo");

        (await TakeAsync(browser)).Should().Be("none");
    }

    [Fact]
    public async Task An_answer_without_a_token_of_the_upstream_provider_is_a_provider_error()
    {
        await using var app = await StartAsync(withStore: true);
        app.Provider.ConnectionToken = null;
        using var browser = app.NewBrowser();
        await browser.SignInAsync("ada");

        (await GiveAccessAsync(app, browser, "ada")).OriginalString.Should().Be("/profile?sign_in_error=provider_error");
    }

    [Fact]
    public async Task A_browser_without_a_session_goes_back_without_a_call_to_the_provider()
    {
        await using var app = await StartAsync(withStore: true);
        using var browser = app.NewBrowser();

        var response = await browser.SendAsync(HttpMethod.Get, "/bff/sign-in?access=photo&return=/profile");

        response.Headers.Location!.OriginalString.Should().Be("/profile?sign_in_error=not_signed_in");
        app.Provider.Authorizations.Should().BeEmpty();
    }

    [Fact]
    public async Task A_name_that_the_host_did_not_register_is_a_bad_request()
    {
        await using var app = await StartAsync(withStore: true);
        using var browser = app.NewBrowser();
        await browser.SignInAsync("ada");

        (await browser.SendAsync(HttpMethod.Get, "/bff/sign-in?access=mail&return=/profile")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static Task<BffApplication> StartAsync(bool withStore)
        => BffApplication.StartAsync(withStore, Cancellation, bff => bff.ConnectionAccess["photo"] = new BffConnectionAccess("azure", "openid User.Read"));

    private static async Task<Uri> GiveAccessAsync(BffApplication app, Browser browser, string userId)
    {
        var start = await browser.SendAsync(HttpMethod.Get, "/bff/sign-in?access=photo&return=/profile");
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();
        var callback = await browser.SendAsync(HttpMethod.Get, $"/bff/callback?code={app.Provider.CodeFor(state, userId)}&state={Uri.EscapeDataString(state)}");
        return callback.Headers.Location!;
    }

    private static async Task<string> TakeAsync(Browser browser)
    {
        var response = await browser.SendAsync(HttpMethod.Post, "/bff/upstream-token", csrf: true, origin: BffApplication.WebOrigin);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync(Cancellation);
    }
}
