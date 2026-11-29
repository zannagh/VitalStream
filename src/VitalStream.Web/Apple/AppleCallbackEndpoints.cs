// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using VitalStream.Authentication.Apple;
using VitalStream.Authentication.Sessions;
using VitalStream.Web.Hosting;

namespace VitalStream.Web.Apple;

/// <summary>
/// What Apple posts to this host: the authorization (a cross-site form post from the browser) and server-to-server
/// notifications. Both are exempt from the origin check; the callback is guarded by the sealed, cookie-bound state
/// instead, and notifications by Apple's signature.
/// </summary>
public static class AppleCallbackEndpoints
{
    /// <summary>A form post from Apple is a few hundred bytes; a body past this is refused.</summary>
    public const int MaxBodyBytes = 16 * 1024;

    public static void MapAppleCallbacks(this RouteGroupBuilder apple)
    {
        apple.MapPost("/callback", CallbackAsync);
        apple.MapPost("/notifications", NotificationAsync);
    }

    private static async Task<IResult> CallbackAsync(
        HttpContext http,
        AppleFlowSealer sealer,
        AppleSignIn signIn,
        IOptions<HostingOptions> hosting,
        CancellationToken cancellationToken)
    {
        // The correlation cookie is used once, whatever happens next.
        var sealedFlow = AppleFlowCookie.Read(http.Request);
        AppleFlowCookie.Clear(http.Response);
        if (!http.Request.HasFormContentType || !AppleWeb.LimitBody(http, MaxBodyBytes))
        {
            return AppleWeb.SeeOther(http, AppleOutcome.Refused);
        }

        IFormCollection form;
        try
        {
            form = await http.Request.ReadFormAsync(new FormOptions { ValueCountLimit = 16, KeyLengthLimit = 64, ValueLengthLimit = MaxBodyBytes }, cancellationToken);
        }
        catch (Exception exception) when (exception is BadHttpRequestException or InvalidDataException)
        {
            return AppleWeb.SeeOther(http, AppleOutcome.Refused);
        }

        var flow = sealer.Open(sealedFlow, Single(form["state"]));
        if (flow is null)
        {
            return AppleWeb.SeeOther(http, AppleOutcome.Refused);
        }

        if (form.ContainsKey("error"))
        {
            var cancelled = Single(form["error"]) == "user_cancelled_authorize";
            return AppleWeb.SeeOther(http, cancelled ? AppleOutcome.Cancelled : AppleOutcome.Refused);
        }

        if (Single(form["code"]) is not { } code || AppleWeb.RedirectUri(hosting.Value) is not { } redirectUri)
        {
            return AppleWeb.SeeOther(http, AppleOutcome.Refused);
        }

        var result = await signIn.CompleteWebAsync(flow, code, redirectUri, cancellationToken);
        if (result.Session is { } issued)
        {
            SessionCookie.Write(http.Response, issued);
        }

        return AppleWeb.SeeOther(http, result.Outcome);
    }

    private static async Task<IResult> NotificationAsync(
        HttpContext http,
        AppleNotifications notifications,
        CancellationToken cancellationToken)
    {
        if (!http.Request.HasJsonContentType() || !AppleWeb.LimitBody(http, MaxBodyBytes))
        {
            return Results.BadRequest();
        }

        AppleNotificationRequest? body;
        try
        {
            body = await http.Request.ReadFromJsonAsync<AppleNotificationRequest>(cancellationToken);
        }
        catch (Exception exception) when (exception is BadHttpRequestException or JsonException)
        {
            return Results.BadRequest();
        }

        return await notifications.ReceiveAsync(body?.Payload, cancellationToken) ? Results.Ok() : Results.BadRequest();
    }

    private static string? Single(StringValues values) =>
        values.Count == 1 && !string.IsNullOrEmpty(values[0]) ? values[0] : null;
}
