// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// Step-up for sensitive actions (credentials, pairing, unpairing, passphrase changes, deletion, export): the session
/// must be unlocked with a passphrase typed within <see cref="KeyVault.StepUpWindow"/>; a sign-in alone is not enough.
/// Otherwise 401 without a session, else 403, and the page asks for the passphrase again (<c>POST /account/unlock</c>).
/// </summary>
public sealed class RecentPassphraseFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        var user = services.GetRequiredService<RequestUser>();
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId)
        {
            return Results.Unauthorized();
        }

        if (!services.GetRequiredService<KeyVault>().HasRecentPassphrase(sessionId, userId))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await next(context);
    }
}
