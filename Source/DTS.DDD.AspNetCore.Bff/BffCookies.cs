using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace DTS.DDD.AspNetCore.Bff;

/// <summary>
/// Reads and writes the session cookie and the cookie of a code flow sign-in. With a store, the session cookie
/// holds 32 random bytes. Without a store, it holds the session encrypted with ASP.NET Core Data Protection,
/// split into chunks of at most 4050 characters by <see cref="ChunkingCookieManager"/>.
/// </summary>
internal sealed class BffCookies(IOptions<BffOptions> options, IDataProtectionProvider protection, TimeProvider time)
{
    private const string SessionPurpose = "DTS.DDD.AspNetCore.Bff.Session.v1";
    private const string SignInPurpose = "DTS.DDD.AspNetCore.Bff.SignIn.v1";
    private const string ConnectionPurpose = "DTS.DDD.AspNetCore.Bff.Connection.v1";

    private readonly BffOptions _options = options.Value;
    private readonly BffHostCookie _cookie = new(options.Value.CookieName, options.Value.CookieDomain);
    private readonly IDataProtector _session = protection.CreateProtector(SessionPurpose);
    private readonly ITimeLimitedDataProtector _signIn = protection.CreateProtector(SignInPurpose).ToTimeLimitedDataProtector();
    private readonly ITimeLimitedDataProtector _connection = protection.CreateProtector(ConnectionPurpose).ToTimeLimitedDataProtector();
    private readonly ChunkingCookieManager _chunks = new() { ThrowForPartialCookies = false };

    /// <summary>Whether the request carries the session cookie.</summary>
    public bool HasSessionCookie(HttpContext context) => context.Request.Cookies.ContainsKey(CookieOf(context).CookieName);

    /// <summary>The value of the session cookie, joined from its chunks, or <c>null</c>.</summary>
    public string? ReadSessionValue(HttpContext context) => _chunks.GetRequestCookie(context, CookieOf(context).CookieName);

    /// <summary>Sets the session cookie to <paramref name="value"/> until <paramref name="endsAt"/>.</summary>
    public void WriteSessionValue(HttpContext context, string value, DateTimeOffset endsAt)
    {
        var host = CookieOf(context);
        var cookie = SessionCookieOptions(host);
        cookie.MaxAge = endsAt - time.GetUtcNow();
        _chunks.AppendResponseCookie(context, host.CookieName, value, cookie);
    }

    /// <summary>Expires the session cookie and its chunks.</summary>
    public void ExpireSession(HttpContext context)
    {
        var host = CookieOf(context);
        _chunks.DeleteCookie(context, host.CookieName, SessionCookieOptions(host));
    }

