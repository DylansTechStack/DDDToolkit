using Microsoft.AspNetCore.Http;

namespace DTS.DDD.AspNetCore.Bff;

/// <summary>The settings of the BFF. The defaults suit an API and a web app on one origin.</summary>
public sealed class BffOptions
{
    /// <summary>The path below which <c>MapBff()</c> maps the endpoints. Default <c>/bff</c>.</summary>
    public PathString BasePath { get; set; } = "/bff";

    /// <summary>The name of the session cookie. Default <c>bff-session</c>.</summary>
    public string CookieName { get; set; } = "bff-session";

    /// <summary>
    /// The <c>Domain</c> of the session cookie, such as <c>.has.example.com</c> for one sign-in on every host of
    /// an environment. Default <c>null</c>: the cookie belongs to the host that set it.
    /// </summary>
    public string? CookieDomain { get; set; }

    /// <summary>
    /// The hosts with a session cookie of their own, for example <c>admin.has.example.com</c> below the
    /// <see cref="CookieDomain"/> <c>.has.example.com</c>. A person then has one session on that host and another
    /// session on the other hosts. The key is a host name without a port. Default empty: every host uses
    /// <see cref="CookieName"/> and <see cref="CookieDomain"/>.
    /// </summary>
    public IDictionary<string, BffHostCookie> HostCookies { get; } = new Dictionary<string, BffHostCookie>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The origins of the web app, such as <c>https://harbor.has.example.com</c>. The CSRF check and the websocket check accept only these.</summary>
    public IList<string> Origins { get; } = [];

    /// <summary>
    /// A function that accepts an origin besides <see cref="Origins"/>, for example every host below the cookie
    /// domain. Default <c>null</c>.
    /// </summary>
    public Func<string, bool>? IsAllowedOrigin { get; set; }

    /// <summary>The header that every cookie request except a GET to <see cref="BasePath"/> must carry with the value <c>1</c>. Default <c>X-CSRF</c>.</summary>
    public string CsrfHeader { get; set; } = "X-CSRF";

    /// <summary>The BFF refreshes an access token that expires within this time. Default 60 seconds.</summary>
    public TimeSpan RefreshBefore { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long a code flow sign-in may take, which is the lifetime of the PKCE cookie. Default 10 minutes.</summary>
    public TimeSpan SignInLifetime { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The longest life of a session, after which the person signs in again. Default 30 days. The provider can
    /// end a session earlier.
    /// </summary>
    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromDays(30);

    /// <summary>
    /// The paths of the API, such as <c>/graphql</c>. A request below one of these paths that carries the session
    /// cookie gets 401 when the BFF finds no session for the cookie. Default empty: every path outside
    /// <see cref="BasePath"/>. Set the paths when the same host also serves files of the web app, so a page load
    /// with an old cookie gets the page.
    /// </summary>
    public IList<PathString> ApiPaths { get; } = [];

    /// <summary>The name of the bearer scheme that validates the access token. Default <c>Bearer</c>.</summary>
    public string BearerScheme { get; set; } = "Bearer";

    /// <summary>
    /// The access to an upstream provider that <c>GET {BasePath}/sign-in?access={name}</c> asks for, per name. For example
    /// <c>ConnectionAccess["microsoft-photo"] = new("azure", "openid profile email User.Read")</c>. The browser sends only
    /// the name, so a link cannot ask for other scopes. Default: empty.
    /// </summary>
    public IDictionary<string, BffConnectionAccess> ConnectionAccess { get; } = new Dictionary<string, BffConnectionAccess>(StringComparer.Ordinal);

    /// <summary>How long an encrypted cookie keeps the token of a connection access. Default: 5 minutes.</summary>
    public TimeSpan ConnectionTokenLifetime { get; set; } = TimeSpan.FromMinutes(5);
}

/// <summary>The session cookie of one host in <see cref="BffOptions.HostCookies"/>.</summary>
/// <param name="CookieName">
/// The name of the cookie. It differs from <see cref="BffOptions.CookieName"/>, because a browser also sends the
/// cookie of <see cref="BffOptions.CookieDomain"/> to this host.
/// </param>
/// <param name="CookieDomain">The <c>Domain</c> of the cookie. Default <c>null</c>: the cookie belongs to the host that set it.</param>
public sealed record BffHostCookie(string CookieName, string? CookieDomain = null);
