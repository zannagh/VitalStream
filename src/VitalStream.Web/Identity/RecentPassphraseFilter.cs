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
    /// <summary>The refusal, or null when the step-up holds. Pages ask the same question (<c>PageActions</c>).</summary>
    public static IResult? Refusal(RequestUser user, KeyVault vault)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(vault);
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId)
        {
            return Results.Unauthorized();
        }

        return vault.HasRecentPassphrase(sessionId, userId) ? null : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        return Refusal(services.GetRequiredService<RequestUser>(), services.GetRequiredService<KeyVault>()) is { } refusal
            ? refusal
            : await next(context);
    }
}