    /// <summary>The session that an encrypted session cookie holds, or <c>null</c> when the value is not one.</summary>
    public BffCookieSession? Unprotect(string value)
    {
        try
        {
            return JsonSerializer.Deserialize<BffCookieSession>(_session.Unprotect(Base64UrlDecode(value)));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The session as the encrypted value of a session cookie.</summary>
    public string Protect(BffCookieSession session) => Base64UrlEncode(_session.Protect(JsonSerializer.SerializeToUtf8Bytes(session)));

    /// <summary>
    /// Sets the cookie of a code flow sign-in. The cookie lives for <see cref="BffOptions.SignInLifetime"/> and goes
    /// only to <c>{BasePath}/callback</c>. It is <c>SameSite=Lax</c>, because the provider sends the browser back
    /// to the callback from another site, and a browser leaves a <c>Strict</c> cookie off that request.
    /// </summary>
    public void WriteSignIn(HttpContext context, BffPendingSignIn signIn)
    {
        var value = Base64UrlEncode(_signIn.Protect(JsonSerializer.SerializeToUtf8Bytes(signIn), time.GetUtcNow() + _options.SignInLifetime));
        var cookie = SignInCookieOptions(context);
        cookie.MaxAge = _options.SignInLifetime;
        context.Response.Cookies.Append(SignInCookieName(context), value, cookie);
    }

    /// <summary>The pending sign-in of the request, or <c>null</c> when the cookie is missing, changed or too old.</summary>
    public BffPendingSignIn? ReadSignIn(HttpContext context)
    {
        if (context.Request.Cookies[SignInCookieName(context)] is not { Length: > 0 } value)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<BffPendingSignIn>(_signIn.Unprotect(Base64UrlDecode(value), out _));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Expires the cookie of a code flow sign-in.</summary>
    public void ExpireSignIn(HttpContext context) => context.Response.Cookies.Delete(SignInCookieName(context), SignInCookieOptions(context));

    /// <summary>
    /// Sets the cookie with the token of a connection access. The browser sends the cookie only below
    /// <see cref="BffOptions.BasePath"/>, until <see cref="BffOptions.ConnectionTokenLifetime"/> has passed.
    /// </summary>
    public void WriteConnectionToken(HttpContext context, BffConnectionCookie connection)
    {
        var value = Base64UrlEncode(_connection.Protect(JsonSerializer.SerializeToUtf8Bytes(connection), time.GetUtcNow() + _options.ConnectionTokenLifetime));
        var cookie = ConnectionCookieOptions(context);
        cookie.MaxAge = _options.ConnectionTokenLifetime;
        _chunks.AppendResponseCookie(context, ConnectionCookieName(context), value, cookie);
    }

    /// <summary>Reads the cookie with the token of a connection access and expires the cookie.</summary>
    public BffConnectionCookie? TakeConnectionToken(HttpContext context)
    {
        if (_chunks.GetRequestCookie(context, ConnectionCookieName(context)) is not { Length: > 0 } value)
        {
            return null;
        }

        _chunks.DeleteCookie(context, ConnectionCookieName(context), ConnectionCookieOptions(context));
        try
        {
            return JsonSerializer.Deserialize<BffConnectionCookie>(_connection.Unprotect(Base64UrlDecode(value), out _));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The cookie of the host of the request: from <see cref="BffOptions.HostCookies"/>, or the cookie of every other host.</summary>
    private BffHostCookie CookieOf(HttpContext context)
        => _options.HostCookies.TryGetValue(context.Request.Host.Host, out var cookie) ? cookie : _cookie;

    private string SignInCookieName(HttpContext context) => CookieOf(context).CookieName + "-sign-in";

    private string ConnectionCookieName(HttpContext context) => CookieOf(context).CookieName + "-connection";

    private static CookieOptions SessionCookieOptions(BffHostCookie host) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Domain = host.CookieDomain,
        Path = "/",
        IsEssential = true,
    };

    private CookieOptions SignInCookieOptions(HttpContext context) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = context.Request.PathBase.Add(_options.BasePath).Add("/callback").Value,
        IsEssential = true,
    };

    private CookieOptions ConnectionCookieOptions(HttpContext context) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = context.Request.PathBase.Add(_options.BasePath).Value,
        IsEssential = true,
    };

    private static string Base64UrlEncode(byte[] bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);

    private static byte[] Base64UrlDecode(string value) => System.Buffers.Text.Base64Url.DecodeFromChars(value);
}

/// <summary>The session that the encrypted session cookie holds when no store is registered.</summary>
/// <param name="Id">32 random bytes, base64url. Its hash is the key of the session.</param>
/// <param name="UserId">The <c>sub</c> claim of the access token.</param>
/// <param name="Tokens">The tokens at the identity provider.</param>
/// <param name="CreatedAt">When the person signed in.</param>
/// <param name="LastSeenAt">When the BFF last refreshed the tokens.</param>
internal sealed record BffCookieSession(string Id, string UserId, BffTokens Tokens, DateTimeOffset CreatedAt, DateTimeOffset LastSeenAt);

/// <summary>A code flow sign-in between the redirect to the provider and the callback.</summary>
internal sealed record BffPendingSignIn(string State, string CodeVerifier, string ReturnPath, Uri RedirectUri, BffPendingAccess? Access = null);
