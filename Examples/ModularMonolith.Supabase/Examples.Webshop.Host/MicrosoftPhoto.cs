using System.Net.Http.Headers;
using DTS.DDD.AspNetCore.Bff;

namespace Examples.Webshop.Host;

/// <summary>
/// A customer copies the profile photo of a Microsoft account. The web app opens
/// <c>/bff/sign-in?access=microsoft-photo&amp;return=/profile</c>, and then sends <c>POST /bff/microsoft-photo</c>.
/// </summary>
internal static class MicrosoftPhoto
{
    public const string Access = "microsoft-photo";

    /// <summary>Returns the photo, 403 without a token of Microsoft, and 404 when Microsoft gives no photo.</summary>
    public static async Task<IResult> ReadAsync(HttpContext context, IBffConnectionTokens tokens, IHttpClientFactory clients)
    {
        if (await tokens.TakeAsync(context, Access, context.RequestAborted) is not { } token)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, "https://graph.microsoft.com/v1.0/me/photo/$value");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var client = clients.CreateClient();
        using var response = await client.SendAsync(request, context.RequestAborted);
        return response.IsSuccessStatusCode
            ? Results.Bytes(await response.Content.ReadAsByteArrayAsync(context.RequestAborted), "image/jpeg")
            : Results.NotFound();
    }
}
