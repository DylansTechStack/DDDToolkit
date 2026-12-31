using DTS.DDD.Abstractions.Attributes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DTS.DDD.AspNetCore.Bff;

/// <summary>
/// The access to an upstream provider that a signed-in person gives for one task, for example the scope
/// <c>User.Read</c> of Microsoft to copy a profile photo. <see cref="BffOptions.ConnectionAccess"/> holds one per name.
/// </summary>
/// <param name="Connection">The upstream provider at the broker, such as <c>azure</c> at Supabase Auth.</param>
/// <param name="Scopes">The scopes, separated by spaces, such as <c>openid profile email User.Read</c>.</param>
public sealed record BffConnectionAccess(string Connection, string Scopes);

/// <summary>The answer of the provider to the code of a connection access.</summary>
/// <param name="Session">The tokens of the session that the provider started with the code. The BFF revokes them.</param>
/// <param name="ConnectionToken">The access token of the upstream provider, or <c>null</c> when the provider returned none.</param>
public sealed record BffConnectionTokens(BffTokens Session, [property: Secret] string? ConnectionToken);

/// <summary>Gives an endpoint of the host the token of a connection access.</summary>
public interface IBffConnectionTokens
{
    /// <summary>
    /// Returns the token of the upstream provider that the person of this session gave for <paramref name="access"/>, and
    /// expires the cookie that holds the token. Returns <c>null</c> when the cookie is missing or older than
    /// <see cref="BffOptions.ConnectionTokenLifetime"/>, holds another access, or belongs to another person.
    /// The browser sends the cookie only below <see cref="BffOptions.BasePath"/>, so map the endpoint on the group
    /// that <c>MapBff()</c> returns.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="access">The name in <see cref="BffOptions.ConnectionAccess"/>.</param>
    /// <param name="cancellationToken">Cancels the read of the session.</param>
    Task<string?> TakeAsync(HttpContext context, string access, CancellationToken cancellationToken);
}

/// <summary>Trades the code of a connection access and keeps its token in an encrypted cookie. The session of the browser stays.</summary>
internal sealed partial class BffConnectionTokenKeeper(
    IOptions<BffOptions> options,
    IBffTokenProvider provider,
    BffAccessTokens accessTokens,
    BffSessions sessions,
    BffCookies cookies,
    ILogger<BffConnectionTokenKeeper> logger) : IBffConnectionTokens
{
    /// <summary>The access with this name, or <c>null</c>.</summary>
    public BffConnectionAccess? AccessOf(string name) => options.Value.ConnectionAccess.TryGetValue(name, out var access) ? access : null;

    /// <summary>Returns a code of <see cref="BffSignInErrors"/>, or <c>null</c> when the cookie holds the token.</summary>
    public async Task<string?> KeepAsync(HttpContext context, string code, BffPendingSignIn pending, BffPendingAccess access, CancellationToken cancellationToken)
    {
        BffConnectionTokens answer;
        try
        {
            answer = await provider.ExchangeConnectionCodeAsync(code, pending.CodeVerifier, pending.RedirectUri, cancellationToken).ConfigureAwait(false);
        }
        catch (BffTokenRefusedException)
        {
            return BffSignInErrors.CodeRefused;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogExchangeFailed(logger, exception.GetType().Name);
            return BffSignInErrors.ProviderUnavailable;
        }

        string userId;
        try
        {
            userId = await accessTokens.UserIdOfAsync(answer.Session.AccessToken, cancellationToken).ConfigureAwait(false);
        }
        catch (BffTokenRefusedException)
        {
            return BffSignInErrors.TokenRefused;
        }
        finally
        {
            await RevokeAsync(answer.Session, cancellationToken).ConfigureAwait(false);
        }

        if (!string.Equals(userId, access.UserId, StringComparison.Ordinal))
        {
            return BffSignInErrors.OtherAccount;
        }

        if (string.IsNullOrEmpty(answer.ConnectionToken))
        {
            return BffSignInErrors.ProviderError;
        }

        cookies.WriteConnectionToken(context, new BffConnectionCookie(access.Name, userId, answer.ConnectionToken));
        return null;
    }

    /// <inheritdoc />
    public async Task<string?> TakeAsync(HttpContext context, string access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(access);

        var cookie = cookies.TakeConnectionToken(context);
        var session = await sessions.FindAsync(context, cancellationToken).ConfigureAwait(false);

        return cookie is not null && session is not null
            && string.Equals(cookie.Access, access, StringComparison.Ordinal)
            && string.Equals(cookie.UserId, session.UserId, StringComparison.Ordinal)
                ? cookie.Token
                : null;
    }

    private async Task RevokeAsync(BffTokens session, CancellationToken cancellationToken)
    {
        try
        {
            await provider.RevokeAsync(session, BffSignOutScope.ThisSession, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRevokeFailed(logger, exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A connection access failed: the code exchange at the identity provider threw {ExceptionType}.")]
    private static partial void LogExchangeFailed(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The revoke of the extra session of a connection access failed with {ExceptionType}.")]
    private static partial void LogRevokeFailed(ILogger logger, string exceptionType);
}

/// <summary>The access that a pending code flow asks for, and the person who asked.</summary>
internal sealed record BffPendingAccess(string Name, string UserId);

/// <summary>The content of the encrypted cookie with the token of a connection access.</summary>
internal sealed record BffConnectionCookie(string Access, string UserId, [property: Secret] string Token);
